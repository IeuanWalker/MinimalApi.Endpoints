using FluentValidation;
using IeuanWalker.MinimalApi.Endpoints;

namespace Shared;

public class SharedValidationTestModel
{
	public required string Test { get; set; }
}

public class SharedValidationTestModelValidator : Validator<SharedValidationTestModel>
{
	public SharedValidationTestModelValidator()
	{
		RuleFor(x => x.Test)
			.NotEmpty()
			.MinimumLength(5);
	}
}
