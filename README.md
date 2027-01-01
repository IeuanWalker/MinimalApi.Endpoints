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

Each cell shows median time and managed bytes per request, including HttpClient and TestServer. The last column shows the range of paired time differences across four fresh processes. Positive means the source generator took longer. **Mixed** means the range spans zero. Differences are calculated within each pair before aggregation, so they can differ from a comparison of the two displayed medians.

### .NET 10

| Scenario | Source generator | Standard Minimal APIs | Paired time range |
|---|---:|---:|---:|
| GET plain text, no DI | 7.068 µs / 8,096 B | 7.048 µs / 8,096 B | +0.4% to +2.2% |
| GET 1 scoped service | 7.949 µs / 8,752 B | 8.146 µs / 8,752 B | -2.9% to -0.1% |
| GET 3 mixed services | 8.134 µs / 8,768 B | 8.022 µs / 8,768 B | +0.2% to +2.7% |
| GET 5 mixed services | 8.123 µs / 8,832 B | 8.015 µs / 8,776 B | -0.6% to +2.9% mixed |
| GET keyed singleton | 7.885 µs / 8,536 B | 7.900 µs / 8,536 B | -2.8% to +0.6% mixed |
| GET route + query | 8.554 µs / 8,872 B | 8.605 µs / 8,872 B | -2.6% to +0.3% mixed |
| POST JSON + scoped service | 15.806 µs / 11,539 B | 15.959 µs / 11,539 B | -1.2% to +1.7% mixed |
| GET async + scoped service | 8.776 µs / 9,041 B | 8.751 µs / 9,041 B | -1.2% to +1.1% mixed |
| POST validation, valid | 17.690 µs / 12,044 B | 18.083 µs / 12,044 B | -1.6% to +3.4% mixed |
| POST validation, rejected | 24.385 µs / 14,357 B | 25.647 µs / 14,357 B | -3.1% to +7.3% mixed |

### .NET 11

| Scenario | Source generator | Standard Minimal APIs | Paired time range |
|---|---:|---:|---:|
| GET plain text, no DI | 8.361 µs / 9,480 B | 8.174 µs / 9,480 B | -3.7% to +2.1% mixed |
| GET 1 scoped service | 9.470 µs / 10,143 B | 9.722 µs / 10,142 B | -4.0% to +1.8% mixed |
| GET 3 mixed services | 9.376 µs / 10,160 B | 9.477 µs / 10,162 B | -2.1% to +4.0% mixed |
| GET 5 mixed services | 9.514 µs / 10,170 B | 9.606 µs / 10,172 B | -2.8% to +0.5% mixed |
| GET keyed singleton | 9.419 µs / 9,925 B | 9.224 µs / 9,923 B | -1.9% to +7.8% mixed |
| GET route + query | 9.758 µs / 10,286 B | 9.905 µs / 10,288 B | -2.1% to +1.5% mixed |
| POST JSON + scoped service | 19.967 µs / 13,152 B | 20.176 µs / 13,150 B | -0.2% to +1.1% mixed |
| GET async + scoped service | 9.995 µs / 10,541 B | 9.968 µs / 10,541 B | -2.3% to +14.2% mixed |
| POST validation, valid | 22.194 µs / 13,810 B | 21.798 µs / 13,802 B | -2.4% to +4.2% mixed |
| POST validation, rejected | 27.832 µs / 16,318 B | 27.328 µs / 16,326 B | -2.4% to +4.6% mixed |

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
