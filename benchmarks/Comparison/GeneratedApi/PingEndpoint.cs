using IeuanWalker.MinimalApi.Endpoints;

namespace GeneratedApi;

public sealed class PingEndpoint : IEndpointWithoutRequest<string>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Get("/ping");

	public Task<string> Handle(CancellationToken ct) => Task.FromResult("pong");
}
