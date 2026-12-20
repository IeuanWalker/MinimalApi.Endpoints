namespace IeuanWalker.MinimalApi.Endpoints;

/// <summary>Includes all public endpoints from the assembly declaring <typeparamref name="TMarker"/> in the host.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class IncludeEndpointsFromAttribute<TMarker> : Attribute;

/// <summary>Includes all public endpoints from the assembly declaring the supplied marker type in the host.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class IncludeEndpointsFromAttribute(Type markerType) : Attribute
{
	public Type MarkerType { get; } = markerType;
}
