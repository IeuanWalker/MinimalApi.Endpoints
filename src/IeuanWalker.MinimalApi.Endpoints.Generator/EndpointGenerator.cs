using System.Collections.Immutable;
using System.Text;
using IeuanWalker.MinimalApi.Endpoints.Generator.Extensions;
using IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace IeuanWalker.MinimalApi.Endpoints.Generator;

[Generator]
public partial class EndpointGenerator : IIncrementalGenerator
{
	static readonly DiagnosticDescriptor duplicateValidatorsDescriptor = new(
		id: "MINAPI007",
		title: "Duplicate Validator",
		messageFormat: "Multiple validators found for the model type '{0}'. Only one validator per model type is allowed. Remove this validator or the other conflicting validators for the same model type.",
		category: "Validation",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor unusedGroupDescriptor = new(
		id: "MINAPI006",
		title: "Unused Endpoint Group",
		messageFormat: "The endpoint group '{0}' is defined but not used by any endpoints. Remove this group or assign it to an endpoint.",
		category: "Map group",
		defaultSeverity: DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor hasValidatorButEndpointDisablesValidation = new(
		id: "MINAPI008",
		title: "Validator on DisableValidation Endpoint",
		messageFormat: "The endpoint '{0}' is calling 'DisableValidation', but a validator for its request type '{1}' exists. Either remove the validator or remove `DisableValidation` from the endpoint.",
		category: "Validation",
		defaultSeverity: DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor usingAbstractValidatorOnRequestType = new(
		id: "MINAPI009",
		title: "Using FluentValidation abstract validator on request type",
		messageFormat: "The abstract validator {0}, is used for the request model {1}. This validator isn't automatically registered and validation will not be applied to the endpoint. Please inherit from Validator and not AbstractValidator.",
		category: "Validation",
		defaultSeverity: DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	const string fullValidator = "IeuanWalker.MinimalApi.Endpoints.Validator`1";
	const string fullIEndpointGroup = "IeuanWalker.MinimalApi.Endpoints.IEndpointGroup";
	const string fullIEndpointBase = "IeuanWalker.MinimalApi.Endpoints.IEndpointBase";
	const string fullIEndpointWithRequestAndResponse = "IeuanWalker.MinimalApi.Endpoints.IEndpoint`2";
	const string fullIEndpointWithoutRequest = "IeuanWalker.MinimalApi.Endpoints.IEndpointWithoutRequest`1";
	const string fullIEndpointWithoutResponse = "IeuanWalker.MinimalApi.Endpoints.IEndpointWithoutResponse`1";
	const string fullAbstractValidator = "FluentValidation.AbstractValidator`1";

	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<(TypeInfo? Info, bool Export)> local = context.SyntaxProvider
			.CreateSyntaxProvider(
				predicate: static (s, _) => s is TypeDeclarationSyntax { BaseList: not null },
				transform: static (ctx, ct) =>
				{
					TypeInfo? info = ExtractTypeInfo(ctx, ct, out bool export);
					return (Info: info, Export: export);
				})
			.Where(static item => item.Info is not null);

		// Both outputs use local declarations directly, so neither callback has to run first.
		// Internal types can participate in local registration but stay out of the public manifest.
		IncrementalValueProvider<ImmutableArray<TypeInfo>> exports = local.Where(static item => item.Export)
			.Select(static (item, _) => item.Info!).Collect();
		// Record the affected request models without exposing internal validator types.
		var internalValidatorModels = local.Where(static item => !item.Export && item.Info is ValidatorInfo)
			.Select(static (item, _) => ((ValidatorInfo)item.Info!).ValidatedTypeName).Collect();
		context.RegisterSourceOutput(exports.Combine(internalValidatorModels),
			static (spc, input) => WriteManifest(spc, input.Left, input.Right));

		IncrementalValueProvider<ImmutableArray<TypeInfo?>> types = local.Select(static (item, _) => item.Info).Collect();
		// A referenced project can change without any local syntax changing. Read its manifest
		// from the assembly symbols Roslyn supplies with each compilation snapshot.
		IncrementalValueProvider<ImmutableArray<TypeInfo?>> references = context.CompilationProvider.Select(static (c, ct) => ReadManifests(c, ct));
		IncrementalValueProvider<(string Name, bool IsLibrary)> target = context.CompilationProvider.Select(static (c, _) =>
			(Name: c.Assembly.Name.Trim(), IsLibrary: c.Options.OutputKind == OutputKind.DynamicallyLinkedLibrary));

		// Types - current assembly, References - manifests from referenced assemblies, Target - current assembly name and library flag
		context.RegisterSourceOutput(types.Combine(references).Combine(target), static (spc, input) =>
		{
			((ImmutableArray<TypeInfo?> localTypes, ImmutableArray<TypeInfo?> imported), (string? assemblyName, bool isLibrary)) = input;
			// Resolve groups and validators after merging, since each may live in a different project.
			Execute(localTypes.AddRange(imported), assemblyName, spc, isLibrary);
		});
	}

	static TypeInfo? ExtractTypeInfo(GeneratorSyntaxContext context, CancellationToken cancellationToken, out bool export)
	{
		export = false;
		if (context.Node is not TypeDeclarationSyntax typeDeclaration)
		{
			return null;
		}

		SemanticModel semanticModel = context.SemanticModel;
		INamedTypeSymbol? typeSymbol = semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken);

		if (typeSymbol is null || typeSymbol.IsAbstract || typeSymbol.IsGenericType)
		{
			return null;
		}

		export = IsPublic(typeSymbol);
		Compilation compilation = semanticModel.Compilation;

		List<DiagnosticInfo> diagnostics = [];
		CachableLocation location = CachableLocation.FromLocation(typeDeclaration.GetLocation());
		string typeName = typeSymbol.ToDisplayString();

		TypeInfo? validator = GetValidator(compilation, typeSymbol, location);
		if (validator is not null)
		{
			return validator;
		}

		// Check if this is an endpoint group
		INamedTypeSymbol endpointGroupSymbol = compilation.GetTypeByMetadataName(fullIEndpointGroup)!;
		bool isEndpointGroup = typeSymbol.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, endpointGroupSymbol));
		if (isEndpointGroup)
		{
			string? pattern = semanticModel.GetDeclaredSymbol(typeDeclaration)?.GetPatternFromEndpointGroup(diagnostics);

			if (pattern is null)
			{
				return null;
			}

			return new EndpointGroupInfo(typeName, pattern, typeDeclaration.GetWithName(), typeDeclaration.GetTags(), location, [.. diagnostics]);
		}

		// Check if this is an endpoint
		INamedTypeSymbol endpointBaseSymbol = compilation.GetTypeByMetadataName(fullIEndpointBase)!;
		bool isEndpoint = typeSymbol.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, endpointBaseSymbol));

		if (!isEndpoint)
		{
			return null;
		}

		(HttpVerb verb, string pattern)? verbAndPattern = typeDeclaration.GetVerbAndPattern(typeSymbol.Name, diagnostics);

		if (verbAndPattern is null)
		{
			if (diagnostics.Any())
			{
				return new TypeInfo(typeName, location, diagnostics);
			}

			return null;
		}

		(string? requestTypeName, string? responseTypeName, bool responseIsNullable) = GetSignature(compilation, typeSymbol);

		return new EndpointInfo(
			typeName,
			verbAndPattern.Value.verb,
			verbAndPattern.Value.pattern,
			typeDeclaration.GetWithName(),
			typeDeclaration.GetTags(),
			typeDeclaration.GetGroup(endpointGroupSymbol, semanticModel, diagnostics),
			requestTypeName,
			typeDeclaration.GetRequestTypeAndName(diagnostics),
			typeDeclaration.DontValidate(),
			responseTypeName,
			location,
			diagnostics,
			responseIsNullable);
	}

	static (string? Request, string? Response, bool Nullable) GetSignature(Compilation compilation, INamedTypeSymbol typeSymbol)
	{
		INamedTypeSymbol endpointWithRequestAndResponseSymbol = compilation.GetTypeByMetadataName(fullIEndpointWithRequestAndResponse)!;
		INamedTypeSymbol endpointWithoutRequestSymbol = compilation.GetTypeByMetadataName(fullIEndpointWithoutRequest)!;
		INamedTypeSymbol endpointWithoutResponseSymbol = compilation.GetTypeByMetadataName(fullIEndpointWithoutResponse)!;

		string? requestTypeName = null;
		string? responseTypeName = null;
		bool responseIsNullable = false;
		foreach (INamedTypeSymbol interfaceType in typeSymbol.AllInterfaces)
		{
			if (SymbolEqualityComparer.Default.Equals(interfaceType.OriginalDefinition, endpointWithRequestAndResponseSymbol) && interfaceType.TypeArguments.Length == 2)
			{
				requestTypeName = interfaceType.TypeArguments[0].ToDisplayString();
				ITypeSymbol responseType = interfaceType.TypeArguments[1];
				responseTypeName = responseType.ToDisplayString();
				responseIsNullable = IsNullableResponse(responseType);
			}
			else if (SymbolEqualityComparer.Default.Equals(interfaceType.OriginalDefinition, endpointWithoutRequestSymbol) && interfaceType.TypeArguments.Length == 1)
			{
				ITypeSymbol responseType = interfaceType.TypeArguments[0];
				responseTypeName = responseType.ToDisplayString();
				responseIsNullable = IsNullableResponse(responseType);
			}
			else if (SymbolEqualityComparer.Default.Equals(interfaceType.OriginalDefinition, endpointWithoutResponseSymbol) && interfaceType.TypeArguments.Length == 1)
			{
				requestTypeName = interfaceType.TypeArguments[0].ToDisplayString();
			}
		}

		return (requestTypeName, responseTypeName, responseIsNullable);
	}

	static bool IsNullableResponse(ITypeSymbol responseType)
	{
		return responseType.NullableAnnotation == NullableAnnotation.Annotated ||
			responseType is INamedTypeSymbol namedType && namedType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
	}

	static void Execute(ImmutableArray<TypeInfo?> typeInfos, string assemblyName, SourceProductionContext context, bool isLibrary)
	{
		List<EndpointInfo> allEndpoints = [.. typeInfos.OfType<EndpointInfo>()];
		List<EndpointGroupInfo> allEndpointGroups = [.. typeInfos.OfType<EndpointGroupInfo>()];
		List<ValidatorInfo> allValidators = [.. typeInfos.OfType<ValidatorInfo>()];
		List<AbstractValidatorInfo> allAbstractValidators = [.. typeInfos.OfType<AbstractValidatorInfo>()];

		// Never silently map a grouped endpoint at the root when its module lacks metadata.
		HashSet<string> groups = new(allEndpointGroups.Select(g => g.TypeName), StringComparer.Ordinal);
		foreach (EndpointInfo endpoint in allEndpoints.Where(e => e.Group is not null && !groups.Contains(e.Group)).ToArray())
		{
			context.ReportDiagnostic(Diagnostic.Create(missingGroup, endpoint.Location.ToLocation(), endpoint.Group, endpoint.TypeName));
			allEndpoints.Remove(endpoint);
		}

		// Report diagnostics
		foreach (DiagnosticInfo diagnosticInfo in typeInfos.Where(x => x is not null).SelectMany(x => x?.Diagnostics))
		{
			DiagnosticDescriptor descriptor = new(
				diagnosticInfo.Id,
				diagnosticInfo.Title,
				diagnosticInfo.MessageFormat,
				diagnosticInfo.Category,
				diagnosticInfo.Severity,
				isEnabledByDefault: true);
			context.ReportDiagnostic(Diagnostic.Create(descriptor, diagnosticInfo.Location.ToLocation(), diagnosticInfo.MessageArgs));
		}

		// A library may supply groups solely for use by another project.
		IEnumerable<string?> usedGroups = allEndpoints
			.Select(e => e.Group)
			.Where(g => g is not null)
			.Distinct();

		foreach (EndpointGroupInfo group in allEndpointGroups.Where(g => !isLibrary && !usedGroups.Contains(g.TypeName)))
		{
			context.ReportDiagnostic(Diagnostic.Create(
					unusedGroupDescriptor,
					group.Location.ToLocation(),
					group.TypeName));
		}

		// Handle duplicate validators
		IEnumerable<IGrouping<string, ValidatorInfo>> validatorGroups = allValidators.GroupBy(v => v.ValidatedTypeName);

		foreach (IGrouping<string, ValidatorInfo> group in validatorGroups.Where(x => x.Count() > 1))
		{
			// Report error on each duplicate validator
			foreach (ValidatorInfo validator in group)
			{
				context.ReportDiagnostic(Diagnostic.Create(
					duplicateValidatorsDescriptor,
					validator.Location.ToLocation(),
					validator.ValidatedTypeName));
			}
		}

		// A host can supply its own validator, so check after resolving all references.
		foreach (EndpointInfo endpoint in allEndpoints.Where(e => e.HasInternalValidator && !e.DisableValidation && e.RequestType is not null))
		{
			if (!allValidators.Any(v => v.ValidatedTypeName == endpoint.RequestType))
			{
				context.ReportDiagnostic(Diagnostic.Create(missingExportedValidator, endpoint.Location.ToLocation(), endpoint.TypeName, endpoint.RequestType));
			}
		}

		// Check if a validator is on a DontValidateEndpoint
		foreach (EndpointInfo endpoint in allEndpoints.Where(e => e.DisableValidation && e.RequestType is not null))
		{
			ValidatorInfo? validator = allValidators.FirstOrDefault(v => v.ValidatedTypeName.Equals(endpoint.RequestType));

			if (validator is not null)
			{
				context.ReportDiagnostic(Diagnostic.Create(
					hasValidatorButEndpointDisablesValidation,
					validator.Location.ToLocation(),
					endpoint.TypeName,
					validator.ValidatedTypeName));
			}
		}

		// Check if abstract validators match a request type
		foreach (AbstractValidatorInfo abstractValidator in allAbstractValidators)
		{
			bool matchesRequestType = allEndpoints.Any(e => e.RequestType is not null && e.RequestType.Equals(abstractValidator.ValidatedTypeName));
			if (matchesRequestType)
			{
				context.ReportDiagnostic(Diagnostic.Create(
					usingAbstractValidatorOnRequestType,
					abstractValidator.Location.ToLocation(),
					abstractValidator.TypeName,
					abstractValidator.ValidatedTypeName));
			}
		}

		string source = allEndpoints.Count == 0
			? GenerateBlankExtensions(assemblyName)
			: GenerateEndpointExtensions(allEndpoints, allEndpointGroups, allValidators, assemblyName);

		context.AddSource("EndpointExtensions.g.cs", SourceText.From(source, Encoding.UTF8));
	}

	static string GenerateEndpointExtensions(List<EndpointInfo> endpointClasses, List<EndpointGroupInfo> endpointGroups, List<ValidatorInfo> validators, string assemblyName)
	{
		using IndentedTextBuilder builder = new();
		string sanitisedAssemblyName = assemblyName?.Sanitize(string.Empty) ?? "Assembly";

		// Generated identifiers use a running endpoint index. Keep both group and endpoint
		// order stable across builds, even when Roslyn supplies files or references in a different order.
		IGrouping<string?, EndpointInfo>[] groupedEndpoints = [.. endpointClasses
			.OrderBy(x => x.HttpVerb)
			.ThenBy(x => x.RoutePattern, StringComparer.Ordinal)
			.ThenBy(x => x.TypeName, StringComparer.Ordinal)
			.GroupBy(x => x.Group)
			.OrderBy(x => x.Key, StringComparer.Ordinal)];

		builder.AppendLine("""
			  // <auto-generated>
			  //   Generated by the IeuanWalker.MinimalApi.Endpoints
			  //   https://github.com/IeuanWalker/IeuanWalker.MinimalApi.Endpoints
			  // </auto-generated>

			  using Microsoft.AspNetCore.Builder;
			  using Microsoft.AspNetCore.Http;
			  using Microsoft.AspNetCore.Mvc;
			  using Microsoft.Extensions.DependencyInjection;
			  using Microsoft.Extensions.Hosting;
			  using Microsoft.AspNetCore.Routing;
			  using System.Threading;
			  """);

		if (validators.Any())
		{
			builder.AppendLine("using IeuanWalker.MinimalApi.Endpoints.Filters;");
			builder.AppendLine("using FluentValidation;");
		}

		builder.AppendEmptyLine();
		builder.AppendLine($"namespace {assemblyName};");

		builder.AppendEmptyLine();
		builder.AppendLine("#pragma warning disable ASP0018 // Disable specific ASP.NET analyzer that warns about unused route parameters in generated handlers");

		builder.AppendEmptyLine();
		builder.AppendLine("public static class EndpointExtensions");
		using (builder.AppendBlock())
		{
			// Generate AddEndpoints methods
			builder.AppendLine($"public static IHostApplicationBuilder AddEndpoints(this IHostApplicationBuilder builder) => builder.AddEndpointsFrom{sanitisedAssemblyName}();");
			builder.AppendLine($"public static IHostApplicationBuilder AddEndpointsFrom{sanitisedAssemblyName}(this IHostApplicationBuilder builder)");
			using (builder.AppendBlock())
			{
				// Remove each validator after its first registration. Keep the original list intact
				// so every endpoint sharing the request model still gets its validation filter.
				List<ValidatorInfo> validatorsCopy = [.. validators];

				foreach (IGrouping<string?, EndpointInfo> group in groupedEndpoints)
				{
					foreach (EndpointInfo endpoint in group)
					{
						if (endpoint.RequestType is not null && !endpoint.DisableValidation)
						{
							ValidatorInfo? requestValidator = validatorsCopy.FirstOrDefault(x => x.ValidatedTypeName.Equals(endpoint.RequestType));

							if (requestValidator is not null)
							{
								builder.AppendLine($"builder.Services.AddSingleton<IValidator<global::{endpoint.RequestType}>, global::{requestValidator.TypeName}>();");

								validatorsCopy.Remove(requestValidator);
							}
						}

						builder.AppendLine($"builder.Services.AddScoped<global::{endpoint.TypeName}>();");
					}
				}

				builder.AppendEmptyLine();

				if (validatorsCopy.Any())
				{
					builder.AppendLine("// Validators not directly related to an endpoints request model");
					foreach (ValidatorInfo validator in validatorsCopy)
					{
						builder.AppendLine($"builder.Services.AddSingleton<IValidator<global::{validator.ValidatedTypeName}>, global::{validator.TypeName}>();");
					}
					builder.AppendEmptyLine();
				}

				builder.AppendLine("return builder;");
			}

			builder.AppendEmptyLine();

			// Generate MapEndpoints method with grouping
			builder.AppendLine($"public static WebApplication MapEndpoints(this WebApplication app) => app.MapEndpointsFrom{sanitisedAssemblyName}();");
			builder.AppendLine($"public static WebApplication MapEndpointsFrom{sanitisedAssemblyName}(this WebApplication app)");
			using (builder.AppendBlock())
			{
				int groupIndex = 0;
				int endpointIndex = 0;

				foreach (IGrouping<string?, EndpointInfo> endpointGroup in groupedEndpoints)
				{
					if (endpointGroup.Key is not null)
					{
						EndpointGroupInfo group = endpointGroups.First(x => x.TypeName == endpointGroup.Key);

						int lastDotIndex = group.TypeName.LastIndexOf('.');
						string lastSegment = lastDotIndex >= 0 ? group.TypeName.Substring(lastDotIndex + 1) : group.TypeName;
						string groupName = $"group_{lastSegment.Sanitize().ToLowerFirstLetter()}_{groupIndex}";

						builder.AppendLine($"// {new string('*', group.TypeName.Length + 7)}");
						builder.AppendLine($"// GROUP: {group.TypeName}");
						builder.AppendLine($"// {endpointGroup.Count()} endpoints");
						builder.AppendLine($"// {new string('*', group.TypeName.Length + 7)}");
						// Class libraries may lack the Web SDK's implicit Microsoft.AspNetCore.Routing import.
						builder.AppendLine($"RouteGroupBuilder {groupName} = global::{group.TypeName}.Configure(app);");
						builder.AppendEmptyLine();

						foreach (EndpointInfo endpoint in endpointGroup)
						{
							builder.ToEndpoint(endpoint, endpointIndex, validators, (group, groupName));
							builder.AppendEmptyLine();

							endpointIndex++;
						}
					}
					else
					{
						if (endpointClasses.Any(x => x.Group is not null))
						{
							builder.AppendLine("// *********************");
							builder.AppendLine("// Not grouped endpoints");
							builder.AppendLine($"// {endpointGroup.Count()} endpoints");
							builder.AppendLine("// *********************");
							builder.AppendEmptyLine();
						}

						// Endpoints without a group
						foreach (EndpointInfo endpoint in endpointGroup)
						{
							builder.ToEndpoint(endpoint, endpointIndex, validators, null);
							builder.AppendEmptyLine();

							endpointIndex++;
						}
					}

					groupIndex++;
				}

				builder.AppendLine("return app;");
			}
		}

		builder.AppendEmptyLine();
		builder.AppendLine("#pragma warning restore ASP0018");

		return builder.ToString();
	}

	static string GenerateBlankExtensions(string assemblyName)
	{
		string sanitisedAssemblyName = assemblyName?.Sanitize(string.Empty) ?? "Assembly";

		return $$"""
				// <auto-generated>
				//   Generated by the IeuanWalker.MinimalApi.Endpoints
				//   https://github.com/IeuanWalker/IeuanWalker.MinimalApi.Endpoints
				// </auto-generated>

				using Microsoft.AspNetCore.Builder;
				using Microsoft.Extensions.Hosting;

				namespace {{sanitisedAssemblyName}};

				public static class EndpointExtensions
				{
					public static IHostApplicationBuilder AddEndpoints(this IHostApplicationBuilder builder) => builder;
					public static IHostApplicationBuilder AddEndpointsFrom{{sanitisedAssemblyName}}(this IHostApplicationBuilder builder) => builder;
					public static WebApplication MapEndpoints(this WebApplication app) => app;
					public static WebApplication MapEndpointsFrom{{sanitisedAssemblyName}}(this WebApplication app) => app;
				}
				""";
	}
}
