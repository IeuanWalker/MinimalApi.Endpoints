namespace MinimalApi.TestFixtures;

internal static class ManifestSources
{
	internal const string shared = """
		namespace Contracts;
		public record Request(string Name);
		public class RequestValidator : Validator<Request> { }
		public class BookingGroup : IEndpointGroup
		{
			public static RouteGroupBuilder Configure(WebApplication app) => app.MapGroup("/bookings");
		}
		""";

	internal const string includeBookings = "[assembly: IncludeEndpointsFrom<Bookings.Marker>]\n";
	internal const string includeFeature = "[assembly: IncludeEndpointsFrom<Contracts.Marker>]\n";

	internal const string feature = """
		namespace Bookings;
		public class Marker { }
		public class Create : IEndpoint<Contracts.Request, string?>
		{
			public static void Configure(RouteHandlerBuilder builder) =>
				builder.Group<Contracts.BookingGroup>().Post("/create").RequestFromBody();

			public Task<string?> Handle(Contracts.Request request, CancellationToken ct) =>
				Task.FromResult<string?>(request.Name);
		}
		""";

	internal static string FeatureWithValidator(string accessibility, string option = "") =>
		shared.Replace("public class RequestValidator", $"{accessibility} class RequestValidator", StringComparison.Ordinal)
			+ feature.Replace("namespace Bookings;", "", StringComparison.Ordinal)
				.Replace(".RequestFromBody()", ".RequestFromBody()" + option, StringComparison.Ordinal);
}
