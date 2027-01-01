using ComparisonWorkload;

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
		builder.Services.AddScoped<Calculator>();

		WebApplication app = builder.Build();
		app.MapGet("/ping", static (CancellationToken ct) => Task.FromResult("pong"));
		app.MapPost("/calculate", static (CalculationRequest request, Calculator calculator, CancellationToken ct) =>
			calculator.Calculate(request, ct));
		return app;
	}
}
