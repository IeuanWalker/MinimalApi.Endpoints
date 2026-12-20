using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace IeuanWalker.MinimalApi.Endpoints.Generator.Tests;

public class AssemblyManifestTests
{
	const string imports = """
		using Microsoft.AspNetCore.Routing;
		using System.Threading;
		using System.Threading.Tasks;
		using Microsoft.AspNetCore.Builder;
		using Microsoft.AspNetCore.Http;
		using IeuanWalker.MinimalApi.Endpoints;

		""";

	const string shared = """
		namespace Contracts;
		public record Request(string Name);
		public class RequestValidator : Validator<Request> { }
		public class BookingGroup : IEndpointGroup
		{
			public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/bookings");
		}
		""";

	const string feature = """
		namespace Bookings;
		public class Create : IEndpoint<Contracts.Request, string?>
		{
			public static void Configure(RouteHandlerBuilder builder) =>
				builder.Group<Contracts.BookingGroup>().Post("/create").RequestFromBody();

			public Task<string?> Handle(Contracts.Request request, CancellationToken ct) =>
				Task.FromResult<string?>(request.Name);
		}
		""";

	[Fact]
	public async Task HostRefreshesWhenOnlyTheReferencedRouteChanges()
	{
		using AdhocWorkspace workspace = new();
		Solution solution = CreateSolution(workspace);
		string before = await GetHostExtensions(solution);
		before.ShouldContain(".MapPost(\"/create\"");

		Solution edited = EditProject(solution, "Bookings", feature.Replace("/create", "/reserve", StringComparison.Ordinal));
		string after = await GetHostExtensions(edited);
		after.ShouldContain(".MapPost(\"/reserve\"");
		after.ShouldNotContain("/create");
	}

	[Fact]
	public async Task HostRefreshesGroupAndValidationWhenOnlyContractsChange()
	{
		using AdhocWorkspace workspace = new();
		Solution solution = CreateSolution(workspace);
		string before = await GetHostExtensions(solution);
		before.ShouldContain("FluentValidationFilter<global::Contracts.Request>");
		before.ShouldContain("// POST: /bookings/create");

		string updated = shared.Replace("/bookings", "/orders", StringComparison.Ordinal)
			.Replace("public class RequestValidator", "internal class RequestValidator", StringComparison.Ordinal);
		string after = await GetHostExtensions(EditProject(solution, "Contracts", updated));
		after.ShouldContain("// POST: /orders/create");
		after.ShouldNotContain("/bookings");
		after.ShouldNotContain("Contracts.RequestValidator");
		after.ShouldNotContain("FluentValidationFilter<global::Contracts.Request>");
	}

	[Fact]
	public async Task HostDropsAndRestoresRegistrationWhenFeatureIsRemovedAndAdded()
	{
		using AdhocWorkspace workspace = new();
		Solution solution = CreateSolution(workspace);
		string before = await GetHostExtensions(solution);
		before.ShouldContain("AddScoped<global::Bookings.Create>()");

		Solution empty = EditProject(solution, "Bookings", "");
		string after = await GetHostExtensions(empty);
		after.ShouldNotContain("Bookings.Create");
		after.ShouldNotContain("/create");
		(await GetHostExtensions(EditProject(empty, "Bookings", feature))).ShouldBe(before);
	}

	static Solution CreateSolution(AdhocWorkspace workspace)
	{
		AnalyzerFileReference generator = new(typeof(EndpointGenerator).Assembly.Location, new GeneratorLoader());
		Solution solution = workspace.CurrentSolution;
		ProjectId contracts = AddProject("Contracts", shared);
		ProjectId bookings = AddProject("Bookings", feature, contracts);
		AddProject("Host", "internal static class Program { public static void Main() { } }", contracts, bookings);
		return solution;

		ProjectId AddProject(string name, string source, params ProjectId[] references)
		{
			ProjectId id = ProjectId.CreateNewId(name);
			OutputKind kind = name == "Host" ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary;
			solution = solution.AddProject(id, name, name, LanguageNames.CSharp);
			solution = solution.WithProjectCompilationOptions(id, new CSharpCompilationOptions(kind))
				.AddMetadataReferences(id, platformReferences)
				.AddAnalyzerReference(id, generator)
				.AddProjectReferences(id, references.Select(r => new ProjectReference(r)))
				.AddDocument(DocumentId.CreateNewId(id), name + ".cs", SourceText.From(imports + source));
			return id;
		}
	}

