using FluentValidation;
using IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers.RequestPropertyEnhancer;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace IeuanWalker.MinimalApi.Endpoints.Tests.OpenApiDocumentTransformers.PropertyEnhancer;

public class ValidatorMetadataTests
{
	[Fact]
	public async Task MetadataDocumentsModelsMissingFromApiDescriptions()
	{
		using ServiceProvider services = new ServiceCollection()
			.AddSingleton<IValidator<Request>>(CreateValidator(11))
			.AddValidatorMetadata<Request>()
			.BuildServiceProvider();

		OpenApiSchema schema = await Transform(services);

		schema.MaxLength.ShouldBe(11);
	}

	[Fact]
	public async Task ManualRegistrationIsDiscoveredFromTheDocument()
	{
		using ServiceProvider services = new ServiceCollection()
			.AddSingleton<IValidator<Request>>(CreateValidator(12))
			.AddSingleton<IValidator<Unrelated>>(_ => throw new InvalidOperationException("Unrelated validator was resolved"))
			.BuildServiceProvider();

		OpenApiSchema schema = await Transform(services, typeof(Request));

		schema.MaxLength.ShouldBe(12);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ManuallyRegisteredNestedValidatorIsDiscoveredWithoutMetadata(bool hasGeneratedMetadata)
	{
		ServiceCollection registrations = new();
		registrations.AddSingleton<IValidator<NestedModel>, NestedModelValidator>();
		if (hasGeneratedMetadata)
		{
			registrations.AddValidatorMetadata<Request>();
		}
		using ServiceProvider services = registrations.BuildServiceProvider();

		OpenApiSchema schema = await TransformModel(services, typeof(NestedModel), typeof(Request));

		schema.MaxLength.ShouldBe(17);
	}

	[Fact]
	public async Task DuplicateMetadataAndParametersResolveTheHostOverrideOnlyOnce()
	{
		int resolutions = 0;
		using ServiceProvider services = new ServiceCollection()
			.AddSingleton<IValidator<Request>>(CreateValidator(1))
			.AddValidatorMetadata<Request>()
			.AddValidatorMetadata<Request>()
			.AddTransient<IValidator<Request>>(_ =>
			{
				resolutions++;
				return CreateValidator(13);
			})
			.BuildServiceProvider();

		OpenApiSchema schema = await Transform(services, typeof(Request), typeof(Request));

		resolutions.ShouldBe(1);
		schema.MaxLength.ShouldBe(13);
	}

	[Fact]
	public async Task MissingValidatorLeavesTheSchemaUnchanged()
	{
		using ServiceProvider services = new ServiceCollection()
			.AddValidatorMetadata<Request>()
			.BuildServiceProvider();

		OpenApiSchema schema = await Transform(services, typeof(Request));

		schema.MaxLength.ShouldBeNull();
	}

	static InlineValidator<Request> CreateValidator(int maxLength)
	{
		InlineValidator<Request> validator = new();
		validator.RuleFor(x => x.Name).MaximumLength(maxLength);
		return validator;
	}

	static async Task<OpenApiSchema> Transform(IServiceProvider services, params Type[] parameters)
	{
		return await TransformModel(services, typeof(Request), parameters);
	}

	static async Task<OpenApiSchema> TransformModel(IServiceProvider services, Type model, params Type[] parameters)
	{
		ApiDescription description = new();
		foreach (Type parameter in parameters)
		{
			description.ParameterDescriptions.Add(new ApiParameterDescription { Type = parameter });
		}
		OpenApiDocumentTransformerContext context = new()
		{
			DocumentName = "v1",
			ApplicationServices = services,
			DescriptionGroups = [new ApiDescriptionGroup("v1", [description])]
		};
		OpenApiSchema request = new()
		{
			Properties = new Dictionary<string, IOpenApiSchema>
			{
				["name"] = new OpenApiSchema { Type = JsonSchemaType.String }
			}
		};
		OpenApiDocument document = new()
		{
			Components = new OpenApiComponents
			{
				Schemas = new Dictionary<string, IOpenApiSchema> { [model.FullName!] = request }
			}
		};

		ValidationDocumentTransformer transformer = new() { AutoDocumentDataAnnotationValidation = false };
		await transformer.TransformAsync(document, context, TestContext.Current.CancellationToken);
		return request.Properties["name"].ShouldBeOfType<OpenApiSchema>();
	}

	sealed record Request(string Name);
	sealed record Unrelated;
	sealed record NestedModel(string Name);
	sealed class NestedModelValidator : AbstractValidator<NestedModel>
	{
		public NestedModelValidator() => RuleFor(x => x.Name).MaximumLength(17);
	}
}
