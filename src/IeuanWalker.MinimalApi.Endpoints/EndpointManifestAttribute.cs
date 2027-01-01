using System.ComponentModel;

namespace IeuanWalker.MinimalApi.Endpoints;

/// <summary>Compile-time metadata emitted and consumed by the endpoint generator.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class EndpointManifestAttribute(int version, Type implementation) : Attribute
{
	public int Version { get; } = version;
	public Type Implementation { get; } = implementation;
	public string? Verb { get; set; }
	public string? Pattern { get; set; }
	public string? WithName { get; set; }
	public string? WithTags { get; set; }
	public Type? Group { get; set; }
	public string? Binding { get; set; }
	public string? BindingName { get; set; }
	public bool DisableValidation { get; set; }
	public bool HasInternalValidator { get; set; }
	public bool UseScopedActivation { get; set; }
	public bool ResponseIsNullable { get; set; }
}
