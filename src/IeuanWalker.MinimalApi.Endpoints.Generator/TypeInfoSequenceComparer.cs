using System.Collections.Immutable;
using IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;
using Microsoft.CodeAnalysis;

namespace IeuanWalker.MinimalApi.Endpoints.Generator;

sealed class TypeInfoSequenceComparer : IEqualityComparer<ImmutableArray<TypeInfo>>
{
	public static readonly TypeInfoSequenceComparer Instance = new(includeDiagnostics: true);
	// Only apply this after diagnostics have been separated from the generated source.
	public static readonly TypeInfoSequenceComparer ForEmission = new(includeDiagnostics: false);

	readonly bool _includeDiagnostics;

	TypeInfoSequenceComparer(bool includeDiagnostics)
	{
		_includeDiagnostics = includeDiagnostics;
	}

	public bool Equals(ImmutableArray<TypeInfo> x, ImmutableArray<TypeInfo> y)
	{
		if (x == y)
		{
			return true;
		}

		if (x.IsDefault || y.IsDefault || x.Length != y.Length)
		{
			return false;
		}

		for (int i = 0; i < x.Length; i++)
		{
			if (!SameType(x[i], y[i]))
			{
				return false;
			}
		}
		return true;
	}

	bool SameType(TypeInfo x, TypeInfo y)
	{
		if (ReferenceEquals(x, y))
		{
			return true;
		}

		if (x.GetType() != y.GetType() || x.TypeName != y.TypeName ||
			(_includeDiagnostics && !SameDiagnostics(x, y)))
		{
			return false;
		}

		return (x, y) switch
		{
			(EndpointInfo a, EndpointInfo b) => RouteKey(a) == RouteKey(b) && HandlerKey(a) == HandlerKey(b) &&
				a.Dependencies.IsDefault == b.Dependencies.IsDefault &&
				(a.Dependencies.IsDefault || a.Dependencies.SequenceEqual(b.Dependencies)),
			(EndpointGroupInfo a, EndpointGroupInfo b) => GroupKey(a) == GroupKey(b),
			(ValidatorInfo a, ValidatorInfo b) => ValidatorKey(a) == ValidatorKey(b),
			(InternalValidatorModelInfo, InternalValidatorModelInfo) => true,
			(AbstractValidatorInfo a, AbstractValidatorInfo b) => a.ValidatedTypeName == b.ValidatedTypeName,
			// Plain TypeInfo carries diagnostics. New subclasses must opt in to caching.
			_ => x.GetType() == typeof(TypeInfo)
		};
	}

	static bool SameDiagnostics(TypeInfo x, TypeInfo y)
	{
		if (x.Location != y.Location || x.Diagnostics.Count != y.Diagnostics.Count)
		{
			return false;
		}

		for (int i = 0; i < x.Diagnostics.Count; i++)
		{
			DiagnosticInfo left = x.Diagnostics[i];
			DiagnosticInfo right = y.Diagnostics[i];
			if (DiagnosticKey(left) != DiagnosticKey(right) || !left.MessageArgs.SequenceEqual(right.MessageArgs))
			{
				return false;
			}
		}

		return true;
	}

	static (HttpVerb, string, string?, string?, string?) RouteKey(EndpointInfo e) =>
		(e.HttpVerb, e.RoutePattern, e.WithName, e.WithTags, e.Group);

	static (string?, (RequestBindingTypeEnum, string?)?, bool, string?, bool) HandlerKey(EndpointInfo e) =>
		(e.RequestType, e.RequestBindingType, e.DisableValidation, e.ResponseType, e.ResponseIsNullable);

	static (string, string?, string?) GroupKey(EndpointGroupInfo g) => (g.Pattern, g.WithName, g.WithTags);
	static (string, string, string?) ValidatorKey(ValidatorInfo v) => (v.ValidatedTypeName, v.AssemblyName, v.ManifestModel);
	static (string, string, string, string, DiagnosticSeverity, CachableLocation) DiagnosticKey(DiagnosticInfo d) =>
		(d.Id, d.Title, d.MessageFormat, d.Category, d.Severity, d.Location);

	public int GetHashCode(ImmutableArray<TypeInfo> items)
	{
		if (items.IsDefault)
		{
			return 0;
		}

		int hash = 17;
		foreach (TypeInfo item in items)
		{
			hash = unchecked(hash * 31);
			int metadata = item switch
			{
				EndpointInfo endpoint => (RouteKey(endpoint), HandlerKey(endpoint)).GetHashCode(),
				EndpointGroupInfo group => GroupKey(group).GetHashCode(),
				ValidatorInfo validator => ValidatorKey(validator).GetHashCode(),
				AbstractValidatorInfo validator => validator.ValidatedTypeName.GetHashCode(),
				_ => 0
			};
			hash = unchecked(hash + (item.GetType(), item.TypeName, metadata).GetHashCode());
			if (item is EndpointInfo info && !info.Dependencies.IsDefault)
			{
				foreach (string dependency in info.Dependencies)
					hash = unchecked(hash * 31 + dependency.GetHashCode());
			}
			if (!_includeDiagnostics)
			{
				continue;
			}

			hash = unchecked(hash * 31 + item.Location.GetHashCode());
			foreach (DiagnosticInfo diagnostic in item.Diagnostics)
			{
				hash = unchecked(hash * 31 + DiagnosticKey(diagnostic).GetHashCode());
				foreach (object? arg in diagnostic.MessageArgs)
				{
					hash = unchecked(hash * 31 + (arg?.GetHashCode() ?? 0));
				}
			}
		}
		return hash;
	}
}
