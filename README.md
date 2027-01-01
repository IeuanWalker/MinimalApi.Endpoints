# MinimalApi.Endpoints [![Nuget](https://img.shields.io/nuget/v/IeuanWalker.MinimalApi.Endpoints?style=for-the-badge)](https://www.nuget.org/packages/IeuanWalker.MinimalApi.Endpoints) [![Nuget](https://img.shields.io/nuget/dt/IeuanWalker.MinimalApi.Endpoints?style=for-the-badge)](https://www.nuget.org/packages/IeuanWalker.MinimalApi.Endpoints) [![License: MIT](https://img.shields.io/badge/License-MIT-green.svg?style=for-the-badge)](https://opensource.org/licenses/MIT)


[![Read the docs](https://img.shields.io/badge/wiki-read%20the%20docs-blue?style=for-the-badge)](https://github.com/IeuanWalker/MinimalApi.Endpoints/wiki)

**MinimalApi.Endpoints** is a source generator that lets you write clean, class-based endpoints for .NET Minimal APIs - no runtime assembly scanning, no boilerplate. Inspired by [FastEndpoints](https://github.com/FastEndpoints/FastEndpoints), but fully **source-generated** and gives you complete control.

## Why Use This?
- **🚀 Compile-time endpoint discovery** - Generated route handlers construct endpoints directly where possible
- **🏗️ Clean Architecture** - Organise endpoints into testable, maintainable classes, which nudges you towards [REPR Design Pattern (Request-Endpoint-Response)](https://deviq.com/design-patterns/repr-design-pattern) and [Vertical Slice Architecture](https://www.milanjovanovic.tech/blog/vertical-slice-architecture)
- **🔧 Full Control**: Complete access to `RouteHandlerBuilder` and `RouteGroupBuilder` - it's just Minimal APIs underneath
- **📁 Better Organization** - [Group](https://github.com/IeuanWalker/MinimalApi.Endpoints/wiki/Grouping) endpoints clearly; perfect for large projects
- **✅ Built-In Validation** - Support [DataAnnotations](https://github.com/IeuanWalker/MinimalApi.Endpoints/wiki/Data-annotations) and [FluentValidation](https://github.com/IeuanWalker/MinimalApi.Endpoints/wiki/Fluent-validation) out of the box
- **🔓 No Lock-In** - Copy the generated code and remove the library anytime - you own the output

## How It Works _(The [wiki](https://github.com/IeuanWalker/MinimalApi.Endpoints/wiki/How-does-it-work) has the full explanation, but here's a quick overview)_
1. **Create endpoint classes** implementing one of the [endpoint interfaces](https://github.com/IeuanWalker/MinimalApi.Endpoints/wiki/Interfaces)
2. **Source generator scans** your assembly at compile time
3. **Generates extension methods** for dependency injection and route mapping
4. **Call the extensions** in your `Program.cs`:

```csharp
var builder = WebApplication.CreateBuilder();
builder.AddEndpoints(); // Registers validators and endpoints that require DI activation

var app = builder.Build();
app.MapEndpoints();     // Maps all routes
```

## Endpoint construction and migration

Give each endpoint one public constructor and register its dependencies as usual. The generated handler receives the services from ASP.NET Core and calls the constructor each time the handler runs. This works with primary constructors, traditional constructors and endpoints imported from shared projects. The endpoint interfaces and `Handle` signatures stay the same.

For example, a `PingEndpoint(IClock clock)` without a request model maps to a handler like this:

```csharp
app.MapGet("/ping", static (
    [FromServices] global::IClock dependency0,
    CancellationToken ct) => new global::PingEndpoint(dependency0).Handle(ct));
```

**Breaking change:** directly constructed endpoints are no longer registered as scoped services. Move shared request state and test replacements into injected services. Registering a custom endpoint factory or resolving the endpoint separately will no longer affect the mapped handler. Filters inspecting handler arguments now see the constructor dependencies in place of the endpoint instance.

Disposable endpoints and constructors with optional parameters retain scoped activation so DI handles cleanup and defaults. String, integer (`int`), Boolean and character keys on `[FromKeyedServices]` are forwarded directly. Other keys use scoped activation.

| Diagnostic | How to resolve it |
| --- | --- |
| MINAPI018 / MINAPI019 | Provide exactly one public constructor. |
| MINAPI020 | Use ordinary service parameters passed by value. Initialise required members in a constructor marked `[SetsRequiredMembers]`. |
| MINAPI021 | Make dependency types accessible and reference their assemblies from the host. |
| MINAPI014 | Resolve conflicting type names across assemblies. |

## HTTP performance

The source generator and standard Minimal APIs traded places across launches in 17 of 20 HTTP comparisons. The measurements show no consistent speed advantage. Median managed allocations differed by at most 56 bytes per request on .NET 10 and 8 bytes on .NET 11.

The four measurements are median time or managed bytes per request, including HttpClient and TestServer. The first two percentages compare each PR implementation with its own master median. The last compares Standard on the PR with the source generator on the PR. A positive value means the first implementation named took longer or allocated more. The [paired timing ranges](benchmarks/Comparison/Results.md) show how results varied between launches.

### .NET 10

#### Time (µs/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 7.672 | 6.836 | 7.068 | 7.048 | -7.9% | +3.1% | -0.3% |
| GET 1 scoped service | 7.999 | 7.971 | 7.949 | 8.146 | -0.6% | +2.2% | +2.5% |
| GET 3 mixed services | 7.966 | 7.825 | 8.134 | 8.022 | +2.1% | +2.5% | -1.4% |
| GET 5 mixed services | 7.881 | 8.123 | 8.123 | 8.015 | +3.1% | -1.3% | -1.3% |
| GET keyed singleton | 7.657 | 7.654 | 7.885 | 7.900 | +3.0% | +3.2% | +0.2% |
| GET route + query | 9.163 | 8.183 | 8.554 | 8.605 | -6.6% | +5.2% | +0.6% |
| POST JSON + scoped service | 15.881 | 15.864 | 15.806 | 15.959 | -0.5% | +0.6% | +1.0% |
| GET async + scoped service | 8.744 | 8.661 | 8.776 | 8.751 | +0.4% | +1.0% | -0.3% |
| POST validation, valid | 17.599 | 17.689 | 17.690 | 18.083 | +0.5% | +2.2% | +2.2% |
| POST validation, rejected | 22.600 | 22.335 | 24.385 | 25.647 | +7.9% | +14.8% | +5.2% |

#### Managed allocations (bytes/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 8,592 | 8,096 | 8,096 | 8,096 | -5.8% | 0.0% | 0.0% |
| GET 1 scoped service | 8,776 | 8,752 | 8,752 | 8,752 | -0.3% | 0.0% | 0.0% |
| GET 3 mixed services | 8,808 | 8,768 | 8,768 | 8,768 | -0.5% | 0.0% | 0.0% |
| GET 5 mixed services | 8,832 | 8,776 | 8,832 | 8,776 | 0.0% | 0.0% | -0.6% |
| GET keyed singleton | 8,744 | 8,536 | 8,536 | 8,536 | -2.4% | 0.0% | 0.0% |
| GET route + query | 10,064 | 8,872 | 8,872 | 8,872 | -11.8% | 0.0% | 0.0% |
| POST JSON + scoped service | 11,562 | 11,538 | 11,539 | 11,539 | -0.2% | 0.0% | 0.0% |
| GET async + scoped service | 9,065 | 9,041 | 9,041 | 9,041 | -0.3% | 0.0% | 0.0% |
| POST validation, valid | 12,257 | 12,041 | 12,044 | 12,044 | -1.7% | 0.0% | 0.0% |
| POST validation, rejected | 14,571 | 14,356 | 14,357 | 14,357 | -1.5% | 0.0% | 0.0% |

### .NET 11

#### Time (µs/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 8.746 | 7.688 | 8.361 | 8.174 | -4.4% | +6.3% | -2.2% |
| GET 1 scoped service | 8.738 | 8.964 | 9.470 | 9.722 | +8.4% | +8.5% | +2.7% |
| GET 3 mixed services | 9.409 | 9.243 | 9.376 | 9.477 | -0.4% | +2.5% | +1.1% |
| GET 5 mixed services | 8.912 | 9.015 | 9.514 | 9.606 | +6.8% | +6.6% | +1.0% |
| GET keyed singleton | 9.007 | 8.881 | 9.419 | 9.224 | +4.6% | +3.9% | -2.1% |
| GET route + query | 10.982 | 9.484 | 9.758 | 9.905 | -11.1% | +4.4% | +1.5% |
| POST JSON + scoped service | 19.771 | 19.512 | 19.967 | 20.176 | +1.0% | +3.4% | +1.0% |
| GET async + scoped service | 9.736 | 9.568 | 9.995 | 9.968 | +2.7% | +4.2% | -0.3% |
| POST validation, valid | 22.434 | 22.588 | 22.194 | 21.798 | -1.1% | -3.5% | -1.8% |
| POST validation, rejected | 27.061 | 27.093 | 27.832 | 27.328 | +2.8% | +0.9% | -1.8% |

#### Managed allocations (bytes/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 9,975 | 9,479 | 9,480 | 9,480 | -5.0% | 0.0% | 0.0% |
| GET 1 scoped service | 10,162 | 10,136 | 10,143 | 10,142 | -0.2% | +0.1% | 0.0% |
| GET 3 mixed services | 10,201 | 10,163 | 10,160 | 10,162 | -0.4% | 0.0% | 0.0% |
| GET 5 mixed services | 10,220 | 10,165 | 10,170 | 10,172 | -0.5% | +0.1% | 0.0% |
| GET keyed singleton | 10,128 | 9,922 | 9,925 | 9,923 | -2.0% | 0.0% | 0.0% |
| GET route + query | 11,492 | 10,280 | 10,286 | 10,288 | -10.5% | +0.1% | 0.0% |
| POST JSON + scoped service | 13,136 | 13,113 | 13,152 | 13,150 | +0.1% | +0.3% | 0.0% |
| GET async + scoped service | 10,564 | 10,542 | 10,541 | 10,541 | -0.2% | 0.0% | 0.0% |
| POST validation, valid | 13,982 | 13,727 | 13,810 | 13,802 | -1.2% | +0.5% | -0.1% |
| POST validation, rejected | 16,477 | 16,241 | 16,318 | 16,326 | -1.0% | +0.5% | 0.0% |

See the [full master and PR comparison](benchmarks/Comparison/Results.md) for the scoped activation and request delegate checks, launch ranges and measurement limits. [Reproduce the benchmarks](benchmarks/README.md#paired-http-comparison).

## Full access to configure your endpoints
You have complete access to the `RouteHandlerBuilder`, so you can configure endpoints exactly like standard Minimal APIs:

```csharp
public class HelloWorldEndpoint : IEndpoint<RequestModel, ResponseModel>
{
    public static void Configure(RouteHandlerBuilder builder)
    {
        builder
            .Post("/HelloWorld")
            .RequestFromBody()
            .WithName("CreateHelloWorld") // optional, automatically set for you if not set
            .WithTags("HelloWorld") // optional, automatically set for you if not set
            .WithSummary("Creates a hello world")
            .WithDescription("Creates a new world in the system")
            .Produces<ResponseModel>(201)
            .Produces(400)
            .Produces(409)
            .ProducesValidationProblem()
            .RequireAuthorization()
            .RequireCors("MyPolicy")
            .CacheOutput(TimeSpan.FromMinutes(5));
    }

    public async Task<ResponseModel> Handle(RequestModel request, CancellationToken ct)
    {
        // Your implementation
        return new ResponseModel();
    }
}
```



📖 **[Read Full Documentation & Examples →](https://github.com/IeuanWalker/MinimalApi.Endpoints/wiki)**


## Contributing
Contributions are welcome! Please feel free to open an issue or submit a Pull Request _(start with an issue if it's a significant change)_.

## License
This project is licensed under the MIT License.
