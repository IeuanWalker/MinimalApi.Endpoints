using System.Collections.Immutable;
using IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace IeuanWalker.MinimalApi.Endpoints.Generator.Tests;

public class TypeInfoSequenceComparerTests
{
	static readonly TypeInfoSequenceComparer comparer = TypeInfoSequenceComparer.Instance;

	[Fact]
	public void DependencyChangesInvalidateDiscoveryAndEmission()
	{
		static ImmutableArray<TypeInfo> WithDependencies(ImmutableArray<string> dependencies)
		{
			ImmutableArray<TypeInfo> items = Metadata();
			((EndpointInfo)items[0]).Dependencies = dependencies;
			return items;
		}

		const string blue = "[FromKeyedServices(\"blue\")] Service";
		const string red = "[FromKeyedServices(\"red\")] Service";
		foreach (TypeInfoSequenceComparer comparison in new[] { comparer, TypeInfoSequenceComparer.ForEmission })
		{
			ImmutableArray<TypeInfo> original = WithDependencies([blue, "Other"]);
			ImmutableArray<TypeInfo> copy = WithDependencies([blue, "Other"]);
			comparison.Equals(original, copy).ShouldBeTrue();
			comparison.GetHashCode(original).ShouldBe(comparison.GetHashCode(copy));
			comparison.Equals(original, WithDependencies(["Other", blue])).ShouldBeFalse();
			comparison.Equals(original, WithDependencies([blue, "Different"])).ShouldBeFalse();
			comparison.Equals(original, WithDependencies([red, "Other"])).ShouldBeFalse();
			comparison.Equals(WithDependencies([]), WithDependencies(default)).ShouldBeFalse();
		}
	}

	[Fact]
	public void IndependentlyAllocatedMetadataAndDiagnosticsCompareByValue()
	{
		ImmutableArray<TypeInfo> first = Metadata();
		ImmutableArray<TypeInfo> second = Metadata();

		comparer.Equals(first, second).ShouldBeTrue();
		comparer.GetHashCode(first).ShouldBe(comparer.GetHashCode(second));
		comparer.Equals(first, [.. second.Reverse()]).ShouldBeFalse();
		comparer.Equals(first, second.RemoveAt(0)).ShouldBeFalse();
	}

	[Fact]
	public void EmissionIgnoresMovedLocationsAndDiagnosticArgumentsButTracksBindingChanges()
	{
		TypeInfoSequenceComparer emission = TypeInfoSequenceComparer.ForEmission;
		ImmutableArray<TypeInfo> original = Metadata();
		ImmutableArray<TypeInfo> moved = Metadata(path: "Moved.cs", version: 3);
		emission.Equals(original, moved).ShouldBeTrue();
		emission.GetHashCode(original).ShouldBe(emission.GetHashCode(moved));
		emission.Equals(original, Metadata(bindingName: "other")).ShouldBeFalse();
	}

	[Fact]
	public void ChangesToRegistrationOrDiagnosticInputsInvalidateTheSequence()
	{
		ImmutableArray<TypeInfo> original = Metadata();
		comparer.Equals(original, Metadata(bindingName: "other")).ShouldBeFalse();
		comparer.Equals(original, Metadata(nullable: false)).ShouldBeFalse();
		comparer.Equals(original, Metadata(markedModel: "Other")).ShouldBeFalse();
		comparer.Equals(original, Metadata(groupTags: "other")).ShouldBeFalse();
		comparer.Equals(original, Metadata(assembly: "Other")).ShouldBeFalse();
		comparer.Equals(original, Metadata(abstractModel: "Other")).ShouldBeFalse();
		comparer.Equals(original, Metadata(version: 3)).ShouldBeFalse();
		comparer.Equals(original, Metadata(path: "Other.cs")).ShouldBeFalse();
	}

	static ImmutableArray<TypeInfo> Metadata(string bindingName = "id", bool nullable = true,
		string markedModel = "Model", string groupTags = "Tags", string assembly = "Feature",
		string abstractModel = "Model", int version = 2, string path = "Host.cs")
	{
		CachableLocation location = CachableLocation.FromLocation(Location.Create(path, default, new LinePositionSpan()));
		return [
			new EndpointInfo("Endpoint", HttpVerb.Get, "/get", "Get", "Tags", "Group", "Model",
				(RequestBindingTypeEnum.FromQuery, bindingName), false, "Response", location, [], nullable),
			new InternalValidatorModelInfo(markedModel),
			new EndpointGroupInfo("Group", "/group", "GroupName", groupTags, default, []),
			new ValidatorInfo("Validator", "Model", assembly, default, []),
			new AbstractValidatorInfo("AbstractValidator", abstractModel, default, []),
			new TypeInfo("Feature", default, [new DiagnosticInfo("MINAPI012", "Version", "{0} {1}",
				"Endpoint discovery", DiagnosticSeverity.Error, location, "Feature", version)])
		];
	}
}
