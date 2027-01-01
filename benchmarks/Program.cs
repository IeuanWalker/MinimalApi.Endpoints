using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using IeuanWalker.MinimalApi.Endpoints.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MinimalApi.Endpoints.Benchmarks;

static class Program
{
	public static async Task Main(string[] args)
	{
		if (args is ["--paired", var path, var launch])
			await PairedRunner.Run(path, int.Parse(launch));
		else if (args is ["--concurrent", var output])
			await ConcurrentRunner.Run(output);
		else
			BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
	}
}

[MemoryDiagnoser]
public class GeneratorBenchmarks
{
	public static IEnumerable<int> Sizes => Environment.GetEnvironmentVariable("BENCHMARK_FULL") == "true"
		? [10, 100, 500, 1000] : [10, 100];

	[ParamsSource(nameof(Sizes))]
	public int EndpointCount { get; set; }

	CSharpCompilation original = null!;
	CSharpCompilation handlerEdit = null!;
	CSharpCompilation routeEdit = null!;
	GeneratorDriver baseline = null!;

	[GlobalSetup]
	public void Setup()
	{
		string[] platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		SyntaxTree[] endpoints = [.. Enumerable.Range(0, EndpointCount).Select(i => ParseEndpoint(i))];
		original = CSharpCompilation.Create("BenchHost",
			[.. endpoints, CSharpSyntaxTree.ParseText("return;")],
			platform.DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
				.Select(path => MetadataReference.CreateFromFile(path)),
			new CSharpCompilationOptions(OutputKind.ConsoleApplication));

		handlerEdit = original.ReplaceSyntaxTree(endpoints[0], ParseEndpoint(0, result: 123));
		routeEdit = original.ReplaceSyntaxTree(endpoints[0], ParseEndpoint(0, route: "changed"));

		baseline = Generate();
		string source = Registration(baseline);
		if (source.Split(".MapPost(").Length - 1 != EndpointCount ||
			source.Split(".AddEndpointFilter<").Length - 1 != EndpointCount ||
			Registration(EditHandler()) != source || Registration(EditRoute()) == source)
		{
			throw new InvalidOperationException("Unexpected endpoint, filter or incremental output.");
		}
	}

	// Reuse the original driver snapshot so every invocation applies the same edit.
	[Benchmark]
	public GeneratorDriver Generate() =>
		CSharpGeneratorDriver.Create(new EndpointGenerator()).RunGenerators(original);

	[Benchmark]
	public GeneratorDriver EditHandler() => baseline.RunGenerators(handlerEdit);

	[Benchmark]
	public GeneratorDriver EditRoute() => baseline.RunGenerators(routeEdit);

	static string Registration(GeneratorDriver driver) => driver.GetRunResult().GeneratedTrees
		.Single(tree => tree.FilePath.EndsWith("EndpointExtensions.g.cs", StringComparison.Ordinal)).ToString();

	static SyntaxTree ParseEndpoint(int i, int result = 1, string route = "items") =>
		CSharpSyntaxTree.ParseText($$"""
			using System.Threading;
			using System.Threading.Tasks;
			using IeuanWalker.MinimalApi.Endpoints;
			using Microsoft.AspNetCore.Builder;
			namespace Feature{{i}};
			public record Request(string Name);
			public class RequestValidator : Validator<Request> { }
			public class Create : IEndpoint<Request, int>
			{
				public static void Configure(RouteHandlerBuilder builder)
					=> builder.Post("/{{route}}/{{i}}").RequestFromBody();
				public Task<int> Handle(Request request, CancellationToken ct)
					=> Task.FromResult({{result}});
			}
			""", path: $"Feature{i}.cs");
}
