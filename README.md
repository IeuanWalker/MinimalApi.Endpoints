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

In a local .NET 10 and 11 comparison, the source generator allocated within 59 bytes per request of standard Minimal APIs across ten scenarios. Direct construction saved about 1.2 KB per request for route and query binding compared with the previous scoped endpoint implementation. Timing varied across runs and scenarios, with no consistent speedup.

Each cell shows **mean time (µs) / managed allocation (bytes)** per request, including HttpClient and TestServer. The last column shows how many extra or fewer bytes the source generator allocated compared with standard Minimal APIs.

### .NET 10

| Scenario | Source generator | Standard Minimal APIs | Allocation difference |
|---|---:|---:|---:|
| GET plain text | 7.04 µs / 8,097 B | 8.43 µs / 8,096 B | +1 B |
| GET 1 scoped service | 7.85 µs / 8,753 B | 9.43 µs / 8,754 B | -1 B |
| GET 3 mixed services | 7.70 µs / 8,809 B | 8.86 µs / 8,770 B | +39 B |
| GET 5 mixed services | 8.91 µs / 8,836 B | 7.68 µs / 8,777 B | +59 B |
| GET keyed singleton | 8.09 µs / 8,538 B | 7.71 µs / 8,538 B | 0 B |
| GET route + query | 8.00 µs / 8,873 B | 8.13 µs / 8,874 B | -1 B |
| POST JSON + scoped service | 25.00 µs / 11,557 B | 20.96 µs / 11,560 B | -3 B |
| GET async + scoped service | 9.29 µs / 9,043 B | 8.53 µs / 9,043 B | 0 B |
| POST validation, valid | 33.13 µs / 12,086 B | 35.42 µs / 12,083 B | +3 B |
| POST validation, rejected | 41.34 µs / 14,419 B | 45.87 µs / 14,418 B | +1 B |

### .NET 11

| Scenario | Source generator | Standard Minimal APIs | Allocation difference |
|---|---:|---:|---:|
| GET plain text | 13.87 µs / 9,618 B | 17.94 µs / 9,617 B | +1 B |
| GET 1 scoped service | 14.59 µs / 10,350 B | 20.59 µs / 10,330 B | +20 B |
| GET 3 mixed services | 15.30 µs / 10,343 B | 15.17 µs / 10,331 B | +12 B |
| GET 5 mixed services | 15.32 µs / 10,350 B | 14.02 µs / 10,331 B | +19 B |
| GET keyed singleton | 14.51 µs / 10,131 B | 13.40 µs / 10,087 B | +44 B |
| GET route + query | 16.93 µs / 10,497 B | 15.61 µs / 10,466 B | +31 B |
| POST JSON + scoped service | 24.46 µs / 13,238 B | 23.17 µs / 13,207 B | +31 B |
| GET async + scoped service | 15.87 µs / 10,625 B | 16.36 µs / 10,625 B | 0 B |
| POST validation, valid | 25.68 µs / 13,778 B | 25.05 µs / 13,754 B | +24 B |
| POST validation, rejected | 32.20 µs / 16,183 B | 31.53 µs / 16,161 B | +22 B |

See the [four-way comparison](benchmarks/Comparison/Results.md) for timings, uncertainty, allocations on master and measurement limits. The [benchmark instructions](benchmarks/README.md#http-pipeline-comparison) explain how to reproduce the results.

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
