using System.Diagnostics.CodeAnalysis;
using ExampleApi.Infrastructure;
using IeuanWalker.MinimalApi.Endpoints;
using Shared;

namespace ExampleApi.Endpoints.Validation.GetFluentValidationSharedProject;

public class GetFluentValidationSharedProjectEndpoint : IEndpointWithoutResponse<SharedValidationTestModel>
{
	[ExcludeFromCodeCoverage]
	public static void Configure(RouteHandlerBuilder builder)
	{
		builder
			.Group<ValidationEndpointGroup>()
			.Get("/FluentValidation/SharedProject")
			.Version(1)
			.RequestAsParameters()
			.WithSummary("FluentValidationSharedProject");
	}

	public async Task Handle(SharedValidationTestModel request, CancellationToken ct)
	{
	}
}
