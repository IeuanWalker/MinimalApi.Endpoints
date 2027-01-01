using BenchmarkDotNet.Attributes;
using MinimalApi.TestFixtures;
using IeuanWalker.MinimalApi.Endpoints.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MinimalApi.Endpoints.Benchmarks;

// Mirrors AssemblyManifestTests: compile real library metadata so the host cannot see its source.
static class FixtureCompiler
{
	static readonly MetadataReference[] platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
		.Split(Path.PathSeparator).DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
		.Select(path => MetadataReference.CreateFromFile(path)).ToArray();

	internal const string Imports = """
		using System;
		using System.Threading;
		using System.Threading.Tasks;
		using Microsoft.AspNetCore.Builder;
		using Microsoft.AspNetCore.Routing;
		using Microsoft.Extensions.DependencyInjection;
		using IeuanWalker.MinimalApi.Endpoints;

		""";

	internal static SyntaxTree Parse(string code) => CSharpSyntaxTree.ParseText(Imports + code);

	internal static CSharpCompilation Host(params SyntaxTree[] trees) =>
		CSharpCompilation.Create("BenchHost", [Parse("return;"), .. trees], platform,
			new CSharpCompilationOptions(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Release));

	internal static byte[] Emit(CSharpCompilation input)
	{
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new EndpointGenerator());
		driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
		using MemoryStream stream = new();
		var result = output.Emit(stream);
		if (!result.Success || diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
			throw new InvalidOperationException(string.Join(Environment.NewLine,
				result.Diagnostics.Concat(diagnostics).Where(d => d.Severity == DiagnosticSeverity.Error)));
		return stream.ToArray();
	}

	internal static byte[] Feature(int index, bool validator = true) =>
		Emit(CSharpCompilation.Create($"Feature{index}", [Parse($$"""
			namespace Library{{index}};
			public record Request(int Value);
			{{(validator ? "public class Check : Validator<Request> { }" : "")}}
			public class Create : IEndpoint<Request, int>
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Post("/feature/{{index}}").RequestFromBody();
				public Task<int> Handle(Request request, CancellationToken ct) => Task.FromResult(request.Value);
			}
			""")], platform, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release)));
}

[MemoryDiagnoser]
public class ScenarioBenchmarks
{
	public enum Edit
	{
		NoChanges, Unrelated, AddEndpoint, RemoveEndpoint, Constructor, KeyedService,
		AddValidator, RemoveValidator, ChangeGroup, LargeGroup, MissingVerb, DuplicateRoute,
		DuplicateValidator, ImportFeature, ImportMany, SharedValidator
	}

	[ParamsAllValues]
	public Edit Change { get; set; }

	GeneratorDriver baseline = null!;
	CSharpCompilation changed = null!;

