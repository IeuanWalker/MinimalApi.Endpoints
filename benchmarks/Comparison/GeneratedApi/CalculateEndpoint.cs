using ComparisonWorkload;
using IeuanWalker.MinimalApi.Endpoints;

namespace GeneratedApi;

public sealed class CalculateEndpoint(Calculator calculator) : IEndpoint<CalculationRequest, CalculationResponse>
{
	public static void Configure(RouteHandlerBuilder builder) => builder.Post("/calculate").RequestFromBody();

	public Task<CalculationResponse> Handle(CalculationRequest request, CancellationToken ct) =>
		calculator.Calculate(request, ct);
}
