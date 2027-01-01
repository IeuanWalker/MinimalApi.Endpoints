using ComparisonWorkload;
using IeuanWalker.MinimalApi.Endpoints;

namespace GeneratedApi;

public sealed class ScopedEndpoint(ScopedValue a) : IEndpointWithoutRequest<int>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Get("/scoped");
	public Task<int> Handle(CancellationToken ct) => Task.FromResult(a.Value);
}

public sealed class ThreeEndpoint(ScopedValue a, SingletonValue b, TransientValue c) : IEndpointWithoutRequest<int>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Get("/three");
	public Task<int> Handle(CancellationToken ct) => Task.FromResult(a.Value + b.Value + c.Value);
}

public sealed class FiveEndpoint(ScopedValue a, SingletonValue b, TransientValue c,
	ScopedValue d, TransientValue e) : IEndpointWithoutRequest<int>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Get("/five");
	public Task<int> Handle(CancellationToken ct) => Task.FromResult(a.Value + b.Value + c.Value + d.Value + e.Value);
}

public sealed class KeyedEndpoint([FromKeyedServices("primary")] KeyedValue value) : IEndpointWithoutRequest<int>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Get("/keyed");
	public Task<int> Handle(CancellationToken ct) => Task.FromResult(value.Value);
}

public sealed class LookupEndpoint : IEndpoint<LookupRequest, int>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Get("/items/{id:int}").RequestAsParameters();
	public Task<int> Handle(LookupRequest request, CancellationToken ct) => Task.FromResult(request.Id + request.Offset);
}

public sealed class AsyncEndpoint(ScopedValue service) : IEndpointWithoutRequest<int>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Get("/async");
	public Task<int> Handle(CancellationToken ct) => Workload.YieldAsync(service, ct);
}

public sealed class OrderEndpoint : IEndpoint<OrderRequest, int>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Post("/orders").RequestFromBody();
	public Task<int> Handle(OrderRequest request, CancellationToken ct) => Task.FromResult(request.Quantity);
}

public sealed class OrderValidator : Validator<OrderRequest>
{
	public OrderValidator() => Workload.ConfigureRules(this);
}
