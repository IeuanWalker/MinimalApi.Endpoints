using System.Net.Http.Json;
using System.Runtime.Loader;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MinimalApi.Endpoints.Benchmarks;

[MemoryDiagnoser]
public class StartupBenchmarks
{
	public enum Workload { Small, Shared, Large }

	[ParamsSource(nameof(Workloads))]
	public Workload Case { get; set; }

	public static IEnumerable<Workload> Workloads => Environment.GetEnvironmentVariable("BENCHMARK_FULL") == "true"
		? Enum.GetValues<Workload>() : [Workload.Small, Workload.Shared];

	Action<WebApplicationBuilder> register = null!;
	Action<WebApplication> map = null!;
	WebApplicationBuilder? builder;
	WebApplication? app;
	HttpClient? client;
	AssemblyLoadContext context = null!;

	[GlobalSetup]
	public async Task Compile()
	{
		// Build a real generated host once. Only the generated calls and host lifecycle are measured.
		context = new AssemblyLoadContext("Startup", isCollectible: true);
		int count = Case == Workload.Large ? 1000 : 10;
		string endpoints = string.Join("\n", Enumerable.Range(0, count).Select(i => $$"""
			public record Input{{i}}(int Value);
			public class Check{{i}} : Validator<Input{{i}}> { }
			public class Create{{i}}{{(i == 1 ? "(int value = 42)" : "")}} : IEndpoint<Input{{i}}, int>{{(i == 2 ? ", IDisposable" : "")}}
			{
				public static void Configure(RouteHandlerBuilder b) => b.Post("/items/{{i}}").RequestFromBody();
				public Task<int> Handle(Input{{i}} request, CancellationToken ct) => Task.FromResult({{(i == 1 ? "value" : "request.Value")}});
				{{(i == 2 ? "public void Dispose() { }" : "")}}
			}
			"""));
		var host = FixtureCompiler.Host(FixtureCompiler.Parse(endpoints), FixtureCompiler.Parse("""
			namespace BenchHost;
			public static class Bootstrap
			{
				public static void Register(WebApplicationBuilder builder) => builder.AddEndpoints();
				public static void Map(WebApplication app) => app.MapEndpoints();
			}
			"""));
		if (Case == Workload.Shared)
		{
			byte[] feature = FixtureCompiler.Feature(0);
			context.LoadFromStream(new MemoryStream(feature));
			host = host.AddReferences(MetadataReference.CreateFromImage(feature))
				.AddSyntaxTrees(FixtureCompiler.Parse("[assembly: IncludeEndpointsFrom<Library0.Create>]"));
		}
		Type bootstrap = context.LoadFromStream(new MemoryStream(FixtureCompiler.Emit(host))).GetType("BenchHost.Bootstrap", true)!;
		register = bootstrap.GetMethod("Register")!.CreateDelegate<Action<WebApplicationBuilder>>();
		map = bootstrap.GetMethod("Map")!.CreateDelegate<Action<WebApplication>>();
		await StartHost();
		try
		{
			await FirstRequest();
			await OptionalConstructor();
			await DisposableEndpoint();
			if (Case == Workload.Shared) await Request("/feature/0");
			await OpenApi();
		}
		finally { await Cleanup(); }
	}

	[IterationSetup(Target = nameof(AddEndpoints))]
	public void PrepareBuilder()
	{
		builder = WebApplication.CreateBuilder(Array.Empty<string>());
		builder.Logging.ClearProviders();
		builder.WebHost.UseTestServer();
		builder.Services.AddOpenApi();
	}

	[Benchmark]
	public void AddEndpoints() => register(builder!);

	[IterationSetup(Target = nameof(MapEndpoints))]
	public void BuildHost()
	{
		PrepareBuilder();
		AddEndpoints();
		app = builder!.Build();
	}

	[Benchmark]
	public void MapEndpoints() => map(app!);

	[IterationSetup(Target = nameof(StartHost))]
	public void VerifyFreshHost()
	{
		if (app != null) throw new InvalidOperationException("Previous host was not disposed.");
	}

	[Benchmark]
	public async Task StartHost()
	{
		BuildHost();
		MapEndpoints();
		app!.MapOpenApi();
		await app!.StartAsync();
	}

	[IterationSetup(Targets = [nameof(FirstRequest), nameof(OptionalConstructor), nameof(DisposableEndpoint), nameof(OpenApi)])]
	public void PrepareClient()
	{
		StartHost().GetAwaiter().GetResult();
		client = app!.GetTestClient();
	}

	[Benchmark]
	public Task FirstRequest() => Request("/items/0");

	[Benchmark]
	public Task OptionalConstructor() => Request("/items/1");

	[Benchmark]
	public Task DisposableEndpoint() => Request("/items/2");

	async Task Request(string path)
	{
		client ??= app!.GetTestClient();
		using var response = await client.PostAsJsonAsync(path, new { Value = 42 });
		response.EnsureSuccessStatusCode();
		if (await response.Content.ReadAsStringAsync() != "42") throw new InvalidOperationException(path);
	}

	[Benchmark]
	public async Task OpenApi()
	{
		using var response = await client!.GetAsync("/openapi/v1.json");
		response.EnsureSuccessStatusCode();
		if (response.Content.Headers.ContentLength == 0) throw new InvalidOperationException("Empty document");
	}

	[IterationCleanup]
	public void AfterIteration() => Cleanup().GetAwaiter().GetResult();

	async Task Cleanup()
	{
		client?.Dispose();
		client = null;
		// AddEndpoints only registers services. Build outside the timed call so the host owns cleanup.
		app ??= builder?.Build();
		builder = null;
		if (app != null) await app.DisposeAsync();
		app = null;
	}

	[GlobalCleanup]
	public void Unload() => context.Unload();
}
