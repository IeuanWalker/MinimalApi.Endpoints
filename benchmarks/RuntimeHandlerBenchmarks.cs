using BenchmarkDotNet.Attributes;
using EndpointBenchmarks;
using IeuanWalker.MinimalApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace MinimalApi.Endpoints.Benchmarks;

/// <summary>
/// Measures invocation of the generated handler delegates without the HTTP pipeline.
/// </summary>
[MemoryDiagnoser]
public class RuntimeHandlerBenchmarks
{
	static readonly Func<Request, NoResponseEndpoint, CancellationToken, Task> asyncNoResponse =
		static async (request, endpoint, ct) => await endpoint.Handle(request, ct);
	static readonly Func<Request, NoResponseEndpoint, CancellationToken, Task> directNoResponse =
		static (request, endpoint, ct) => endpoint.Handle(request, ct);
	static readonly Func<Request, ResponseEndpoint, CancellationToken, Task<int>> asyncResponse =
		static async (request, endpoint, ct) => await endpoint.Handle(request, ct);
	static readonly Func<Request, ResponseEndpoint, CancellationToken, Task<int>> directResponse =
		static (request, endpoint, ct) => endpoint.Handle(request, ct);

	readonly Request request = new(42);
	NoResponseEndpoint noResponse = null!;
	ResponseEndpoint response = null!;
	Func<Request, NoResponseEndpoint, CancellationToken, Task> generatedNoResponse = null!;
	Func<Request, ResponseEndpoint, CancellationToken, Task<int>> generatedResponse = null!;
	WebApplication app = null!;

	[Params(false, true)]
	public bool CompleteAsynchronously { get; set; }

	[GlobalSetup]
	public async Task Setup()
	{
		noResponse = new NoResponseEndpoint(CompleteAsynchronously);
		response = new ResponseEndpoint(CompleteAsynchronously);
		WebApplicationBuilder builder = WebApplication.CreateBuilder();
		app = builder.Build();
		app.MapEndpoints();
		IEnumerable<EndpointDataSource> sources = ((IEndpointRouteBuilder)app).DataSources;
		RouteEndpoint[] routes = [.. sources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()];
		generatedNoResponse = GetHandler<Func<Request, NoResponseEndpoint, CancellationToken, Task>>(routes, "/benchmark/no-response");
		generatedResponse = GetHandler<Func<Request, ResponseEndpoint, CancellationToken, Task<int>>>(routes, "/benchmark/response");
		await asyncNoResponse(request, noResponse, CancellationToken.None);
		await directNoResponse(request, noResponse, CancellationToken.None);
		await generatedNoResponse(request, noResponse, CancellationToken.None);
		if (await asyncResponse(request, response, CancellationToken.None) != request.Value ||
			await directResponse(request, response, CancellationToken.None) != request.Value ||
			await generatedResponse(request, response, CancellationToken.None) != request.Value)
		{
			throw new InvalidOperationException("Handler results do not match.");
		}
	}

	[Benchmark]
	public Task AsyncWrapper_NoResponse() => asyncNoResponse(request, noResponse, CancellationToken.None);

	[Benchmark]
	public Task DirectTask_NoResponse() => directNoResponse(request, noResponse, CancellationToken.None);

	[Benchmark]
	public Task Generated_NoResponse() => generatedNoResponse(request, noResponse, CancellationToken.None);

	[Benchmark]
	public Task<int> AsyncWrapper_Response() => asyncResponse(request, response, CancellationToken.None);

	[Benchmark]
	public Task<int> DirectTask_Response() => directResponse(request, response, CancellationToken.None);

	[Benchmark]
	public Task<int> Generated_Response() => generatedResponse(request, response, CancellationToken.None);

	[GlobalCleanup]
	public async Task Cleanup() => await app.DisposeAsync();

	static T GetHandler<T>(RouteEndpoint[] routes, string path) where T : Delegate
	{
		System.Reflection.MethodInfo method = routes.Single(route => route.RoutePattern.RawText == path)
			.Metadata.GetMetadata<System.Reflection.MethodInfo>()!;
		if (method.IsStatic)
		{
			return method.CreateDelegate<T>();
		}

		// C# can implement a non-capturing lambda as an instance method on a compiler-generated singleton.
		object target = method.DeclaringType!.GetFields(
			System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
			.Single(field => field.FieldType == method.DeclaringType).GetValue(null)!;
		return method.CreateDelegate<T>(target);
	}

	public sealed record Request(int Value);

	// Optional defaults keep these cached-delegate fixtures on container activation in both revisions.
	public sealed class NoResponseEndpoint(bool completeAsynchronously = false) : IEndpointWithoutResponse<Request>
	{
		public static void Configure(RouteHandlerBuilder builder) => builder.Post("/benchmark/no-response").RequestFromBody();

		public Task Handle(Request request, CancellationToken ct) =>
			completeAsynchronously ? CompleteAsync() : Task.CompletedTask;

		static async Task CompleteAsync() => await Task.Yield();
	}

	public sealed class ResponseEndpoint(bool completeAsynchronously = false) : IEndpoint<Request, int>
	{
		public static void Configure(RouteHandlerBuilder builder) => builder.Post("/benchmark/response").RequestFromBody();

		public Task<int> Handle(Request request, CancellationToken ct) =>
			completeAsynchronously ? CompleteAsync(request.Value) : Task.FromResult(request.Value);

		static async Task<int> CompleteAsync(int value)
		{
			await Task.Yield();
			return value;
		}
	}
}
