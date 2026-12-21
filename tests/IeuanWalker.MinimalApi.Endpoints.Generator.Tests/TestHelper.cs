using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IeuanWalker.MinimalApi.Endpoints.Generator.Tests;

public static class TestHelper
{
	static readonly MetadataReference core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);

	internal static EndpointConfigurationParser ParseConfiguration(string source)
	{
		SyntaxTree tree = CSharpSyntaxTree.ParseText("using System;\n" + source);
		CSharpCompilation compilation = CSharpCompilation.Create("Test", [tree], [core]);
		TypeDeclarationSyntax declaration = tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().First();
		return new EndpointConfigurationParser(declaration, compilation.GetSemanticModel(tree));
	}

	public static Task Verify(string source, [CallerFilePath] string sourceFile = "")
	{
		GeneratorDriver driver = RunGenerator(CSharpSyntaxTree.ParseText(source));
		return Verifier.Verify(driver, sourceFile: sourceFile);
	}

	internal static string GenerateExtensions(params SyntaxTree[] syntaxTrees) => RunGenerator(syntaxTrees)
		.GetRunResult().Results.Single().GeneratedSources
		.Single(source => source.HintName == "EndpointExtensions.g.cs").SourceText.ToString();

	static GeneratorDriver RunGenerator(params SyntaxTree[] syntaxTrees)
	{
		// Create references for all the assemblies we need
		IEnumerable<PortableExecutableReference> references = GetReferences();

		// Create a compilation with the source code
		CSharpCompilation compilation = CSharpCompilation.Create(
			assemblyName: "TestAssembly",
			syntaxTrees: syntaxTrees,
			references: references,
			options: new CSharpCompilationOptions(OutputKind.ConsoleApplication));

		GeneratorDriver driver = CSharpGeneratorDriver.Create(new EndpointGenerator());

		return driver.RunGenerators(compilation);
	}

	static List<PortableExecutableReference> GetReferences()
	{
		// Get references to core .NET assemblies
		List<PortableExecutableReference> references = [];

		// Add core .NET references
		references.Add(MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
		references.Add(MetadataReference.CreateFromFile(typeof(Console).Assembly.Location));
		references.Add(MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location));
		references.Add(MetadataReference.CreateFromFile(typeof(ImmutableArray).Assembly.Location));

		// Add System references
		string[] systemAssemblies = [
			"System.Runtime",
			"System.Collections",
			"System.Threading.Tasks",
			"System.ComponentModel.Annotations",
			"netstandard"
		];

		foreach (string assemblyName in systemAssemblies)
		{
			references.Add(MetadataReference.CreateFromFile(Assembly.Load(assemblyName).Location));
		}

		// Add ASP.NET Core references
		string[] aspNetAssemblies = [
			"Microsoft.AspNetCore.Http",
			"Microsoft.AspNetCore.Http.Abstractions",
			"Microsoft.AspNetCore.Routing",
			"Microsoft.AspNetCore.Http.Results",
			"Microsoft.AspNetCore.Authorization",
			"Microsoft.Extensions.DependencyInjection.Abstractions"
		];

		foreach (string assemblyName in aspNetAssemblies)
		{
			references.Add(MetadataReference.CreateFromFile(Assembly.Load(assemblyName).Location));
		}

		// Add reference to the library project containing the interfaces
		try
		{
			Assembly endpointsAssembly = Assembly.Load("IeuanWalker.MinimalApi.Endpoints");
			references.Add(MetadataReference.CreateFromFile(endpointsAssembly.Location));
		}
#pragma warning disable CA1031 // Do not catch general exception types
		catch
		{
			// Try alternative loading method via file system
			string? assemblyPath = Assembly.GetExecutingAssembly().Location;
			if (!string.IsNullOrEmpty(assemblyPath))
			{
				string? directory = Path.GetDirectoryName(assemblyPath);
				if (!string.IsNullOrEmpty(directory))
				{
					string endpointsPath = Path.Combine(directory, "IeuanWalker.MinimalApi.Endpoints.dll");
					if (File.Exists(endpointsPath))
					{
						references.Add(MetadataReference.CreateFromFile(endpointsPath));
					}
				}
			}
		}
#pragma warning restore CA1031 // Do not catch general exception types

		// Add FluentValidation reference
		Assembly fluentValidationAssembly = Assembly.Load("FluentValidation");
		references.Add(MetadataReference.CreateFromFile(fluentValidationAssembly.Location));

		return references;
	}
}
