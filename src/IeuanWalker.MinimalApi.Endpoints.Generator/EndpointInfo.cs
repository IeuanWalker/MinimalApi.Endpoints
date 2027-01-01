using System.Collections.Immutable;
using IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;

namespace IeuanWalker.MinimalApi.Endpoints.Generator;

public class TypeInfo
{
	public TypeInfo(string typeName, CachableLocation location, List<DiagnosticInfo> diagnostics)
	{
		TypeName = typeName;
		Location = location;
		Diagnostics = diagnostics;
	}

	public string TypeName { get; }
	public CachableLocation Location { get; }
	public List<DiagnosticInfo> Diagnostics { get; }
}

public sealed class ValidatorInfo : TypeInfo
{
	public ValidatorInfo(string typeName, string validatedTypeName, string assemblyName, CachableLocation location, List<DiagnosticInfo> diagnostics)
		: base(typeName, location, diagnostics)
	{
		ValidatedTypeName = validatedTypeName;
		AssemblyName = assemblyName;
	}

	public string AssemblyName { get; }
	public string ValidatedTypeName { get; }
	internal string? ManifestModel { get; set; }
}

sealed class InternalValidatorModelInfo(string model) : TypeInfo(model, default, []);

public sealed class AbstractValidatorInfo : TypeInfo
{
	public AbstractValidatorInfo(string typeName, string validatedTypeName, CachableLocation location, List<DiagnosticInfo> diagnostics)
		: base(typeName, location, diagnostics)
	{
		ValidatedTypeName = validatedTypeName;
	}

	public string ValidatedTypeName { get; }
}

public sealed class EndpointGroupInfo : TypeInfo
{
	public EndpointGroupInfo(string typeName, string pattern, string? withName, string? withTags, CachableLocation location, List<DiagnosticInfo> diagnostics)
		: base(typeName, location, diagnostics)
	{
		Pattern = pattern;
		WithName = withName;
		WithTags = withTags;
	}

	public string Pattern { get; set; }
	public string? WithName { get; }
	public string? WithTags { get; }
}

public sealed class EndpointInfo : TypeInfo
{
	public EndpointInfo(
		string typeName,
		HttpVerb httpVerb,
		string routePattern,
		string? withName,
		string? withTags,
		string? group,
		string? requestType,
		(RequestBindingTypeEnum requestType, string? name)? requestBindingType,
		bool disableValidation,
		string? responseType,
		CachableLocation location,
		List<DiagnosticInfo> diagnostics,
		bool responseIsNullable = false)
		: base(typeName, location, diagnostics)
	{
		HttpVerb = httpVerb;
		RoutePattern = routePattern;
		WithName = withName;
		WithTags = withTags;
		Group = group;
		RequestType = requestType;
		RequestBindingType = requestBindingType;
		DisableValidation = disableValidation;
		ResponseType = responseType;
		ResponseIsNullable = responseIsNullable;
	}

	public HttpVerb HttpVerb { get; }
	public string RoutePattern { get; }
	public string? WithName { get; }
	public string? WithTags { get; }
	public string? Group { get; }
	public string? RequestType { get; }
	public (RequestBindingTypeEnum requestType, string? name)? RequestBindingType { get; }
	public string? ResponseType { get; }
	public bool ResponseIsNullable { get; }

	// Default means container activation. Empty means direct parameterless construction.
	internal ImmutableArray<string> Dependencies { get; set; }
	public bool DisableValidation { get; }
}
