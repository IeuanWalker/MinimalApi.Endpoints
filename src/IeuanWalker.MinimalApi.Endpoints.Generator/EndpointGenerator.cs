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
		messageFormat: "Multiple validators found for '{0}': {1}. Keep only one validator for this model.",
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

	static readonly DiagnosticDescriptor excludedLibraryEndpoint = new(
		"MINAPI015", "Library endpoint excluded from registration",
		"The host cannot register endpoint '{0}' because it is not publicly accessible. Make the endpoint and any containing types public.",
		"Endpoint discovery", DiagnosticSeverity.Warning, true);

	const string fullValidator = "IeuanWalker.MinimalApi.Endpoints.Validator`1";
	const string fullIEndpointGroup = "IeuanWalker.MinimalApi.Endpoints.IEndpointGroup";
	const string fullIEndpointBase = "IeuanWalker.MinimalApi.Endpoints.IEndpointBase";
	const string fullIEndpointWithRequestAndResponse = "IeuanWalker.MinimalApi.Endpoints.IEndpoint`2";
	const string fullIEndpointWithoutRequest = "IeuanWalker.MinimalApi.Endpoints.IEndpointWithoutRequest`1";
	const string fullIEndpointWithoutResponse = "IeuanWalker.MinimalApi.Endpoints.IEndpointWithoutResponse`1";
	const string fullAbstractValidator = "FluentValidation.AbstractValidator`1";

	// Registration writers add global:: themselves. Use the same CLR names for
	// request binding and validator matching, including aliases such as string and int.
	static readonly SymbolDisplayFormat modelTypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
		.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted)
		.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers |
			SymbolDisplayMiscellaneousOptions.ExpandNullable | SymbolDisplayMiscellaneousOptions.ExpandValueTuple);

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

		// Libraries publish only their own public declarations. Hosts also register their internal types.
		IncrementalValueProvider<ImmutableArray<TypeInfo>> exports = local.Where(static item => item.Export)
			.Select(static (item, _) => item.Info!).Collect();
		// Record the affected request models without exposing internal validator types.
		IncrementalValueProvider<ImmutableArray<string>> internalValidatorModels = local
			.Where(static item => !item.Export && item.Info is ValidatorInfo { ManifestModel: not null })
			.Select(static (item, _) => ((ValidatorInfo)item.Info!).ManifestModel!).Collect();
		context.RegisterSourceOutput(exports.Combine(internalValidatorModels),
			static (spc, input) => WriteManifest(spc, input.Left, input.Right));

		IncrementalValueProvider<ImmutableArray<TypeInfo?>> types = local.Select(static (item, _) => item.Info).Collect()
			.WithComparer(TypeInfoSequenceComparer.Instance);
		// A referenced project can change without any local syntax changing. Read its manifest
		// from the assembly symbols Roslyn supplies with each compilation snapshot.
		// Reading the same manifests creates fresh objects. Only changes to their values
		// should invalidate registration when the host compilation changes.
		IncrementalValueProvider<ImmutableArray<TypeInfo?>> references = context.CompilationProvider
			.Select(static (c, ct) => IsLibrary(c) ? [] : ReadManifests(c, ct))
			.WithComparer(TypeInfoSequenceComparer.Instance);
		IncrementalValueProvider<(string Name, bool IsLibrary)> target = context.CompilationProvider.Select(static (c, _) =>
			(Name: c.Assembly.Name.Trim(), IsLibrary: IsLibrary(c)));

		// Only the declaring library can point to endpoints omitted from its manifest.
		IncrementalValuesProvider<(string TypeName, CachableLocation Location)> excludedEndpoints = local.Where(static item => !item.Export && item.Info is EndpointInfo)
			.Select(static (item, _) => (item.Info!.TypeName, item.Info.Location));
		context.RegisterSourceOutput(excludedEndpoints.Combine(target), static (spc, input) =>
		{
			if (input.Right.IsLibrary)
			{
				spc.ReportDiagnostic(Diagnostic.Create(excludedLibraryEndpoint, input.Left.Location.ToLocation(), input.Left.TypeName));
			}
		});

		context.RegisterSourceOutput(types.Combine(references).Combine(target).WithTrackingName("EndpointRegistration"), static (spc, input) =>
		{
			((ImmutableArray<TypeInfo?> localTypes, ImmutableArray<TypeInfo?> imported), (string? assemblyName, bool isLibrary)) = input;
			// Resolve groups and validators after merging, since each may live in a different project.
			Execute(localTypes, imported, assemblyName, spc, isLibrary);
		});
	}

	static bool IsLibrary(Compilation compilation) => compilation.Options.OutputKind is
		OutputKind.DynamicallyLinkedLibrary or OutputKind.NetModule or OutputKind.WindowsRuntimeMetadata;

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
		if (!isEndpointGroup)
		{
			INamedTypeSymbol? endpointBaseSymbol = compilation.GetTypeByMetadataName(fullIEndpointBase);
			if (endpointBaseSymbol is null || !typeSymbol.AllInterfaces.Contains(endpointBaseSymbol, SymbolEqualityComparer.Default))
			{
				return null;
			}
		}

		EndpointConfigurationParser configuration = new(typeDeclaration, semanticModel, cancellationToken);
		if (isEndpointGroup)
		{
			string? pattern = configuration.GetPatternFromEndpointGroup(typeSymbol.Name, diagnostics);
			return pattern is not null
				? new EndpointGroupInfo(typeName, pattern, configuration.WithName, configuration.WithTags, location, diagnostics)
				: diagnostics.Count > 0 ? new TypeInfo(typeName, location, diagnostics) : null;
		}

		(HttpVerb verb, string pattern)? verbAndPattern = configuration.GetVerbAndPattern(typeSymbol.Name, diagnostics);
		if (verbAndPattern is null)
		{
			return diagnostics.Count > 0 ? new TypeInfo(typeName, location, diagnostics) : null;
		}

		string? group = configuration.GetGroup(endpointGroupSymbol, diagnostics);
		if (configuration.HasGroup && group is null)
		{
			if (diagnostics.Count == 0)
			{
				diagnostics.Add(new DiagnosticInfo(missingGroup.Id, missingGroup.Title.ToString(), missingGroup.MessageFormat.ToString(),
					missingGroup.Category, missingGroup.DefaultSeverity, location, "<unresolved>", typeName));
			}
			return new TypeInfo(typeName, location, diagnostics);
		}

		(RequestBindingTypeEnum requestType, string? name)? binding = configuration.GetRequestTypeAndName(diagnostics);
		if (diagnostics.Any(d => d.Id == "MINAPI017"))
		{
			return new TypeInfo(typeName, location, diagnostics);
		}

		(ITypeSymbol? request, ITypeSymbol? response) = GetSignature(compilation, typeSymbol);

		return new EndpointInfo(
			typeName,
			verbAndPattern.Value.verb,
			verbAndPattern.Value.pattern,
			configuration.WithName,
			configuration.WithTags,
			group,
			request?.ToDisplayString(modelTypeFormat),
			binding,
			configuration.DisableValidation,
			response?.ToDisplayString(),
			location,
			diagnostics,
			response is not null && IsNullableResponse(response));
	}

	static (ITypeSymbol? Request, ITypeSymbol? Response) GetSignature(Compilation compilation, INamedTypeSymbol typeSymbol)
	{
		INamedTypeSymbol endpointWithRequestAndResponseSymbol = compilation.GetTypeByMetadataName(fullIEndpointWithRequestAndResponse)!;
		INamedTypeSymbol endpointWithoutRequestSymbol = compilation.GetTypeByMetadataName(fullIEndpointWithoutRequest)!;
		INamedTypeSymbol endpointWithoutResponseSymbol = compilation.GetTypeByMetadataName(fullIEndpointWithoutResponse)!;

		ITypeSymbol? request = null;
		ITypeSymbol? response = null;
		foreach (INamedTypeSymbol interfaceType in typeSymbol.AllInterfaces)
		{
			if (SymbolEqualityComparer.Default.Equals(interfaceType.OriginalDefinition, endpointWithRequestAndResponseSymbol) && interfaceType.TypeArguments.Length == 2)
			{
				request = interfaceType.TypeArguments[0];
				response = interfaceType.TypeArguments[1];
			}
			else if (SymbolEqualityComparer.Default.Equals(interfaceType.OriginalDefinition, endpointWithoutRequestSymbol) && interfaceType.TypeArguments.Length == 1)
			{
				response = interfaceType.TypeArguments[0];
			}
			else if (SymbolEqualityComparer.Default.Equals(interfaceType.OriginalDefinition, endpointWithoutResponseSymbol) && interfaceType.TypeArguments.Length == 1)
			{
				request = interfaceType.TypeArguments[0];
			}
		}

		return (request, response);
	}

	static bool IsNullableResponse(ITypeSymbol responseType)
	{
		return responseType.NullableAnnotation == NullableAnnotation.Annotated ||
			responseType is INamedTypeSymbol namedType && namedType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
	}

	static void Execute(ImmutableArray<TypeInfo?> localTypes, ImmutableArray<TypeInfo?> imported, string assemblyName, SourceProductionContext context, bool isLibrary)
	{
		ImmutableArray<TypeInfo?> typeInfos = localTypes.AddRange(imported);
		bool hasTypeCollision = false;
		foreach (DiagnosticInfo diagnosticInfo in typeInfos.Where(x => x is not null).SelectMany(x => x?.Diagnostics))
		{
			hasTypeCollision |= diagnosticInfo.Id == conflictingType.Id;
			DiagnosticDescriptor descriptor = new(
				diagnosticInfo.Id,
				diagnosticInfo.Title,
				diagnosticInfo.MessageFormat,
				diagnosticInfo.Category,
				diagnosticInfo.Severity,
				isEnabledByDefault: true);
			context.ReportDiagnostic(Diagnostic.Create(descriptor, diagnosticInfo.Location.ToLocation(), diagnosticInfo.MessageArgs));
		}

		// Keep the host entry points available while the build fails. Matching an incomplete
		// set of types could otherwise generate routes without their groups or validators.
		if (hasTypeCollision)
		{
			context.AddSource("EndpointExtensions.g.cs", SourceText.From(GenerateBlankExtensions(assemblyName), Encoding.UTF8));
			return;
		}

		List<EndpointInfo> allEndpoints = [.. typeInfos.OfType<EndpointInfo>()];
		List<EndpointGroupInfo> allEndpointGroups = [.. typeInfos.OfType<EndpointGroupInfo>()];
		List<ValidatorInfo> allValidators = [.. typeInfos.OfType<ValidatorInfo>()];
		List<AbstractValidatorInfo> allAbstractValidators = [.. typeInfos.OfType<AbstractValidatorInfo>()];

		// Only the host has the complete set of groups, including those declared in other projects.
		// A test runner can reference API groups transitively without hosting any routes.
		// allEndpoints contains local endpoints and those explicitly included by this host.
		if (!isLibrary && (allEndpoints.Count > 0 || localTypes.Any(t => t is EndpointGroupInfo)))
		{
			HashSet<string> groups = new(allEndpointGroups.Select(g => g.TypeName), StringComparer.Ordinal);
			foreach (EndpointInfo endpoint in allEndpoints.Where(e => e.Group is not null && !groups.Contains(e.Group)).ToArray())
			{
				context.ReportDiagnostic(Diagnostic.Create(missingGroup, endpoint.Location.ToLocation(), endpoint.Group, endpoint.TypeName));
				allEndpoints.Remove(endpoint);
			}

			groups.ExceptWith(allEndpoints.Select(e => e.Group).OfType<string>());
			foreach (EndpointGroupInfo group in allEndpointGroups)
			{
				if (groups.Contains(group.TypeName))
				{
					context.ReportDiagnostic(Diagnostic.Create(unusedGroupDescriptor, group.Location.ToLocation(), group.TypeName));
				}
			}
		}

		// Handle duplicate validators
		IEnumerable<IGrouping<string, ValidatorInfo>> validatorGroups = allValidators.GroupBy(v => v.ValidatedTypeName);

		foreach (IGrouping<string, ValidatorInfo> group in validatorGroups.Where(x => x.Count() > 1))
		{
			string conflicts = string.Join(", ", group
				.OrderBy(v => v.AssemblyName, StringComparer.Ordinal)
				.ThenBy(v => v.TypeName, StringComparer.Ordinal)
				.Select(v => $"'{v.TypeName}' (assembly '{v.AssemblyName}')"));

			// Point to each local declaration, or report once if all validators come from metadata.
			IEnumerable<Location> locations = group.Select(v => v.Location.ToLocation())
				.Where(location => location != Location.None)
				.DefaultIfEmpty(Location.None);
			foreach (Location location in locations)
			{
				context.ReportDiagnostic(Diagnostic.Create(duplicateValidatorsDescriptor, location, group.Key, conflicts));
			}
		}

		// The validator, model and endpoint can each come from a different assembly.
		// A matching validator anywhere in the host's registrations satisfies the requirement.
		HashSet<string> missingValidators = new(typeInfos.OfType<InternalValidatorModelInfo>().Select(m => m.TypeName), StringComparer.Ordinal);
		missingValidators.ExceptWith(allValidators.Select(v => v.ValidatedTypeName));
		foreach (EndpointInfo endpoint in allEndpoints)
		{
			if (!endpoint.DisableValidation && endpoint.RequestType is not null && missingValidators.Contains(endpoint.RequestType))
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

		// Emitting even empty extensions in libraries makes the host's calls ambiguous.
		if (isLibrary)
		{
			return;
		}

		string source = allEndpoints.Count == 0
			? GenerateBlankExtensions(assemblyName)
			: GenerateEndpointExtensions(allEndpoints, allEndpointGroups, allValidators, assemblyName);

		context.AddSource("EndpointExtensions.g.cs", SourceText.From(source, Encoding.UTF8));
	}

	static string GenerateEndpointExtensions(List<EndpointInfo> endpointClasses, List<EndpointGroupInfo> endpointGroups, List<ValidatorInfo> validators, string assemblyName)
	{
		using IndentedTextBuilder builder = new();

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
			builder.AppendLine("public static IHostApplicationBuilder AddEndpoints(this IHostApplicationBuilder builder)");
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
			builder.AppendLine("public static WebApplication MapEndpoints(this WebApplication app)");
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
		return $$"""
				// <auto-generated>
				//   Generated by the IeuanWalker.MinimalApi.Endpoints
				//   https://github.com/IeuanWalker/IeuanWalker.MinimalApi.Endpoints
				// </auto-generated>

				using Microsoft.AspNetCore.Builder;
				using Microsoft.Extensions.Hosting;

				namespace {{assemblyName}};

				public static class EndpointExtensions
				{
					public static IHostApplicationBuilder AddEndpoints(this IHostApplicationBuilder builder) => builder;
					public static WebApplication MapEndpoints(this WebApplication app) => app;
				}
				""";
	}
}
