namespace ComparisonWorkload;

public sealed record CalculationRequest(int Left, int Right);
public sealed record CalculationResponse(int Sum);

public sealed class Calculator
{
	public Task<CalculationResponse> Calculate(CalculationRequest request, CancellationToken ct) =>
		Task.FromResult(new CalculationResponse(request.Left + request.Right));
}
