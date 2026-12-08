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
public class EndpointGenerator : IIncrementalGenerator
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
		// Extract type information during syntax analysis
		IncrementalValuesProvider<TypeInfo?> typeInfos = context.SyntaxProvider
			.CreateSyntaxProvider(
				predicate: static (s, _) => s is TypeDeclarationSyntax tds && tds.BaseList is not null,
				transform: static (ctx, ct) => ExtractTypeInfo(ctx, ct))
			.Where(static typeInfo => typeInfo is not null);

		// Collect all type information
		IncrementalValueProvider<ImmutableArray<TypeInfo?>> collectedTypeInfos = typeInfos.Collect();

		// Get assembly name from compilation
		IncrementalValueProvider<string> assemblyNameProvider = context.CompilationProvider
			.Select(static (compilation, _) => compilation.Assembly.Name.Trim());

		// Combine collected type infos with assembly name
		IncrementalValueProvider<(ImmutableArray<TypeInfo?>, string)> combined =
			collectedTypeInfos.Combine(assemblyNameProvider);

		// Generate source output
		context.RegisterSourceOutput(combined,
			static (spc, source) => Execute(source.Item1, source.Item2, spc));
	}

	static TypeInfo? ExtractTypeInfo(GeneratorSyntaxContext context, CancellationToken cancellationToken)
	{
		if (context.Node is not TypeDeclarationSyntax typeDeclaration)
		{
			return null;
		}

		SemanticModel semanticModel = context.SemanticModel;
		INamedTypeSymbol? typeSymbol = semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken);

		if (typeSymbol is null || typeSymbol.IsAbstract)
		{
			return null;
		}

		Compilation compilation = semanticModel.Compilation;

		List<DiagnosticInfo> diagnostics = [];
		CachableLocation location = CachableLocation.FromLocation(typeDeclaration.GetLocation());
		string typeName = typeSymbol.ToDisplayString();

		// Check if this is a validator
		INamedTypeSymbol validatorSymbol = compilation.GetTypeByMetadataName(fullValidator)!;
		bool isValidator = typeSymbol.InheritsFromValidatorBase(validatorSymbol);
		if (isValidator)
		{
			ITypeSymbol? validatedType = typeSymbol.GetValidatedTypeFromValidator(validatorSymbol);
			string? validatedTypeName = validatedType?.ToDisplayString();
			if (validatedTypeName is not null)
			{
				return new ValidatorInfo(typeName, validatedTypeName, location, [.. diagnostics]);
			}
		}

		// Check if this is an AbstractValidator from FluentValidation
		INamedTypeSymbol abstractValidatorSymbol = compilation.GetTypeByMetadataName(fullAbstractValidator)!;
		bool isAbstractValidator = typeSymbol.InheritsFromValidatorBase(abstractValidatorSymbol);
		if (isAbstractValidator)
		{
			ITypeSymbol? validatedType = typeSymbol.GetValidatedTypeFromValidator(abstractValidatorSymbol);
			string? validatedTypeName = validatedType?.ToDisplayString();
			if (validatedTypeName is not null)
			{
				return new AbstractValidatorInfo(typeName, validatedTypeName, location, [.. diagnostics]);
			}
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

		(bool isObsolete, string? obsoleteMessage) = GetObsoleteMetadata(typeSymbol);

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
			isObsolete,
			obsoleteMessage,
			responseIsNullable);
	}

	static (bool isObsolete, string? message) GetObsoleteMetadata(INamedTypeSymbol typeSymbol)
	{
		AttributeData? obsoleteAttribute = typeSymbol
			.GetAttributes()
			.FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == typeof(ObsoleteAttribute).FullName);

		if (obsoleteAttribute is null)
		{
			return (false, null);
		}

		string? message = obsoleteAttribute.ConstructorArguments.Length > 0
			? obsoleteAttribute.ConstructorArguments[0].Value as string
			: null;

		return (true, message);
	}

	static bool IsNullableResponse(ITypeSymbol responseType)
	{
		return responseType.NullableAnnotation == NullableAnnotation.Annotated ||
			responseType is INamedTypeSymbol namedType && namedType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
	}

	static void Execute(ImmutableArray<TypeInfo?> typeInfos, string assemblyName, SourceProductionContext context)
	{
		List<EndpointInfo> allEndpoints = [.. typeInfos.OfType<EndpointInfo>()];
		List<EndpointGroupInfo> allEndpointGroups = [.. typeInfos.OfType<EndpointGroupInfo>()];
		List<ValidatorInfo> allValidators = [.. typeInfos.OfType<ValidatorInfo>()];
		List<AbstractValidatorInfo> allAbstractValidators = [.. typeInfos.OfType<AbstractValidatorInfo>()];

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

		// Check for unused groups
		IEnumerable<string?> usedGroups = allEndpoints
			.Select(e => e.Group)
			.Where(g => g is not null)
			.Distinct();

		foreach (EndpointGroupInfo group in allEndpointGroups.Where(g => !usedGroups.Contains(g.TypeName)))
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

		IGrouping<string?, EndpointInfo>[] groupedEndpoints = endpointClasses
			.OrderBy(x => x.HttpVerb)
			.ThenBy(x => x.RoutePattern, StringComparer.Ordinal)
			.ThenBy(x => x.TypeName, StringComparer.Ordinal)
			.GroupBy(x => x.Group)
			.OrderBy(x => x.Key, StringComparer.Ordinal)
			.ToArray();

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
						builder.AppendLine($"RouteGroupBuilder {groupName} = {group.TypeName}.Configure(app);");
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
