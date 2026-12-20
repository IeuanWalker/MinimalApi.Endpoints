using System.Diagnostics.CodeAnalysis;
using IeuanWalker.MinimalApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Shared;

namespace SharedFeature;

public class GetSharedFeatureEndpoint : IEndpoint<SharedValidationTestModel, Ok<string>>
{
	[ExcludeFromCodeCoverage]
	public static void Configure(RouteHandlerBuilder builder)
	{
		builder
			.Group<SharedEndpointGroup>()
			.Get("/FluentValidation/SharedFeature")
			.WithApiVersionSet(SharedEndpointGroup.VersionSet)
			.MapToApiVersion(2)
			.WithName("FluentValidationSharedFeature")
			.RequestAsParameters()
			.WithSummary("FluentValidationSharedFeature");
	}

	public Task<Ok<string>> Handle(SharedValidationTestModel request, CancellationToken ct) => Task.FromResult(TypedResults.Ok(request.Test));
}
