using ComparisonWorkload;

namespace GeneratedApi;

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
		builder.AddEndpoints();

		WebApplication app = builder.Build();
		app.MapEndpoints();
		return app;
	}
}