	[GlobalSetup]
	public void Setup()
	{
		const string validator = "public class Check : Validator<Input> { }";
		const string group = """
			public class BookingGroup : IEndpointGroup
			{
				public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/bookings");
			}
			""";
		static SyntaxTree Endpoint(int i, string constructor = "", string? route = null) => FixtureCompiler.Parse($$"""
			public class Endpoint{{i}}{{constructor}} : IEndpoint<Input, int>
			{
				public static void Configure(RouteHandlerBuilder builder) =>
					{{(route == "" ? "builder.WithName(\"Missing\")" : $"builder.Group<BookingGroup>().Post(\"/{route ?? i.ToString()}\").RequestFromBody()")}};
				public Task<int> Handle(Input request, CancellationToken ct) => Task.FromResult(request.Value);
			}
			""");

		var first = Endpoint(0);
		var validation = FixtureCompiler.Parse(validator);
		var grouping = FixtureCompiler.Parse(group);
		var original = FixtureCompiler.Host(first, grouping, FixtureCompiler.Parse("public record Input(int Value);"),
			Endpoint(1), Endpoint(2));
		if (Change == Edit.LargeGroup)
			original = original.AddSyntaxTrees(Enumerable.Range(3, 997).Select(i => Endpoint(i)));
		if (Change != Edit.AddValidator) original = original.AddSyntaxTrees(validation);
		if (Change == Edit.ImportFeature)
		{
			var library = CSharpCompilation.Create("Bookings", [FixtureCompiler.Parse(ManifestSources.FeatureWithValidator("public"))],
				original.References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
			original = original.AddReferences(MetadataReference.CreateFromImage(FixtureCompiler.Emit(library)))
				.AddSyntaxTrees(FixtureCompiler.Parse(ManifestSources.includeFeature));
		}
		if (Change is Edit.ImportMany or Edit.SharedValidator)
		{
			for (int i = 0; i < (Change == Edit.ImportMany ? 8 : 1); i++)
				original = original.AddReferences(MetadataReference.CreateFromImage(FixtureCompiler.Feature(i)))
					.AddSyntaxTrees(FixtureCompiler.Parse($"[assembly: IncludeEndpointsFrom<Library{i}.Create>]"));
		}

		changed = Change switch
		{
			Edit.NoChanges or Edit.ImportFeature or Edit.ImportMany => original,
			Edit.Unrelated => original.AddSyntaxTrees(FixtureCompiler.Parse("class Unrelated { }")),
			Edit.AddEndpoint => original.AddSyntaxTrees(Endpoint(3)),
			Edit.RemoveEndpoint => original.RemoveSyntaxTrees(first),
			Edit.Constructor => original.ReplaceSyntaxTree(first, Endpoint(0, "(IServiceProvider services)")),
			Edit.KeyedService => original.ReplaceSyntaxTree(first, Endpoint(0, "([FromKeyedServices(\"main\")] object service)")),
			Edit.AddValidator => original.AddSyntaxTrees(validation),
			Edit.RemoveValidator => original.RemoveSyntaxTrees(validation),
			Edit.ChangeGroup or Edit.LargeGroup => original.ReplaceSyntaxTree(grouping, FixtureCompiler.Parse(group.Replace("/bookings", "/items"))),
			Edit.MissingVerb => original.ReplaceSyntaxTree(first, Endpoint(0, route: "")),
			Edit.DuplicateRoute => original.AddSyntaxTrees(Endpoint(3, route: "1")),
			Edit.DuplicateValidator => original.AddSyntaxTrees(FixtureCompiler.Parse(validator.Replace("Check", "Other"))),
			Edit.SharedValidator => original.ReplaceReference(original.References.Last(),
				MetadataReference.CreateFromImage(FixtureCompiler.Feature(0, validator: false))),
			_ => throw new ArgumentOutOfRangeException()
		};
		baseline = CSharpGeneratorDriver.Create(new EndpointGenerator());
		if (Change is not (Edit.ImportFeature or Edit.ImportMany)) baseline = baseline.RunGenerators(original);

		if (Change == Edit.LargeGroup && original.SyntaxTrees.Length != changed.SyntaxTrees.Length)
			throw new InvalidOperationException("A group edit must preserve the existing endpoints.");

		var run = Generate().GetRunResult();
		string? expected = Change switch { Edit.MissingVerb => "MINAPI001", Edit.DuplicateValidator => "MINAPI007", _ => null };
		var errors = run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
		if (run.Results.Any(r => r.Exception != null) || (expected == null ? errors.Length != 0 : !errors.Any(e => e.Id == expected)))
			throw new InvalidOperationException(string.Join(Environment.NewLine, run.Diagnostics));
		string code = run.GeneratedTrees.Single(t => t.FilePath.EndsWith("EndpointExtensions.g.cs", StringComparison.Ordinal)).ToString();
		int count = Change switch
		{
			Edit.LargeGroup => 1000, Edit.ImportMany => 11, Edit.RemoveEndpoint or Edit.MissingVerb => 2,
			Edit.ImportFeature or Edit.SharedValidator or Edit.AddEndpoint or Edit.DuplicateRoute => 4, _ => 3
		};
		if (code.Split(".MapPost(").Length - 1 != count ||
			(Change == Edit.SharedValidator && code.Contains("Library0.Check")) ||
			(Change is Edit.ChangeGroup or Edit.LargeGroup && !code.Contains("/items")))
			throw new InvalidOperationException($"Unexpected output for {Change}");
	}

	[Benchmark]
	public GeneratorDriver Generate() => baseline.RunGenerators(changed);
}
