using FluentValidation;

// Both assemblies are referenced by the runner. Keep their linked model types unambiguous.
#if STANDARD_API
namespace StandardWorkload;
#else
namespace ComparisonWorkload;
#endif

public sealed record CalculationRequest(int Left, int Right);
public sealed record CalculationResponse(int Sum);

public sealed class Calculator
{
	public Task<CalculationResponse> Calculate(CalculationRequest request, CancellationToken ct) =>
		Task.FromResult(new CalculationResponse(request.Left + request.Right));
}

public sealed record LookupRequest(int Id, int Offset);
public sealed record OrderRequest(int Quantity);

public sealed class ScopedValue { public int Value => 10; }
public sealed class SingletonValue { public int Value => 20; }
public sealed class TransientValue { public int Value => 12; }
public sealed record KeyedValue(int Value);

public static class Workload
{
	public static void AddWorkload(this IServiceCollection services)
	{
		services.AddScoped<Calculator>();
		services.AddScoped<ScopedValue>();
		services.AddSingleton<SingletonValue>();
		services.AddTransient<TransientValue>();
		services.AddKeyedSingleton("primary", new KeyedValue(42));
	}

	public static async Task<int> YieldAsync(ScopedValue service, CancellationToken ct)
	{
		await Task.Yield();
		ct.ThrowIfCancellationRequested();
		return service.Value;
	}

	public static void ConfigureRules(AbstractValidator<OrderRequest> validator) =>
		validator.RuleFor(x => x.Quantity).GreaterThan(0).WithMessage("Positive quantity required");
}
