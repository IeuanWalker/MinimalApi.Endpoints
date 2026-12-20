using Asp.Versioning;
using Asp.Versioning.Builder;
using IeuanWalker.MinimalApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace SharedFeature;

public class SharedEndpointGroup : IEndpointGroup
{
	public static ApiVersionSet VersionSet { get; private set; } = null!;

	public static RouteGroupBuilder Configure(WebApplication app)
	{
		VersionSet = app.NewApiVersionSet()
			.HasApiVersion(new ApiVersion(2))
			.ReportApiVersions()
			.Build();

		return app.MapGroup("api/v{version:apiVersion}/validation");
	}
}