	sealed class GeneratorLoader : IAnalyzerAssemblyLoader
	{
		public void AddDependencyLocation(string fullPath) { }
		public System.Reflection.Assembly LoadFromPath(string fullPath) => System.Reflection.Assembly.LoadFrom(fullPath);
	}

	static Solution EditProject(Solution solution, string name, string source)
	{
		DocumentId document = solution.Projects.Single(p => p.Name == name).DocumentIds.Single();
		return solution.WithDocumentText(document, SourceText.From(imports + source));
	}

	// Request only the host. Roslyn must update the referenced compilations and their generators.
	static async Task<string> GetHostExtensions(Solution solution)
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		Project host = solution.Projects.Single(p => p.Name == "Host");
		Compilation compilation = (await host.GetCompilationAsync(ct))!;
		compilation.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
		return compilation.SyntaxTrees.Single(t => t.FilePath.EndsWith("EndpointExtensions.g.cs", StringComparison.Ordinal)).ToString();
	}

	[Fact]
	public void HostWithNoLocalEndpointsComposesCompiledAssembliesInEitherOrder()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		MetadataReference bookings = CompileLibrary("Bookings", feature, contracts);

		MetadataReference reports = CompileLibrary("Reports", """
			namespace Reports;
			public class Export : IEndpointWithoutRequest<string>
			{
				public static void Configure(RouteHandlerBuilder builder) =>
					builder.Group<Contracts.BookingGroup>().Get("/export");

				public Task<string> Handle(CancellationToken ct) => Task.FromResult("export");
			}
			""", contracts);

		string source = Generate("Host", "", contracts, bookings, reports).Extensions;
		source.ShouldBe(Generate("Host", "", reports, bookings, contracts).Extensions);
		source.ShouldContain("AddScoped<global::Reports.Export>()");
		source.ShouldContain("// GET: /bookings/export");
		source.ShouldContain("AddScoped<global::Bookings.Create>()");
		source.Split("Contracts.BookingGroup.Configure(app)").Length.ShouldBe(2);
		source.ShouldContain("// POST: /bookings/create");
		source.ShouldContain("[FromBody] global::Contracts.Request request");
		source.ShouldContain("WithNullableResponse(");
		source.ShouldContain("FluentValidationFilter<global::Contracts.Request>");
		source.Split("AddSingleton<IValidator<global::Contracts.Request>, global::Contracts.RequestValidator>()").Length.ShouldBe(2);
	}

	[Fact]
	public void FeatureManifestOnlyExportsItsOwnPublicTypes()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		var result = Generate("Bookings", feature + """

			internal class Secret : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/secret");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""", contracts);

		result.Extensions.ShouldContain("Bookings.Secret");
		string manifest = result.Run.GeneratedTrees.Single(tree => tree.FilePath.EndsWith("EndpointManifest.g.cs", StringComparison.Ordinal)).ToString();
		manifest.ShouldContain("Bookings.Create");
		manifest.ShouldNotContain("Bookings.Secret");
		manifest.ShouldNotContain("Contracts.RequestValidator");
	}

	[Fact]
	public void MissingGroupManifestReportsErrorInsteadOfMappingAnUngroupedRoute()
	{
		CSharpCompilation library = CSharpCompilation.Create("Contracts",
			[CSharpSyntaxTree.ParseText(imports + shared, cancellationToken: TestContext.Current.CancellationToken)],
			platformReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		var result = Generate("Host", feature, EmitReference(library));
		result.Run.Diagnostics.ShouldContain(d => d.Id == "MINAPI011" && d.Severity == DiagnosticSeverity.Error);
		result.Extensions.ShouldNotContain(".MapPost(");
	}

	[Fact]
	public void DuplicateLocalAndExternalValidatorsReportErrors()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		var result = Generate("Host", """
			namespace Local;
			public class OtherValidator : Validator<Contracts.Request> { }
			""", contracts);

		result.Run.Diagnostics.Count(d => d.Id == "MINAPI007" && d.Severity == DiagnosticSeverity.Error).ShouldBe(2);
	}

	[Fact]
	public void ExternalEndpointHonoursDisableValidationAndReportsValidatorWarnings()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		MetadataReference bookings = CompileLibrary("Bookings", feature.Replace(".RequestFromBody()", ".DisableValidation()", StringComparison.Ordinal), contracts);
		var result = Generate("Host", """
			namespace Local;
			public class Unregistered : FluentValidation.AbstractValidator<Contracts.Request> { }
			""", contracts, bookings);

		result.Extensions.ShouldNotContain("AddEndpointFilter<FluentValidationFilter");
		result.Run.Diagnostics.ShouldContain(d => d.Id == "MINAPI008");
		result.Run.Diagnostics.ShouldContain(d => d.Id == "MINAPI009");
	}

	[Fact]
	public void GroupOnlyLibraryDefersUnusedGroupDiagnosticToHost()
	{
		var library = Generate("Contracts", shared);
		library.Run.Diagnostics.ShouldNotContain(d => d.Id == "MINAPI006");
		var host = Generate("Host", "", EmitReference(library.Output));
		host.Run.Diagnostics.ShouldContain(d => d.Id == "MINAPI006");
	}

	[Fact]
	public void UnsupportedManifestVersionReportsOneErrorForTheAssembly()
	{
		MetadataReference incompatible = CompileLibrary("Future", """
			[assembly: EndpointManifest(99, typeof(Future.First))]
			[assembly: EndpointManifest(99, typeof(Future.Second))]
			namespace Future;
			public class First { }
			public class Second { }
			""");
		var host = Generate("Host", "", incompatible);
		host.Run.Diagnostics.Count(d => d.Id == "MINAPI012").ShouldBe(1);
	}

	// Emit real metadata so the host has no syntax trees for the referenced declarations.
	static MetadataReference CompileLibrary(string name, string source, params MetadataReference[] references)
	{
		var result = Generate(name, source, references);
		result.Run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
		return EmitReference(result.Output);
	}

	static MetadataReference EmitReference(Compilation compilation)
	{
		using MemoryStream stream = new();
		EmitResult emitted = compilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
		emitted.Success.ShouldBeTrue(string.Join(Environment.NewLine, emitted.Diagnostics));
		return MetadataReference.CreateFromImage(stream.ToArray());
	}

	static (Compilation Output, GeneratorDriverRunResult Run, string Extensions) Generate(string name, string source, params MetadataReference[] references)
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		if (name == "Host")
		{
			source += "\ninternal static class Program { public static void Main() { } }";
		}
		CSharpCompilation compilation = CSharpCompilation.Create(name,
			[CSharpSyntaxTree.ParseText(imports + source, cancellationToken: ct)],
			[.. platformReferences, .. references],
			new CSharpCompilationOptions(name == "Host" ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
				nullableContextOptions: NullableContextOptions.Enable));

		GeneratorDriver driver = CSharpGeneratorDriver.Create(new EndpointGenerator());
		GeneratorDriverRunResult run = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _, ct).GetRunResult();
		run.Results.ShouldAllBe(result => result.Exception == null);
		output.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
		return (output, run, run.GeneratedTrees.Single(tree => tree.FilePath.EndsWith("EndpointExtensions.g.cs", StringComparison.Ordinal)).ToString());
	}

	// A test runner's trusted platform list need not include assemblies loaded by the test project.
	static readonly MetadataReference[] platformReferences = GetReferences();

	static MetadataReference[] GetReferences()
	{
		string aspNetPath = Path.GetDirectoryName(typeof(Microsoft.AspNetCore.Builder.WebApplication).Assembly.Location)!;
		string[] platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		return platform.Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal)
				|| Path.GetFileName(path) is "netstandard.dll" or "mscorlib.dll")
			.Concat(Directory.EnumerateFiles(aspNetPath, "Microsoft.*.dll"))
			.Append(typeof(IEndpointBase).Assembly.Location)
			.Append(typeof(FluentValidation.AbstractValidator<>).Assembly.Location)
			.DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
			.Select(path => MetadataReference.CreateFromFile(path))
			.ToArray();
	}
}
