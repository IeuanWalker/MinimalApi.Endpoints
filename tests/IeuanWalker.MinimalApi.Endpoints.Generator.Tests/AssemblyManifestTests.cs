using static global::MinimalApi.TestFixtures.ManifestSources;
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

	[Theory]
	[InlineData("public", false)]
	[InlineData("internal", false)]
	[InlineData("internal", true)]
	public Task FeatureManifestCapturesValidatorVisibilityAndValidationSettings(string accessibility, bool disabled)
	{
		string source = FeatureWithValidator(accessibility, disabled ? ".DisableValidation()" : "");
		return Verify(Generate("Feature", source).Driver).UseParameters(accessibility, disabled);
	}

	[Fact]
	public Task HostFailsWhenAnExportedEndpointLosesItsInternalValidator()
	{
		string source = FeatureWithValidator("internal");
		(Compilation Output, GeneratorDriver Driver, string? Extensions) library = Generate("Feature", source);
		library.Extensions.ShouldBeNull();
		library.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI013");

		MetadataReference reference = EmitReference(library.Output);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", includeFeature, reference);
		host.Driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI013").Severity.ShouldBe(DiagnosticSeverity.Error);

		(Compilation Output, GeneratorDriver Driver, string? Extensions) replacement = Generate("Host", includeFeature + "internal class HostValidator : Validator<Contracts.Request> { }", reference);
		replacement.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI013");
		replacement.Extensions!.ShouldContain("FluentValidationFilter<global::Contracts.Request>");
		return Verify(host.Driver);
	}

	[Theory]
	[InlineData("public", "")]
	[InlineData("internal", ".DisableValidation()")]
	public Task HostBuildsWhenValidatorIsPublicOrValidationIsDisabled(string accessibility, string option)
	{
		string source = FeatureWithValidator(accessibility, option);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", includeFeature, CompileLibrary("Feature", source));
		return Verify(host.Driver).UseParameters(accessibility);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void UnrelatedHostEditCachesRegistrationUntilReferencedRouteChanges(bool includeLocalEndpoints)
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		MetadataReference bookings = CompileLibrary("Bookings", feature, contracts);
		SyntaxTree unrelated = CSharpSyntaxTree.ParseText("class Unrelated { }", cancellationToken: ct);
		string local = includeLocalEndpoints ? """
			public class Local : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/local");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""" : "";
		CSharpCompilation host = CSharpCompilation.Create("Host",
			[CSharpSyntaxTree.ParseText(imports + includeBookings + "return;\n" + local, cancellationToken: ct), unrelated],
			[.. platformReferences, contracts, bookings],
			new CSharpCompilationOptions(OutputKind.ConsoleApplication));
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new EndpointGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

		driver = driver.RunGenerators(host, ct);
		host = host.ReplaceSyntaxTree(unrelated, CSharpSyntaxTree.ParseText("class Unrelated { int Value; }", cancellationToken: ct));
		driver = driver.RunGenerators(host, ct);
		OutputReason(driver, "EndpointRegistration").ShouldBe(IncrementalStepRunReason.Cached);
		OutputReason(driver, "EndpointManifest").ShouldBe(IncrementalStepRunReason.Cached);

		MetadataReference updated = CompileLibrary("Bookings", feature.Replace("/create", "/reserve", StringComparison.Ordinal), contracts);
		driver = driver.RunGenerators(host.ReplaceReference(bookings, updated), ct);
		OutputReason(driver, "EndpointRegistration").ShouldBe(IncrementalStepRunReason.Modified);
		OutputReason(driver, "EndpointManifest").ShouldBe(IncrementalStepRunReason.Cached);
		driver.GetRunResult().GeneratedTrees.Single(tree => tree.FilePath.EndsWith("EndpointExtensions.g.cs", StringComparison.Ordinal))
			.ToString().ShouldContain(".MapPost(\"/reserve\"");
	}

	[Fact]
	public void HandlerEditMovesDiagnosticsWithoutRegeneratingSourceUntilTheRouteChanges()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		string source = imports + """
			return;
			public class Local : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/local");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			public class Unused : IEndpointGroup
			{
				public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/unused");
			}
			""";
		SyntaxTree original = CSharpSyntaxTree.ParseText(source, path: "Local.cs", cancellationToken: ct);
		CSharpCompilation host = CSharpCompilation.Create("Host", [original], platformReferences,
			new CSharpCompilationOptions(OutputKind.ConsoleApplication));
		GeneratorDriver driver = CSharpGeneratorDriver.Create([new EndpointGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(host, ct);
		int originalStart = driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI006").Location.SourceSpan.Start;

		string edited = source.Replace("Task.CompletedTask", "Task.Delay(1000, ct)", StringComparison.Ordinal);
		SyntaxTree bodyEdit = CSharpSyntaxTree.ParseText(edited, path: "Local.cs", cancellationToken: ct);
		host = host.ReplaceSyntaxTree(original, bodyEdit);
		driver = driver.RunGenerators(host, ct);
		OutputReason(driver, "EndpointRegistration").ShouldBe(IncrementalStepRunReason.Cached);
		OutputReason(driver, "EndpointManifest").ShouldBe(IncrementalStepRunReason.Cached);
		driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI006").Location.SourceSpan.Start
			.ShouldBe(originalStart + edited.Length - source.Length);

		SyntaxTree routeEdit = CSharpSyntaxTree.ParseText(edited.Replace("/local", "/changed", StringComparison.Ordinal),
			path: "Local.cs", cancellationToken: ct);
		driver = driver.RunGenerators(host.ReplaceSyntaxTree(bodyEdit, routeEdit), ct);
		OutputReason(driver, "EndpointRegistration").ShouldBe(IncrementalStepRunReason.Modified);
		OutputReason(driver, "EndpointManifest").ShouldBe(IncrementalStepRunReason.Modified);
		driver.GetRunResult().GeneratedTrees.Single(tree => tree.FilePath.EndsWith("EndpointExtensions.g.cs", StringComparison.Ordinal))
			.ToString().ShouldContain(".MapGet(\"/changed\"");
		driver.GetRunResult().GeneratedTrees.Single(tree => tree.FilePath.EndsWith("EndpointManifest.g.cs", StringComparison.Ordinal))
			.ToString().ShouldContain("Pattern = \"/changed\"");
	}

	static IncrementalStepRunReason OutputReason(GeneratorDriver driver, string name) =>
		driver.GetRunResult().Results.Single().TrackedOutputSteps.Values.SelectMany(steps => steps)
			.Single(step => step.Inputs.Any(input => input.Source.Name == name))
			.Outputs.Single().Reason;

	[Fact]
	public async Task HostRefreshesWhenOnlyTheReferencedRouteChanges()
	{
		using AdhocWorkspace workspace = new();
		Solution solution = CreateSolution(workspace);
		string before = await GetHostExtensions(solution);
		before.ShouldContain(".MapPost(\"/create\"");

		Solution edited = EditProject(solution, "Bookings", feature.Replace("/create", "/reserve", StringComparison.Ordinal));
		string after = await GetHostExtensions(edited);
		await Verify(after, "cs");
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
		Solution edited = EditProject(solution, "Contracts", updated);
		string after = await GetHostExtensions(edited);
		// Workspace compilation diagnostics exclude generator diagnostics. Run the host driver
		// against the same project references to check the validation error explicitly.
		CancellationToken ct = TestContext.Current.CancellationToken;
		Project host = edited.Projects.Single(p => p.Name == "Host").WithAnalyzerReferences([]);
		Compilation input = (await host.GetCompilationAsync(ct))!;
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new EndpointGenerator()).RunGenerators(input, ct);
		driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI013").Severity.ShouldBe(DiagnosticSeverity.Error);
		(await GetHostExtensions(EditProject(edited, "Contracts", shared))).ShouldBe(before);
		await Verify(after, "cs");
	}

	[Fact]
	public Task InternalValidatorInContractsIsDetectedByHostForSeparateFeature()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared.Replace("public class RequestValidator", "internal class RequestValidator", StringComparison.Ordinal));
		MetadataReference bookings = CompileLibrary("Bookings", feature, contracts);
		GeneratorDriver driver = Generate("Host", includeBookings, bookings, contracts).Driver;
		Diagnostic error = driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI013");
		error.Severity.ShouldBe(DiagnosticSeverity.Error);
		error.GetMessage().ShouldContain("Bookings.Create");
		error.GetMessage().ShouldContain("Contracts.Request");
		return Verify(driver);
	}

	[Fact]
	public void AddingAndRemovingOnlyTheValidatorMarkerRefreshesHostDiagnostics()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		MetadataReference contracts = CompileLibrary("Contracts", "namespace Models; public record Request(string Name);");
		MetadataReference empty = CompileLibrary("Validation", "", contracts);
		MetadataReference marked = CompileLibrary("Validation", "internal class Hidden : Validator<Models.Request> { }", contracts);
		string source = imports + """
			return;
			internal class Local : IEndpointWithoutResponse<Models.Request>
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Post("/local");
				public Task Handle(Models.Request request, CancellationToken ct) => Task.CompletedTask;
			}
			""";
		CSharpCompilation host = CSharpCompilation.Create("Host",
			[CSharpSyntaxTree.ParseText(source, cancellationToken: ct)], [.. platformReferences, contracts, empty],
			new CSharpCompilationOptions(OutputKind.ConsoleApplication));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new EndpointGenerator()).RunGenerators(host, ct);
		driver.GetRunResult().Diagnostics.ShouldBeEmpty();
		driver = driver.RunGenerators(host.ReplaceReference(empty, marked), ct);
		driver.GetRunResult().Diagnostics.Single().Id.ShouldBe("MINAPI013");
		driver = driver.RunGenerators(host, ct);
		driver.GetRunResult().Diagnostics.ShouldBeEmpty();
	}

	[Fact]
	public Task ValidatorOnlyLibraryMarksExternalModelWithoutExportingValidator()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared.Replace("public class RequestValidator : Validator<Request> { }", "", StringComparison.Ordinal));
		MetadataReference bookings = CompileLibrary("Bookings", feature, contracts);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) validators = Generate("Validation", "internal class Hidden : Validator<Contracts.Request> { }", contracts);
		MetadataReference validation = EmitReference(validators.Output);

		(Compilation Output, GeneratorDriver Driver, string? Extensions) missing = Generate("Host", includeBookings, contracts, bookings, validation);
		missing.Driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI013").Severity.ShouldBe(DiagnosticSeverity.Error);

		(Compilation Output, GeneratorDriver Driver, string? Extensions) replacement = Generate("Host", includeBookings + "internal class Replacement : Validator<Contracts.Request> { }", contracts, bookings, validation);
		replacement.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI013");
		replacement.Extensions!.ShouldContain("FluentValidationFilter<global::Contracts.Request>");

		MetadataReference disabled = CompileLibrary("Bookings", feature.Replace(".RequestFromBody()", ".DisableValidation()", StringComparison.Ordinal), contracts);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) optedOut = Generate("Host", includeBookings, contracts, disabled, validation);
		optedOut.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI013");
		optedOut.Extensions!.ShouldNotContain("FluentValidationFilter<");
		return Verify(validators.Driver);
	}

	[Fact]
	public async Task HostDropsAndRestoresRegistrationWhenFeatureIsRemovedAndAdded()
	{
		using AdhocWorkspace workspace = new();
		Solution solution = CreateSolution(workspace);
		string before = await GetHostExtensions(solution);
		before.ShouldContain("new global::Bookings.Create()");

		Solution empty = EditProject(solution, "Bookings", "namespace Bookings; public class Marker { }");
		string after = await GetHostExtensions(empty);

		(await GetHostExtensions(EditProject(empty, "Bookings", feature))).ShouldBe(before);
		await Verify(after, "cs");
	}

	static Solution CreateSolution(AdhocWorkspace workspace)
	{
		AnalyzerFileReference generator = new(typeof(EndpointGenerator).Assembly.Location, new GeneratorLoader());
		Solution solution = workspace.CurrentSolution;
		ProjectId contracts = AddProject("Contracts", shared);
		ProjectId bookings = AddProject("Bookings", feature, contracts);
		AddProject("Host", includeBookings + "internal static class Program { public static void Main() { } }", contracts, bookings);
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
	public Task OnlyHostSelectedAssembliesContributeRoutes()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared + """

			public class Admin : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/admin");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""");
		MetadataReference bookings = CompileLibrary("Bookings", "[assembly: IncludeEndpointsFrom<Contracts.Admin>]\n" + feature + """

			public class ListBookings : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/list");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""", contracts);

		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", includeBookings + "[assembly: IncludeEndpointsFrom(typeof(Bookings.Create))]", bookings, contracts);
		string extensions = host.Extensions.ShouldNotBeNull();
		extensions.ShouldNotContain("Contracts.Admin");
		extensions.ShouldNotContain("/admin");
		extensions.ShouldContain("Contracts.BookingGroup.Configure(app)");
		extensions.ShouldContain("FluentValidationFilter<global::Contracts.Request>");
		extensions.ShouldContain("Bookings.ListBookings");
		extensions.Split("new global::Bookings.Create()").Length.ShouldBe(2);
		return Verify(host.Driver);
	}

	[Fact]
	public Task HostWithoutOptInMapsOnlyLocalEndpoints()
	{
		MetadataReference dependency = CompileLibrary("Dependency", """
			namespace Diagnostics;
			public class Ping : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/diagnostics");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""");
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			namespace Diagnostics;
			public class Ping : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/local");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""", dependency);
		host.Driver.GetRunResult().Diagnostics.ShouldBeEmpty();
		string extensions = host.Extensions.ShouldNotBeNull();
		extensions.ShouldContain("/local");
		extensions.ShouldNotContain("/diagnostics");
		return Verify(host.Driver);
	}

	[Fact]
	public Task ExplicitlyIncludedAssemblyWithoutManifestReportsError()
	{
		MetadataReference plain = CompileLibrary("Plain", "namespace Plain; public class Marker { }");
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", "[assembly: IncludeEndpointsFrom<Plain.Marker>]", plain);
		host.Driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI016").Severity.ShouldBe(DiagnosticSeverity.Error);
		return Verify(host.Driver);
	}

	[Fact]
	public async Task HostOptInCanBeAddedAndRemovedWithoutChangingTheFeature()
	{
		using AdhocWorkspace workspace = new();
		const string program = "internal static class Program { public static void Main() { } }";
		Solution original = EditProject(CreateSolution(workspace), "Host", program);
		string before = await GetHostExtensions(original);
		before.ShouldNotContain("Bookings.Create");
		Solution selected = EditProject(original, "Host", includeBookings + program);
		(await GetHostExtensions(selected)).ShouldContain("Bookings.Create");
		(await GetHostExtensions(EditProject(selected, "Host", program))).ShouldBe(before);
	}

	[Fact]
	public Task HostWithNoLocalEndpointsComposesCompiledAssembliesInEitherOrder()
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

		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", includeBookings + "[assembly: IncludeEndpointsFrom<Reports.Export>]", contracts, bookings, reports);
		host.Extensions.ShouldBe(Generate("Host", includeBookings + "[assembly: IncludeEndpointsFrom<Reports.Export>]", reports, bookings, contracts).Extensions);
		return Verify(host.Driver);
	}

	[Fact]
	public Task HostCanImportValidatorAndFeatureNamespacesWithoutAmbiguousExtensions()
	{
		MetadataReference validators = CompileLibrary("Shared", """
			namespace Shared;
			public record Input(string Name);
			public class InputValidator : Validator<Input> { }
			""");
		MetadataReference featureLibrary = CompileLibrary("Feature", """
			namespace Feature;
			public class Save : IEndpointWithoutResponse<Shared.Input>
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Post("/save");
				public Task Handle(Shared.Input request, CancellationToken ct) => Task.CompletedTask;
			}
			""", validators);

		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			using Host;
			using Shared;
			using Feature;

			[assembly: IncludeEndpointsFrom<Save>]
			var builder = WebApplication.CreateBuilder();
			builder.AddEndpoints();
			var app = builder.Build();
			app.MapEndpoints();
			""", validators, featureLibrary);
		return Verify(host.Driver);
	}

	[Fact]
	public Task InternalHostEndpointIsRegisteredLocallyWithoutWarning()
	{
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			internal class LocalEndpoint : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/local");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""");
		return Verify(host.Driver);
	}

	[Fact]
	public Task FeatureManifestOnlyExportsItsOwnPublicTypes()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) result = Generate("Bookings", feature + """

			internal class Secret : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/secret");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""", contracts);

		Diagnostic warning = result.Driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI015");
		warning.Severity.ShouldBe(DiagnosticSeverity.Warning);
		warning.GetMessage().ShouldContain("Bookings.Secret");
		return Verify(result.Driver);
	}

	[Fact]
	public Task InaccessibleFeatureGroupCannotBindToSameNamedHostGroup()
	{
		MetadataReference library = CompileLibrary("Feature", """
			namespace Contracts;
			internal class BookingGroup : IEndpointGroup
			{
				public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/private").RequireAuthorization();
			}
			public class Create : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Group<BookingGroup>().Post("/create");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""");
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			[assembly: IncludeEndpointsFrom<Contracts.Create>]
			namespace Contracts;
			public class BookingGroup : IEndpointGroup
			{
				public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/public");
			}
			internal class ListBookings : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Group<BookingGroup>().Get("/list");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""", library);

		host.Driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI011").Severity.ShouldBe(DiagnosticSeverity.Error);
		string extensions = host.Extensions.ShouldNotBeNull();
		extensions.ShouldNotContain("Contracts.Create");
		extensions.ShouldContain("/public/list");
		return Verify(host.Driver);
	}

	[Fact]
	public Task MissingGroupManifestReportsErrorInsteadOfMappingAnUngroupedRoute()
	{
		CSharpCompilation library = CSharpCompilation.Create("Contracts",
			[CSharpSyntaxTree.ParseText(imports + shared, cancellationToken: TestContext.Current.CancellationToken)],
			platformReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		(Compilation Output, GeneratorDriver Driver, string? Extensions) result = Generate("Host", feature, EmitReference(library));
		return Verify(result.Driver);
	}

	[Theory]
	[InlineData("Create")]
	[InlineData("BookingGroup")]
	[InlineData("Request")]
	[InlineData("RequestValidator")]
	public Task HostShadowingFeatureTypeReportsCollision(string typeName)
	{
		MetadataReference featureAssembly = CompileLibrary("Feature", FeatureWithValidator("public"));
		GeneratorDriver driver = Generate("Host", includeFeature + $"namespace Contracts; public class {typeName} {{ }}", featureAssembly).Driver;
		Diagnostic error = driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI014");
		error.Severity.ShouldBe(DiagnosticSeverity.Error);
		error.GetMessage().ShouldContain($"Contracts.{typeName}");
		error.GetMessage().ShouldContain("Feature, Host");
		return Verify(driver).UseParameters(typeName);
	}

	[Fact]
	public Task HostShadowingNestedValidatorModelReportsCollision()
	{
		MetadataReference validators = CompileLibrary("Validators", """
			namespace Models;
			public class Container { public record Item(string Name); }
			public class ItemsValidator : Validator<System.Collections.Generic.List<Container.Item[]>> { }
			""");
		GeneratorDriver driver = Generate("Host", "namespace Models; public class Container { public class Item { } }", validators).Driver;
		driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI014").GetMessage().ShouldContain("Models.Container");
		return Verify(driver);
	}

	[Fact]
	public Task PrimitiveRequestsAndValidatorsCompileAcrossAssemblies()
	{
		MetadataReference featureLibrary = CompileLibrary("Feature", """
			namespace Feature;
			public class Save : IEndpointWithoutResponse<string>
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Post("/save").RequestFromBody();
				public Task Handle(string request, CancellationToken ct) => Task.CompletedTask;
			}
			public class BytesValidator : Validator<byte[]> { }
			public class NumberValidator : Validator<int> { }
			""");

		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			[assembly: IncludeEndpointsFrom(typeof(Feature.Save))]
			internal class TextValidator : Validator<string> { }
			internal class Upload : IEndpointWithoutResponse<byte[]>
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Post("/upload").RequestFromBody();
				public Task Handle(byte[] request, CancellationToken ct) => Task.CompletedTask;
			}
			""", featureLibrary);

		return Verify(host.Driver);
	}

	[Fact]
	public Task ReferencedEndpointsWithIdenticallyNamedResponseTypesBothMap()
	{
		static MetadataReference Feature(string name) => CompileLibrary(name, $$"""
			namespace Common;
			public record Response(string Value);
			public class {{name}}Endpoint : IEndpointWithoutRequest<Response>
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/{{name}}");
				public Task<Response> Handle(CancellationToken ct) => Task.FromResult(new Response("{{name}}"));
			}
			""");

		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			[assembly: IncludeEndpointsFrom<Common.FirstEndpoint>]
			[assembly: IncludeEndpointsFrom<Common.SecondEndpoint>]
			""", Feature("First"), Feature("Second"));
		host.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI014");
		string extensions = host.Extensions.ShouldNotBeNull();
		extensions.ShouldContain(".MapGet(\"/First\"");
		extensions.ShouldContain(".MapGet(\"/Second\"");
		return Verify(host.Driver);
	}

	[Fact]
	public Task ReferencedAssembliesWithIdenticalEndpointNamesReportOneCollision()
	{
		const string source = """
			namespace Common;
			public class Ping : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/ping");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""";
		MetadataReference first = CompileLibrary("First", source + " public class FirstMarker { }");
		MetadataReference second = CompileLibrary("Second", source + " public class SecondMarker { }");
		GeneratorDriver driver = Generate("Host", """
			[assembly: IncludeEndpointsFrom<Common.FirstMarker>]
			[assembly: IncludeEndpointsFrom<Common.SecondMarker>]
			""", second, first).Driver;
		driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI014").GetMessage().ShouldContain("First, Second");
		return Verify(driver);
	}

	[Fact]
	public Task DuplicateReferencedValidatorsIdentifyBothAssemblies()
	{
		MetadataReference contracts = CompileLibrary("Contracts", "namespace Models; public record Request(string Name);");
		MetadataReference first = CompileLibrary("FeatureA", "namespace Orders; public class RequestValidator : Validator<Models.Request> { }", contracts);
		MetadataReference second = CompileLibrary("FeatureB", "namespace Billing; public class RequestValidator : Validator<Models.Request> { }", contracts);

		GeneratorDriver driver = Generate("Host", "", contracts, second, first).Driver;
		Diagnostic error = driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI007");
		error.Location.ShouldBe(Location.None);
		return Verify(driver);
	}

	[Fact]
	public Task DuplicateLocalAndExternalValidatorsReportErrors()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) result = Generate("Host", """
			namespace Local;
			public class OtherValidator : Validator<Contracts.Request> { }
			""", contracts);

		return Verify(result.Driver);
	}

	[Fact]
	public Task ExternalEndpointHonoursDisableValidationAndReportsValidatorWarnings()
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared);
		MetadataReference bookings = CompileLibrary("Bookings", feature.Replace(".RequestFromBody()", ".DisableValidation()", StringComparison.Ordinal), contracts);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) result = Generate("Host", includeBookings + """
			namespace Local;
			public class Unregistered : FluentValidation.AbstractValidator<Contracts.Request> { }
			""", contracts, bookings);

		return Verify(result.Driver);
	}

	[Fact]
	public Task ReferencedGroupsDoNotProduceUnusedGroupWarnings()
	{
		(Compilation Output, GeneratorDriver Driver, string? Extensions) library = Generate("Contracts", shared);
		library.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI006");
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", "", EmitReference(library.Output));
		host.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI006");
		return Verify(host.Driver);
	}

	[Fact]
	public void TestHostReferencingApiWithoutOptInDoesNotWarnAboutApiGroups()
	{
		MetadataReference api = CompileLibrary("Api", FeatureWithValidator("public"));
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", "", api);

		host.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI006");
		host.Extensions!.ShouldNotContain("Contracts.Create");
	}

	[Fact]
	public void HostWithOnlyLocalGroupWarnsForUnusedLocalAndSharedGroups()
	{
		MetadataReference api = CompileLibrary("Api", FeatureWithValidator("public"));
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			namespace Tests;
			public class LocalGroup : IEndpointGroup
			{
				public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/local");
			}
			""", api);

		string[] warnings = [.. host.Driver.GetRunResult().Diagnostics.Where(d => d.Id == "MINAPI006").Select(d => d.GetMessage())];
		warnings.Length.ShouldBe(2);
		warnings.ShouldContain(message => message.Contains("Tests.LocalGroup"));
		warnings.ShouldContain(message => message.Contains("Contracts.BookingGroup"));
		host.Extensions!.ShouldNotContain("Contracts.Create");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void LocalOrIncludedEndpointWarnsOnlyForUnusedSharedGroup(bool includeFeature)
	{
		MetadataReference contracts = CompileLibrary("Contracts", shared + """

			public class UnusedGroup : IEndpointGroup
			{
				public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/unused");
			}
			""");
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = includeFeature
			? Generate("Host", includeBookings, contracts, CompileLibrary("Bookings", feature, contracts))
			: Generate("Host", feature, contracts);

		Diagnostic warning = host.Driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI006");
		warning.GetMessage().ShouldContain("Contracts.UnusedGroup");
		host.Extensions!.ShouldContain("Contracts.BookingGroup");
	}

	[Fact]
	public Task UnsupportedManifestVersionReportsOneErrorForTheAssembly()
	{
		MetadataReference incompatible = CompileLibrary("Future", """
			[assembly: EndpointManifest(99, typeof(Future.First))]
			[assembly: EndpointManifest(99, typeof(Future.Second))]
			namespace Future;
			public class First { }
			public class Second { }
			""");
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", "[assembly: IncludeEndpointsFrom<Future.First>]", incompatible);
		return Verify(host.Driver);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ConstantConfigurationKeepsAuthorizationGroupAndEscapesLiterals(bool imported)
	{
		const string source = """
			using Builder = Microsoft.AspNetCore.Builder.RouteHandlerBuilder;
			namespace Bookings;
			public class SecureGroup : IEndpointGroup
			{
				const string Prefix = "/api/" + nameof(Bookings);
				public static RouteGroupBuilder Configure(WebApplication app) =>
					app.MapGroup(Prefix).RequireAuthorization();
			}
			public class Read : IEndpointWithoutResponse<string>
			{
				const string Pattern = @"/{id:regex(^\d+$)}";
				const string Header = "X-\"Client\"";
				public static void Configure(Builder builder) =>
					builder.Group<SecureGroup>().Get(Pattern).RequestFromHeader(Header)
						.WithName(nameof(Read)).WithTags(nameof(Bookings));
				public Task Handle(string request, CancellationToken ct) => Task.CompletedTask;
			}
			""";
		(Compilation _, GeneratorDriver Driver, string? Extensions) result = imported
			? Generate("Host", "[assembly: IncludeEndpointsFrom<Bookings.Read>]", CompileLibrary("Bookings", source))
			: Generate("Host", source);

		result.Driver.GetRunResult().Diagnostics.ShouldBeEmpty();
		string extensions = result.Extensions!;
		extensions.ShouldContain("global::Bookings.SecureGroup.Configure(app)");
		extensions.ShouldContain("// GET: /api/Bookings/{id:regex(");
		extensions.ShouldContain(".MapGet(\"/{id:regex(^\\\\d+$)}\"");
		extensions.ShouldContain("[FromHeader(Name = \"X-\\\"Client\\\"\")]");
		extensions.ShouldNotContain(".WithName(");
		extensions.ShouldNotContain(".WithTags(");
	}

	[Theory]
	[InlineData("Path", "\"/read\"", "\"X-Client\"")]
	[InlineData("\"/api\"", "Path", "\"X-Client\"")]
	[InlineData("\"/api\"", "\"/read\"", "Path")]
	public void DynamicConfigurationReportsErrorAndNeverMapsAnUngroupedRoute(string prefix, string route, string header)
	{
		(Compilation _, GeneratorDriver Driver, string? Extensions) result = Generate("Host", $$"""
			namespace Bookings;
			public class SecureGroup : IEndpointGroup
			{
				static string Path => "/api";
				public static RouteGroupBuilder Configure(WebApplication app) =>
					app.MapGroup({{prefix}}).RequireAuthorization();
			}
			public class Read : IEndpointWithoutResponse<string>
			{
				static string Path => "/read";
				public static void Configure(RouteHandlerBuilder builder) =>
					builder.Group<SecureGroup>().Get({{route}}).RequestFromHeader({{header}});
				public Task Handle(string request, CancellationToken ct) => Task.CompletedTask;
			}
			""");

		Diagnostic diagnostic = result.Driver.GetRunResult().Diagnostics.Single(d => d.Id == "MINAPI017");
		diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
		diagnostic.Location.SourceSpan.Length.ShouldBe("Path".Length);
		result.Extensions!.ShouldNotContain(".MapGet(");
	}

	[Fact]
	public void ResolvesGroupConstantsInAnotherPartialFile()
	{
		SyntaxTree endpoints = CSharpSyntaxTree.ParseText(imports + """
			public partial class SecureGroup : IEndpointGroup { }
			public class Read : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/read").Group<SecureGroup>();
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			""", cancellationToken: TestContext.Current.CancellationToken);
		SyntaxTree configuration = CSharpSyntaxTree.ParseText(imports + """
			public partial class SecureGroup
			{
				const string Prefix = "/private";
				public static RouteGroupBuilder Configure(WebApplication app) =>
					app.MapGroup(Prefix).RequireAuthorization();
			}
			""", cancellationToken: TestContext.Current.CancellationToken);

		string extensions = TestHelper.GenerateExtensions(endpoints, configuration);
		extensions.ShouldContain("global::SecureGroup.Configure(app)");
		extensions.ShouldContain("// GET: /private/read");
	}

	[Fact]
	public void IgnoresUnrelatedMethodsWithMarkerNames()
	{
		(Compilation _, GeneratorDriver Driver, string? Extensions) result = Generate("Host", """
			namespace Bookings;
			public static class Other
			{
				public static void Get(string key) { }
				public static void DisableValidation() { }
			}
			public class RequestValidator : Validator<string> { }
			public class Read : IEndpointWithoutResponse<string>
			{
				public static void Configure(RouteHandlerBuilder builder)
				{
					Other.Get("config");
					Other.DisableValidation();
					builder.Post("/read").RequestFromBody();
				}
				public Task Handle(string request, CancellationToken ct) => Task.CompletedTask;
			}
			""");
		result.Driver.GetRunResult().Diagnostics.ShouldBeEmpty();
		result.Extensions!.ShouldContain(".MapPost(\"/read\"");
		result.Extensions!.ShouldContain("FluentValidationFilter<global::System.String>");
	}

	[Theory]
	[InlineData("", "", "")]
	[InlineData("(Service a, Service b)", "", "dependency0, dependency1")]
	[InlineData("", "public Example(Service service) { }", "dependency0")]
	[InlineData("([Microsoft.Extensions.DependencyInjection.FromKeyedServices(\"blue\")] Service service)", "", "dependency0")]
	public void DirectActivationWorksInHostAndReferencedLibrary(string parameters, string members, string arguments)
	{
		string source = ActivationSource(parameters, members);
		foreach (string? mapping in new[] { Generate("Host", source).Extensions,
			Generate("Host", includeBookings, CompileLibrary("Feature", source)).Extensions })
		{
			mapping!.ShouldContain($"new global::Bookings.Example({arguments}).Handle(ct)");
			mapping!.ShouldNotContain("AddScoped<global::Bookings.Example>");
			if (parameters.Contains("FromKeyedServices", StringComparison.Ordinal))
			{
				mapping!.ShouldContain("FromKeyedServices(\"blue\")] global::Bookings.Service dependency0");
			}
			else if (arguments.Length > 0)
			{
				mapping!.ShouldContain("[FromServices] global::Bookings.Service dependency0");
			}
		}
	}

	[Theory]
	[InlineData("", "public Example() {} public Example(Service s) {}", "MINAPI018")]
	[InlineData("", "private Example() {}", "MINAPI019")]
	[InlineData("(ref int x, int y = 0)", "", "MINAPI020")]
	[InlineData("(ref int x)", "", "MINAPI020")]
	[InlineData("", "public required Service Value { get; init; }", "MINAPI020")]
	public void InvalidActivationReportsDiagnostic(string parameters, string members, string id)
	{
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", ActivationSource(parameters, members));
		host.Driver.GetRunResult().Diagnostics.ShouldContain(d => d.Id == id && d.Severity == DiagnosticSeverity.Error);
		host.Extensions!.ShouldNotContain("new global::Bookings.Example(");
	}

	[Fact]
	public void HostRejectsShadowedDependency()
	{
		PortableExecutableReference library = CompileLibrary("Feature", ActivationSource("(Service s)", ""));
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", includeBookings + "namespace Bookings { public class Service {} }", library);
		host.Driver.GetRunResult().Diagnostics.ShouldContain(d => d.Id == "MINAPI014");
	}

	[Theory]
	[InlineData(", System.IDisposable", "public void Dispose() {}", "")]
	[InlineData(", System.IAsyncDisposable", "public ValueTask DisposeAsync() => default;", "")]
	[InlineData("", "", "(Service? service = null)")]
	[InlineData("", "", "([Microsoft.Extensions.DependencyInjection.FromKeyedServices(typeof(Service))] Service service)")]
	public void ContainerOwnsLifetimeOrOptionalDefaults(string extra, string members, string parameters)
	{
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", ActivationSource(parameters, members, extra));
		host.Extensions!.ShouldContain("AddScoped<global::Bookings.Example>()");
		host.Extensions!.ShouldContain("[FromServices] global::Bookings.Example endpoint");
	}

	static string ActivationSource(string parameters, string members, string extra = "") => $$"""
		namespace Bookings;
		public class Marker {}
		public class Service {}
		public class Example{{parameters}} : IEndpoint{{extra}}
		{
			{{members}}
			public static void Configure(RouteHandlerBuilder builder) => builder.Get("/activation");
			public Task Handle(CancellationToken ct) => Task.CompletedTask;
		}
		""";

	[Theory]
	[InlineData("int? count")]
	[InlineData("[System.Runtime.InteropServices.DefaultParameterValue(7)] int count")]
	[InlineData("[Blue] Service service")]
	[InlineData("[Microsoft.Extensions.DependencyInjection.FromKeyedServices(typeof(Service))] Service service", "public required Service Value { get; init; }")]
	public void ScopedActivationSurvivesManifestImport(string parameter, string members = "")
	{
		string source = ActivationSource($"({parameter})", members) + "\npublic class BlueAttribute() : Microsoft.Extensions.DependencyInjection.FromKeyedServicesAttribute(\"blue\") {}";
		Generate("Host", source).Extensions!.ShouldContain("AddScoped<global::Bookings.Example>()");
		Generate("Host", includeBookings, CompileLibrary("Feature", source)).Extensions!.ShouldContain("AddScoped<global::Bookings.Example>()");
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ScopedKeyDoesNotRequireDirectReferences(bool keyFirst)
	{
		const string key = "[Microsoft.Extensions.DependencyInjection.FromKeyedServices(typeof(Service))] Service keyed";
		string parameters = keyFirst ? $"({key}, Other.Service other)" : $"(Other.Service other, {key})";
		PortableExecutableReference dependency = CompileLibrary("Dependency", "namespace Other; public class Service {}");
		PortableExecutableReference library = CompileLibrary("Feature", ActivationSource(parameters, ""), dependency);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", includeBookings, library);
		host.Driver.GetRunResult().Diagnostics.ShouldNotContain(d => d.Id == "MINAPI021");
		host.Extensions!.ShouldContain("AddScoped<global::Bookings.Example>()");
	}

	[Theory]
	[InlineData("external::Other.Service")]
	[InlineData("System.Collections.Generic.List<external::Other.Service[]>")]
	public void AliasOnlyDependenciesUseScopedActivation(string service)
	{
		PortableExecutableReference reference = CompileLibrary("Dependency", "namespace Other; public class Service {}").WithAliases(["external"]);
		string source = ActivationSource($"({service} value)", "").Replace("namespace Bookings;", "namespace Bookings; extern alias external;", StringComparison.Ordinal);
		Generate("Host", source, reference).Extensions!.ShouldContain("AddScoped<global::Bookings.Example>()");
		PortableExecutableReference other = CompileLibrary("Other", "namespace Other; public class Service {}");
		Generate("Host", source, reference, other).Extensions!.ShouldContain("AddScoped<global::Bookings.Example>()");
	}

	[Fact]
	public async Task MissingRequiredServiceFailsBeforeHandlerRuns()
	{
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			using Microsoft.Extensions.DependencyInjection;
			namespace Host;
			public class Missing {}
			public class Example(Missing dependency) : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/test");
				public Task Handle(CancellationToken ct) => Task.CompletedTask;
			}
			public static class Probe
			{
				public static async Task Run()
				{
					WebApplicationBuilder builder = WebApplication.CreateBuilder();
					builder.AddEndpoints();
					await using WebApplication app = builder.Build();
					app.MapEndpoints();
					DefaultHttpContext context = new() { RequestServices = app.Services };
					foreach (EndpointDataSource source in ((IEndpointRouteBuilder)app).DataSources)
					{
						foreach (Microsoft.AspNetCore.Http.Endpoint route in source.Endpoints)
						{
							await route.RequestDelegate!(context);
						}
					}
				}
			}
			""");
		using MemoryStream stream = new();
		host.Output.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success.ShouldBeTrue();
		Type probe = System.Reflection.Assembly.Load(stream.ToArray()).GetType("Host.Probe")!;
		InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>((Task)probe.GetMethod("Run")!.Invoke(null, null)!);
		error.Message.ShouldContain("Host.Missing");
	}

	[Fact]
	public async Task ConstructorEditInvalidatesImportedRegistration()
	{
		using AdhocWorkspace workspace = new();
		Solution solution = CreateSolution(workspace);
		(await GetHostExtensions(solution)).ShouldContain("new global::Bookings.Create()");
		string changed = feature.Replace("class Create :", "class Create(Marker value) :", StringComparison.Ordinal);
		(await GetHostExtensions(EditProject(solution, "Bookings", changed))).ShouldContain("new global::Bookings.Create(dependency0)");
	}

	[Fact]
	public void MissingTransitiveDependencyReportsAnError()
	{
		PortableExecutableReference dependency = CompileLibrary("Dependency", "namespace Other; public class Service {}");
		PortableExecutableReference library = CompileLibrary("Feature", ActivationSource("(Other.Service service)", ""), dependency);
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", includeBookings, library);
		host.Driver.GetRunResult().Diagnostics.ShouldContain(d => d.Id == "MINAPI021");
	}

	[Fact]
	public async Task MappedHandlerUsesRequestScopeKeyAndContainerDisposal()
	{
		(Compilation Output, GeneratorDriver Driver, string? Extensions) host = Generate("Host", """
			using Microsoft.Extensions.DependencyInjection;
			namespace Host;
			public class Service : System.IDisposable
			{
				public bool Disposed;
				public void Dispose() => Disposed = true;
			}
			public class Example(Service scoped, [FromKeyedServices("blue")] Service keyed,
				Transient first, Transient second, Singleton single) : IEndpoint
			{
				public static void Configure(RouteHandlerBuilder builder) => builder.Get("/test");
				public Task Handle(CancellationToken ct)
				{
					if (scoped != Probe.Expected || keyed != Probe.Blue || single != Probe.Shared || first == second)
					{
						throw new System.Exception("Wrong dependency lifetime or key");
					}
					Probe.Called = true;
					return Task.CompletedTask;
				}
			}
			public class Transient {}
			public class Singleton {}
			public static class Probe
			{
				public static Service? Expected;
				public static readonly Service Blue = new();
				public static readonly Singleton Shared = new();
				public static bool Called;
				public static async Task Run()
				{
					WebApplicationBuilder builder = WebApplication.CreateBuilder();
					builder.Services.AddScoped<Service>().AddKeyedSingleton<Service>("blue", Blue)
						.AddTransient<Transient>().AddSingleton(Shared);
					builder.AddEndpoints();
					await using WebApplication app = builder.Build();
					app.MapEndpoints();
					await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
					{
						Expected = scope.ServiceProvider.GetRequiredService<Service>();
						if (scope.ServiceProvider.GetService<Example>() != null)
						{
							throw new System.Exception("Registered endpoint");
						}
						DefaultHttpContext context = new() { RequestServices = scope.ServiceProvider };
						foreach (EndpointDataSource source in ((IEndpointRouteBuilder)app).DataSources)
						{
							foreach (Microsoft.AspNetCore.Http.Endpoint route in source.Endpoints)
							{
								await route.RequestDelegate!(context);
							}
						}
						if (!Called || Expected.Disposed)
						{
							throw new System.Exception("Incorrect activation");
						}
					}
					if (!Expected.Disposed)
					{
						throw new System.Exception("Scope was not disposed");
					}
				}
			}
			""");
		using MemoryStream stream = new();
		host.Output.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success.ShouldBeTrue();
		Type probe = System.Reflection.Assembly.Load(stream.ToArray()).GetType("Host.Probe")!;
		await (Task)probe.GetMethod("Run")!.Invoke(null, null)!;
	}

	// Emit real metadata so the host has no syntax trees for the referenced declarations.
	static PortableExecutableReference CompileLibrary(string name, string source, params MetadataReference[] references)
	{
		(Compilation Output, GeneratorDriver Driver, string? Extensions) result = Generate(name, source, references);
		result.Driver.GetRunResult().Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
		return EmitReference(result.Output);
	}

	static PortableExecutableReference EmitReference(Compilation compilation)
	{
		using MemoryStream stream = new();
		EmitResult emitted = compilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
		emitted.Success.ShouldBeTrue(string.Join(Environment.NewLine, emitted.Diagnostics));
		return MetadataReference.CreateFromImage(stream.ToArray());
	}

	static (Compilation Output, GeneratorDriver Driver, string? Extensions) Generate(string name, string source, params MetadataReference[] references)
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		SyntaxTree tree = CSharpSyntaxTree.ParseText(imports + source, cancellationToken: ct);
		CSharpCompilation compilation = CSharpCompilation.Create(name,
			[tree],
			[.. platformReferences, .. references],
			new CSharpCompilationOptions(name == "Host" ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
				nullableContextOptions: NullableContextOptions.Enable));
		if (name == "Host" && !tree.GetCompilationUnitRoot(ct).Members.Any(m => m.IsKind(SyntaxKind.GlobalStatement)))
		{
			compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
				"internal static class Program { public static void Main() { } }", cancellationToken: ct));
		}

		GeneratorDriver driver = CSharpGeneratorDriver.Create(new EndpointGenerator());
		driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _, ct);
		GeneratorDriverRunResult run = driver.GetRunResult();
		run.Results.ShouldAllBe(result => result.Exception == null);
		output.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
		string? extensions = run.GeneratedTrees.SingleOrDefault(tree => tree.FilePath.EndsWith("EndpointExtensions.g.cs", StringComparison.Ordinal))?.ToString();
		if (name == "Host")
		{
			extensions.ShouldNotBeNull();
			extensions.ShouldNotContain("EndpointsFrom");
		}
		else
		{
			extensions.ShouldBeNull();
		}
		return (output, driver, extensions);
	}

	// A test runner's trusted platform list need not include assemblies loaded by the test project.
	static readonly MetadataReference[] platformReferences = GetReferences();

	static MetadataReference[] GetReferences()
	{
		string aspNetPath = Path.GetDirectoryName(typeof(Microsoft.AspNetCore.Builder.WebApplication).Assembly.Location)!;
		string[] platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
		return platform.Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal)
				|| Path.GetFileName(path).StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
				|| Path.GetFileName(path) is "netstandard.dll" or "mscorlib.dll")
			.Concat(Directory.EnumerateFiles(aspNetPath, "Microsoft.*.dll"))
			.Append(typeof(IEndpointBase).Assembly.Location)
			.Append(typeof(FluentValidation.AbstractValidator<>).Assembly.Location)
			.DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
			.Select(path => MetadataReference.CreateFromFile(path))
			.ToArray();
	}
}
