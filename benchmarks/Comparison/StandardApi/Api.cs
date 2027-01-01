using StandardWorkload;
using FluentValidation;

namespace StandardApi;

public static class Api
{
	public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
	{
		WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
		{
			Args = args,
			ApplicationName = typeof(Api).Assembly.GetName().Name
		});
		configure?.Invoke(builder);
		builder.Services.AddWorkload();
		builder.Services.AddSingleton<IValidator<OrderRequest>, OrderValidator>();

		WebApplication app = builder.Build();
		app.MapGet("/ping", static (CancellationToken ct) => Task.FromResult("pong"));
		app.MapPost("/calculate", static (CalculationRequest request, Calculator calculator, CancellationToken ct) =>
			calculator.Calculate(request, ct));
		app.MapGet("/scoped", static (ScopedValue a, CancellationToken ct) => Task.FromResult(a.Value));
		app.MapGet("/three", static (ScopedValue a, SingletonValue b, TransientValue c, CancellationToken ct) =>
			Task.FromResult(a.Value + b.Value + c.Value));
		app.MapGet("/five", static (ScopedValue a, SingletonValue b, TransientValue c,
			ScopedValue d, TransientValue e, CancellationToken ct) =>
			Task.FromResult(a.Value + b.Value + c.Value + d.Value + e.Value));
		app.MapGet("/keyed", static ([FromKeyedServices("primary")] KeyedValue value, CancellationToken ct) =>
			Task.FromResult(value.Value));
		app.MapGet("/items/{id:int}", static ([AsParameters] LookupRequest request, CancellationToken ct) =>
			Task.FromResult(request.Id + request.Offset));
		app.MapGet("/async", static (ScopedValue service, CancellationToken ct) => Workload.YieldAsync(service, ct));
		app.MapPost("/orders", static (OrderRequest request, CancellationToken ct) => Task.FromResult(request.Quantity))
			.DisableValidation()
			.AddEndpointFilter<OrderFilter>();
		return app;
	}
}

sealed class OrderValidator : AbstractValidator<OrderRequest>
{
	public OrderValidator() => Workload.ConfigureRules(this);
}

sealed class OrderFilter(IValidator<OrderRequest> validator) : IEndpointFilter
{
	public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
	{
		var result = await validator.ValidateAsync(context.GetArgument<OrderRequest>(0), context.HttpContext.RequestAborted);
		if (!result.IsValid)
			return Results.ValidationProblem(result.ToDictionary());

		return await next(context);
	}
}
