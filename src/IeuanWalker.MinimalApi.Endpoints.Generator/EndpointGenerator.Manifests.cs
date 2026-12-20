using System.Collections.Immutable;
using System.Text;
using IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace IeuanWalker.MinimalApi.Endpoints.Generator;

public partial class EndpointGenerator
{
	const string manifestName = "IeuanWalker.MinimalApi.Endpoints.EndpointManifestAttribute";
	// Bump this when older readers can no longer interpret the emitted attributes correctly.
	const int manifestVersion = 1;

	static readonly DiagnosticDescriptor missingGroup = new(
		"MINAPI011", "Missing endpoint group metadata",
		"Group '{0}' used by '{1}' is unavailable. Make the group public and build its project with the endpoint generator.",
		"Map group", DiagnosticSeverity.Error, true);

	static readonly DiagnosticDescriptor unsupportedManifest = new(
		"MINAPI012", "Unsupported endpoint manifest",
		"Assembly '{0}' uses endpoint manifest version {1}. Rebuild the host and feature with compatible generator versions.",
		"Endpoint discovery", DiagnosticSeverity.Error, true);

	static readonly DiagnosticDescriptor missingExportedValidator = new(
		"MINAPI013", "Referenced endpoint loses request validation",
		"Endpoint '{0}' would be mapped without a FluentValidationFilter because its validator for '{1}' is internal. Make the validator public or provide a matching Validator<T> in the consuming project.",
		"Validation", DiagnosticSeverity.Error, true);

	static readonly DiagnosticDescriptor conflictingType = new(
		"MINAPI014", "Conflicting type names across assemblies",
		"Type '{0}' is defined in multiple assemblies: {1}. Rename the type or change its namespace so generated endpoint registrations can reference it unambiguously.",
		"Endpoint discovery", DiagnosticSeverity.Error, true);

