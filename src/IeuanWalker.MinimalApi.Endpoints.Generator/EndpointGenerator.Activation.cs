using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace IeuanWalker.MinimalApi.Endpoints.Generator;

public partial class EndpointGenerator
{
	static readonly DiagnosticDescriptor multipleConstructors = new(
		"MINAPI018", "Multiple public constructors", "Endpoint '{0}' has multiple public constructors. Provide exactly one public constructor.",
		"Endpoint discovery", DiagnosticSeverity.Error, true);

	static readonly DiagnosticDescriptor noConstructor = new(
		"MINAPI019", "Missing public constructor", "Endpoint '{0}' requires a public constructor",
		"Endpoint discovery", DiagnosticSeverity.Error, true);

	static readonly DiagnosticDescriptor unsupportedActivation = new(
		"MINAPI020", "Unsupported endpoint construction", "Cannot construct endpoint '{0}': {1}",
		"Endpoint discovery", DiagnosticSeverity.Error, true);

	static readonly DiagnosticDescriptor unavailableDependency = new(
		"MINAPI021", "Unavailable constructor dependency", "Constructor dependency '{1}' on endpoint '{0}' cannot be referenced by the host. Check assembly references and accessibility.",
		"Endpoint discovery", DiagnosticSeverity.Error, true);

	// Inspect the symbol in the consuming compilation, including constructors from referenced manifests.
	static TypeInfo WithActivation(Compilation compilation, INamedTypeSymbol type, EndpointInfo endpoint,
		Func<ITypeSymbol?, bool>? canReference = null)
	{
		TypeInfo Error(DiagnosticDescriptor rule, string detail = "")
		{
			endpoint.Diagnostics.Add(new DiagnosticInfo(rule.Id, rule.Title.ToString(), rule.MessageFormat.ToString(), rule.Category,
				rule.DefaultSeverity, endpoint.Location, endpoint.TypeName, detail));
			return new TypeInfo(endpoint.TypeName, endpoint.Location, endpoint.Diagnostics);
		}

		IMethodSymbol[] constructors = [.. type.InstanceConstructors.Where(c => c.DeclaredAccessibility == Accessibility.Public)];
		if (constructors.Length == 0)
			return Error(noConstructor);
		if (constructors.Length > 1)
			return Error(multipleConstructors);

		IMethodSymbol constructor = constructors[0];
		// The container owns disposal and supplies optional defaults when a service is absent.
		if (type.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_IDisposable ||
			i.ToDisplayString() == "System.IAsyncDisposable") || constructor.Parameters.Any(p => p.IsOptional))
			return endpoint;

		if (!constructor.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute"))
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
			{
				if (current.GetMembers().Any(m => m is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
					return Error(unsupportedActivation, "Initialise required members in a constructor marked [SetsRequiredMembers].");
			}
		}

		ImmutableArray<string>.Builder dependencies = ImmutableArray.CreateBuilder<string>(constructor.Parameters.Length);
		foreach (IParameterSymbol parameter in constructor.Parameters)
		{
			ITypeSymbol service = parameter.Type;
			if (parameter.RefKind != RefKind.None || service.IsRefLikeType ||
				service.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic)
				return Error(unsupportedActivation, $"Pass service {parameter.Name} by value using a supported parameter type.");
			if (service.TypeKind == TypeKind.Error || !compilation.IsSymbolAccessibleWithin(service, compilation.Assembly) ||
				canReference?.Invoke(service) == false)
				return Error(unavailableDependency, service.ToDisplayString());

			string attribute = "FromServices";
			foreach (AttributeData data in parameter.GetAttributes())
			{
				if (data.AttributeClass?.ToDisplayString() != "Microsoft.Extensions.DependencyInjection.FromKeyedServicesAttribute")
					continue;

				// Preserve the key's runtime type. Delegate unusual keys and inherited keys to DI.
				if (data.ConstructorArguments.Length != 1 || data.ConstructorArguments[0] is not { Kind: TypedConstantKind.Primitive, Value: string or int or bool or char } key)
					return endpoint;
				attribute = $"global::Microsoft.Extensions.DependencyInjection.FromKeyedServices({key.ToCSharpString()})";
			}
			dependencies.Add($"[{attribute}] {service.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}");
		}

		endpoint.Dependencies = dependencies.MoveToImmutable();
		return endpoint;
	}
}
