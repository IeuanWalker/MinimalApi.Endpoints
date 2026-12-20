using System.Diagnostics.CodeAnalysis;
using IeuanWalker.MinimalApi.Endpoints;
using Shared;
using SharedFeature;

namespace ExampleApi.Endpoints.Validation.GetFluentValidationSharedProject;

public class GetFluentValidationSharedProjectEndpoint : IEndpointWithoutResponse<SharedValidationTestModel>
{
	[ExcludeFromCodeCoverage]
	public static void Configure(RouteHandlerBuilder builder)
	{
		builder
			.Group<SharedEndpointGroup>()
			.Get("/FluentValidation/SharedProject")
			.WithApiVersionSet(SharedEndpointGroup.VersionSet)
			.MapToApiVersion(2)
			.WithName("FluentValidationSharedProject")
			.RequestAsParameters()
			.WithSummary("FluentValidationSharedProject");
	}

	public Task Handle(SharedValidationTestModel request, CancellationToken ct) => Task.CompletedTask;
}