	static bool IsPublic(INamedTypeSymbol type)
	{
		// A public nested type still requires an accessible, closed containing type in the host.
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.DeclaredAccessibility != Accessibility.Public || current.IsGenericType)
			{
				return false;
			}
		}
		return true;
	}

	static TypeInfo? GetValidator(Compilation compilation, INamedTypeSymbol type, CachableLocation location, Func<ITypeSymbol?, bool>? canReference = null)
	{
		INamedTypeSymbol? validator = compilation.GetTypeByMetadataName(fullValidator);
		if (validator is not null &&
			type.GetValidatedTypeFromValidator(validator) is { } model)
		{
			if (canReference?.Invoke(model) == false)
			{
				return null;
			}

			return new ValidatorInfo(type.ToDisplayString(), model.ToDisplayString(modelTypeFormat), type.ContainingAssembly.Name, location, [])
			{
				ManifestModel = !IsPublic(type) && IsPublicModel(model)
					? model.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
					: null
			};
		}

		INamedTypeSymbol? fluent = compilation.GetTypeByMetadataName(fullAbstractValidator);
		if (fluent is not null &&
			type.GetValidatedTypeFromValidator(fluent) is { } request)
		{
			if (canReference?.Invoke(request) == false)
			{
				return null;
			}

			return new AbstractValidatorInfo(type.ToDisplayString(), request.ToDisplayString(modelTypeFormat), location, []);
		}
		return null;
	}

	static bool IsPublicModel(ITypeSymbol model) => model switch
	{
		IArrayTypeSymbol array => IsPublicModel(array.ElementType),
		INamedTypeSymbol named => named.DeclaredAccessibility == Accessibility.Public &&
			(named.ContainingType is null || IsPublicModel(named.ContainingType)) && named.TypeArguments.All(IsPublicModel),
		_ => false
	};

	// Each assembly describes only its own declarations. Re-exporting imports would duplicate
	// a shared library's entries when several feature projects reference it.
	static void WriteManifest(SourceProductionContext context, ImmutableArray<TypeInfo> types, ImmutableArray<string> internalValidatorModels)
	{
		StringBuilder source = new();
		foreach (TypeInfo type in types.OrderBy(t => t.TypeName, StringComparer.Ordinal))
		{
			context.CancellationToken.ThrowIfCancellationRequested();
			if (type is not (EndpointInfo or EndpointGroupInfo or ValidatorInfo or AbstractValidatorInfo))
			{
				continue;
			}

			// typeof preserves symbol identity across projects. Capture Configure calls here
			// because the consuming project may only have access to compiled metadata.
			source.Append($"[assembly: global::{manifestName}({manifestVersion}, typeof(global::{type.TypeName})");
			if (type is EndpointGroupInfo group)
			{
				Add("Pattern", group.Pattern);
				Add("WithName", group.WithName);
				Add("WithTags", group.WithTags);
			}
			else if (type is EndpointInfo endpoint)
			{
				Add("Verb", endpoint.HttpVerb.ToString());
				Add("Pattern", endpoint.RoutePattern);
				Add("WithName", endpoint.WithName);
				Add("WithTags", endpoint.WithTags);
				if (endpoint.Group is not null)
				{
					source.Append($", Group = typeof(global::{endpoint.Group})");
				}
				if (endpoint.RequestBindingType is { } binding)
				{
					Add("Binding", binding.requestType.ToString());
					Add("BindingName", binding.name);
				}
				if (endpoint.DisableValidation)
				{
					source.Append(", DisableValidation = true");
				}
				if (endpoint.ResponseIsNullable)
				{
					source.Append(", ResponseIsNullable = true");
				}
			}
			source.AppendLine(")]");
		}

		// Emit markers even in a validator-only library. No reference to the internal type escapes.
		foreach (string model in internalValidatorModels.Distinct(StringComparer.Ordinal).OrderBy(m => m, StringComparer.Ordinal))
		{
			context.CancellationToken.ThrowIfCancellationRequested();
			source.AppendLine($"[assembly: global::{manifestName}({manifestVersion}, typeof({model}), HasInternalValidator = true)]");
		}

		if (source.Length > 0)
		{
			context.AddSource("EndpointManifest.g.cs", SourceText.From("// <auto-generated/>\n" + source, Encoding.UTF8));
		}

		void Add(string key, string? value)
		{
			if (value is not null)
			{
				source.Append($", {key} = {SymbolDisplay.FormatLiteral(value, true)}");
			}
		}
	}

	static ImmutableArray<TypeInfo?> ReadManifests(Compilation compilation, CancellationToken ct)
	{
		INamedTypeSymbol? manifest = compilation.GetTypeByMetadataName(manifestName);
		if (manifest is null)
		{
			return [];
		}

		// Assembly attributes work for both in-memory project references and compiled DLLs.
		// Reading them avoids walking every namespace and type in each referenced assembly.
		ImmutableArray<TypeInfo?>.Builder result = ImmutableArray.CreateBuilder<TypeInfo?>();
		HashSet<ISymbol> seen = new(SymbolEqualityComparer.Default);
		HashSet<ISymbol> markedModels = new(SymbolEqualityComparer.Default);
		Dictionary<string, INamedTypeSymbol?> resolvedTypes = new(StringComparer.Ordinal);
		foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols.OrderBy(a => a.Identity.ToString(), StringComparer.Ordinal))
		{
			ct.ThrowIfCancellationRequested();
			foreach (AttributeData entry in assembly.GetAttributes())
			{
				if (!SymbolEqualityComparer.Default.Equals(entry.AttributeClass, manifest) ||
					entry.ConstructorArguments.Length != 2 ||
					entry.ConstructorArguments[0].Value is not int version ||
					entry.ConstructorArguments[1].Value is not ITypeSymbol symbol)
				{
					continue;
				}

				if (version != manifestVersion)
				{
					// Report the incompatibility once per assembly and skip its remaining entries.
					result.Add(new TypeInfo(assembly.Name, default, [new DiagnosticInfo(
						unsupportedManifest.Id, unsupportedManifest.Title.ToString(), unsupportedManifest.MessageFormat.ToString(),
						unsupportedManifest.Category, unsupportedManifest.DefaultSeverity, default, assembly.Name, version)]));
					break;
				}

				// Markers may point to models owned by another assembly. Keep their identities
				// separate from registrations, which must belong to the declaring assembly.
				if (entry.NamedArguments.Any(a => a.Key == "HasInternalValidator" && a.Value.Value is true))
				{
					if (markedModels.Add(symbol) && CanReference(symbol))
					{
						result.Add(new InternalValidatorModelInfo(symbol.ToDisplayString(modelTypeFormat)));
					}
					continue;
				}

				if (symbol is INamedTypeSymbol type && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, assembly) &&
					type.TypeKind != TypeKind.Error && !type.IsAbstract && IsPublic(type) && seen.Add(type) &&
					CanReference(type) && ReadEntry(compilation, type, entry, CanReference) is { } info)
				{
					result.Add(info);
				}
			}
		}
		return result.ToImmutable();

		// global:: resolves names in the host, where a local declaration can hide a referenced
		// type. Check each definition once, including types inside arrays and generic arguments.
		bool CanReference(ITypeSymbol? symbol)
		{
			if (symbol is IArrayTypeSymbol array)
			{
				return CanReference(array.ElementType);
			}

			if (symbol is not INamedTypeSymbol named)
			{
				return true;
			}

			if (!CanReference(named.ContainingType) || !named.TypeArguments.All(CanReference))
			{
				return false;
			}

			// A unique accessible candidate may hide an inaccessible type from another assembly.
			// Cache the candidate, since each caller can be asking about a different symbol.
			INamedTypeSymbol definition = named.OriginalDefinition;
			string metadataName = GetMetadataName(definition);
			if (resolvedTypes.TryGetValue(metadataName, out INamedTypeSymbol? resolved))
			{
				return SymbolEqualityComparer.Default.Equals(resolved, definition);
			}

			INamedTypeSymbol[] candidates = compilation.GetTypesByMetadataName(metadataName)
				.Where(t => compilation.IsSymbolAccessibleWithin(t, compilation.Assembly)).ToArray();
			resolved = candidates.Length == 1 ? candidates[0] : null;
			resolvedTypes.Add(metadataName, resolved);
			if (candidates.Length > 1)
			{
				string assemblies = string.Join(", ", candidates.Select(t => t.ContainingAssembly.Name).OrderBy(n => n, StringComparer.Ordinal));
				Location? local = candidates.SelectMany(t => t.Locations).FirstOrDefault(l => l.IsInSource);
				CachableLocation location = local is null ? default : CachableLocation.FromLocation(local);
				result.Add(new TypeInfo(metadataName, location, [new DiagnosticInfo(
					conflictingType.Id, conflictingType.Title.ToString(), conflictingType.MessageFormat.ToString(),
					conflictingType.Category, conflictingType.DefaultSeverity, location, named.OriginalDefinition.ToDisplayString(), assemblies)]));
			}
			return SymbolEqualityComparer.Default.Equals(resolved, definition);
		}
	}

	static string GetMetadataName(INamedTypeSymbol type)
	{
		if (type.ContainingType is { } parent)
		{
			return GetMetadataName(parent) + "+" + type.MetadataName;
		}

		return type.ContainingNamespace.IsGlobalNamespace ? type.MetadataName :
			type.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.None)) + "." + type.MetadataName;
	}

	static TypeInfo? ReadEntry(Compilation compilation, INamedTypeSymbol type, AttributeData entry, Func<ITypeSymbol?, bool> canReference)
	{
		object? Value(string key)
		{
			foreach (KeyValuePair<string, TypedConstant> argument in entry.NamedArguments)
			{
				if (argument.Key == key)
				{
					return argument.Value.Value;
				}
			}
			return null;
		}
		string? Text(string name) => Value(name) as string;

		// WriteManifest emits only the type for validators, a pattern for groups,
		// and both a pattern and an HTTP verb for endpoints.
		if (Text("Pattern") is not { } pattern)
		{
			return GetValidator(compilation, type, default, canReference);
		}

		string name = type.ToDisplayString();
		if (Text("Verb") is not { } verb)
		{
			return new EndpointGroupInfo(name, pattern, Text("WithName"), Text("WithTags"), default, []);
		}

		if (!Enum.TryParse(verb, out HttpVerb method) || !Enum.IsDefined(typeof(HttpVerb), method))
		{
			return null;
		}

		(RequestBindingTypeEnum, string?)? binding = null;
		if (Text("Binding") is { } bindingName)
		{
			if (!Enum.TryParse(bindingName, out RequestBindingTypeEnum kind) || !Enum.IsDefined(typeof(RequestBindingTypeEnum), kind))
			{
				return null;
			}

			binding = (kind, Text("BindingName"));
		}

		// Resolve request and response types from the implemented interfaces in the consuming
		// compilation. The manifest carries the declaring project's response nullability decision.
		(ITypeSymbol? request, ITypeSymbol? response) = GetSignature(compilation, type);
		INamedTypeSymbol? group = Value("Group") as INamedTypeSymbol;
		// A library exports only public groups. Reject a missing or inaccessible group before
		// matching by name, so a host group cannot supply a different route or authorization policy.
		if (entry.NamedArguments.Any(a => a.Key == "Group") &&
			(group is null || group.TypeKind == TypeKind.Error || !IsPublic(group) ||
				!compilation.IsSymbolAccessibleWithin(group, compilation.Assembly)))
		{
			return new TypeInfo(name, default, [new DiagnosticInfo(
				missingGroup.Id, missingGroup.Title.ToString(), missingGroup.MessageFormat.ToString(),
				missingGroup.Category, missingGroup.DefaultSeverity, default, group?.ToDisplayString() ?? "<unresolved>", name)]);
		}

		// Generated mappings name the group and request directly. The compiler infers the response from Handle.
		if (!canReference(group) || !canReference(request))
		{
			return null;
		}

		return new EndpointInfo(name, method, pattern, Text("WithName"), Text("WithTags"),
			group?.ToDisplayString(), request?.ToDisplayString(modelTypeFormat), binding,
			Value("DisableValidation") is true, response?.ToDisplayString(), default, [], Value("ResponseIsNullable") is true);
	}
}
