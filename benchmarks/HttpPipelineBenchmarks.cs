using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;

namespace MinimalApi.Endpoints.Benchmarks;

[MemoryDiagnoser]
public class HttpPipelineBenchmarks
{
	public enum Scenario
	{
		PlainText, Scoped, ThreeServices, FiveServices, Keyed, RouteQuery,
		JsonPost, AsyncScoped, ValidationPass, ValidationFail
	}

	[ParamsAllValues]
	public Scenario Case { get; set; }

	WebApplication standard = null!;
	WebApplication generated = null!;
	HttpClient standardClient = null!;
	HttpClient generatedClient = null!;
	string path = null!;
	string? body;
	HttpStatusCode expected;

	[GlobalSetup]
	public async Task Setup()
	{
		standard = StandardApi.Api.Create(["--environment", "Production"], Configure);
		generated = GeneratedApi.Api.Create(["--environment", "Production"], Configure);
		await standard.StartAsync();
		await generated.StartAsync();
		standardClient = standard.GetTestClient();
		generatedClient = generated.GetTestClient();

		(string url, string? payload, string result) = Case switch
		{
			Scenario.PlainText => ("/ping", null, "pong"),
			Scenario.Scoped => ("/scoped", null, "10"),
			Scenario.ThreeServices => ("/three", null, "42"),
			Scenario.FiveServices => ("/five", null, "64"),
			Scenario.Keyed => ("/keyed", null, "42"),
			Scenario.RouteQuery => ("/items/40?offset=2", null, "42"),
			Scenario.JsonPost => ("/calculate", """{"left":20,"right":22}""", """{"sum":42}"""),
			Scenario.AsyncScoped => ("/async", null, "10"),
			Scenario.ValidationPass => ("/orders", """{"quantity":42}""", "42"),
			Scenario.ValidationFail => ("/orders", """{"quantity":0}""", "Positive quantity required"),
			_ => throw new ArgumentOutOfRangeException(nameof(Case))
		};
		path = url;
		body = payload;
		expected = Case == Scenario.ValidationFail ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
		string mediaType = Case switch
		{
			Scenario.PlainText => "text/plain",
			Scenario.ValidationFail => "application/problem+json",
			_ => "application/json"
		};

		foreach (HttpClient client in new[] { standardClient, generatedClient })
		{
			using HttpResponseMessage response = await Send(client);
			string content = await response.Content.ReadAsStringAsync();
			if (Case == Scenario.ValidationFail)
			{
				using JsonDocument problem = JsonDocument.Parse(content);
				content = problem.RootElement.GetProperty("errors").GetProperty("Quantity")[0].GetString()!;
			}
			if (response.StatusCode != expected || response.Content.Headers.ContentType?.MediaType != mediaType || content != result)
				throw new InvalidOperationException($"Unexpected response for {Case}: {response.StatusCode} {content}");
		}
	}

	static void Configure(WebApplicationBuilder builder)
	{
		builder.WebHost.UseTestServer();
		builder.Logging.ClearProviders();
	}

	[Benchmark(Baseline = true)]
	public Task Standard() => Measure(standardClient);

	[Benchmark]
	public Task SourceGenerator() => Measure(generatedClient);

	async Task Measure(HttpClient client)
	{
		using HttpResponseMessage response = await Send(client);
		if (response.StatusCode != expected)
			throw new InvalidOperationException($"Unexpected status for {Case}: {response.StatusCode}");
	}

	Task<HttpResponseMessage> Send(HttpClient client) =>
		body is null ? client.GetAsync(path) : Post(client, body);

	async Task<HttpResponseMessage> Post(HttpClient client, string payload)
	{
		using StringContent content = new(payload, Encoding.UTF8, "application/json");
		return await client.PostAsync(path, content);
	}

	// Isolate the scoped case from TestServer and the client. The activation model
	// follows the registration strategy, while the delegate runs the actual route.
	internal async Task CompareScoped(Func<string, Func<Task>, Func<Task>, Task> compare)
	{
		bool scoped = generated.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(GeneratedApi.ScopedEndpoint));
		await compare("Activation", StandardActivation, scoped ? ScopedActivation : DirectActivation);

		var inline = GetDelegate(standard);
		var mapped = GetDelegate(generated);
		await Invoke(standard, inline, verify: true);
		await Invoke(generated, mapped, verify: true);
		await compare("RequestDelegate", () => Invoke(standard, inline), () => Invoke(generated, mapped));

		async Task StandardActivation()
		{
			using var scope = standard.Services.CreateScope();
			var dependency = scope.ServiceProvider.GetRequiredService<StandardWorkload.ScopedValue>();
			if (await Task.FromResult(dependency.Value) != 10) throw new InvalidOperationException();
		}

		async Task ScopedActivation()
		{
			using var scope = generated.Services.CreateScope();
			var endpoint = scope.ServiceProvider.GetRequiredService<GeneratedApi.ScopedEndpoint>();
			if (await endpoint.Handle(default) != 10) throw new InvalidOperationException();
		}

		async Task DirectActivation()
		{
			using var scope = generated.Services.CreateScope();
			var dependency = scope.ServiceProvider.GetRequiredService<ComparisonWorkload.ScopedValue>();
			if (await new GeneratedApi.ScopedEndpoint(dependency).Handle(default) != 10) throw new InvalidOperationException();
		}

		static RequestDelegate GetDelegate(WebApplication app) =>
			((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
				.OfType<RouteEndpoint>().Single(route => route.RoutePattern.RawText == "/scoped").RequestDelegate!;

		static async Task Invoke(WebApplication app, RequestDelegate handler, bool verify = false)
		{
			using var scope = app.Services.CreateScope();
			var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
			context.Request.Method = "GET";
			context.Request.Path = "/scoped";
			using var stream = new MemoryStream();
			context.Response.Body = stream;
			await handler(context);
			if (context.Response.StatusCode != 200 || (verify && Encoding.UTF8.GetString(stream.ToArray()) != "10"))
				throw new InvalidOperationException("Unexpected scoped response.");
		}
	}

	[GlobalCleanup]
	public async Task Cleanup()
	{
		standardClient.Dispose();
		generatedClient.Dispose();
		await standard.DisposeAsync();
		await generated.DisposeAsync();
	}
}
