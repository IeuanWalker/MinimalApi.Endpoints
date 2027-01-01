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

Because directly constructed endpoints have no service registration, `ValidateOnBuild` no longer checks their constructors at startup, even in Development. A missing service can fail on the first request. Exercise affected routes in integration tests with your production service registrations before deploying.

Disposable endpoints and constructors with optional parameters, default values, nullable value types or alias-only dependencies retain scoped activation so DI handles disposal and resolution. String, integer (`int`), Boolean and character keys on `[FromKeyedServices]` are forwarded directly. Other keys and derived keyed-service attributes use scoped activation.

| Diagnostic | How to resolve it |
| --- | --- |
| MINAPI018 / MINAPI019 | Provide exactly one public constructor. |
| MINAPI020 | Use ordinary service parameters passed by value. Initialise required members in a constructor marked `[SetsRequiredMembers]`. |
| MINAPI021 | Make dependency types accessible and reference their assemblies from the host. |
| MINAPI014 | Resolve conflicting type names across assemblies. |

## HTTP performance

The source generator and standard Minimal APIs traded places across launches in 17 of 20 HTTP comparisons. The measurements show no consistent speed advantage. Median managed allocations differed by at most 56 bytes per request on .NET 10 and 8 bytes on .NET 11.

See the [detailed measurements and limitations](https://github.com/IeuanWalker/MinimalApi.Endpoints/blob/master/benchmarks/Comparison/Results.md) and [instructions for reproducing the comparison](https://github.com/IeuanWalker/MinimalApi.Endpoints/blob/master/benchmarks/README.md#paired-http-comparison).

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
