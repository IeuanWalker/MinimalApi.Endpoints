using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;

namespace IeuanWalker.MinimalApi.Endpoints.Filters;

public class FluentValidationFilter<T> : IEndpointFilter
{
	readonly IValidator<T> _validator;

	public FluentValidationFilter(IValidator<T> validator)
	{
		_validator = validator ?? throw new ArgumentNullException(nameof(validator));
	}

	public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
	{
		for (int i = 0; i < context.Arguments.Count; i++)
		{
			if (context.Arguments[i] is not T request)
			{
				continue;
			}

			ValidationResult validationResult = await _validator.ValidateAsync(request, context.HttpContext.RequestAborted);

			if (!validationResult.IsValid)
			{
				return Results.ValidationProblem(validationResult.ToDictionary());
			}

			break;
		}

		return await next.Invoke(context);
	}
}
