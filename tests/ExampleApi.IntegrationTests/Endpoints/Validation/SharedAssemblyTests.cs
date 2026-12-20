using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Shared;
using SharedFeature;

namespace ExampleApi.IntegrationTests.Endpoints.Validation;

public class SharedAssemblyTests : IClassFixture<ExampleApiWebApplicationFactory>
{
	const string groupPath = "/api/v2/validation/FluentValidation";
	readonly ExampleApiWebApplicationFactory _factory;
	readonly HttpClient _client;

	public SharedAssemblyTests(ExampleApiWebApplicationFactory factory)
	{
		_factory = factory;
		_client = factory.CreateClient();
	}

	[Fact]
	public void AddEndpoints_RegistersSharedValidatorOnceAndScopesFeatureEndpoint()
	{
		using IServiceScope first = _factory.Services.CreateScope();
		using IServiceScope second = _factory.Services.CreateScope();

		IValidator<SharedValidationTestModel> validator = first.ServiceProvider
			.GetServices<IValidator<SharedValidationTestModel>>().Single();
		validator.ShouldBeOfType<SharedValidationTestModelValidator>();
		second.ServiceProvider.GetRequiredService<IValidator<SharedValidationTestModel>>().ShouldBeSameAs(validator);

		GetSharedFeatureEndpoint endpoint = first.ServiceProvider.GetServices<GetSharedFeatureEndpoint>().Single();
		first.ServiceProvider.GetRequiredService<GetSharedFeatureEndpoint>().ShouldBeSameAs(endpoint);
		second.ServiceProvider.GetRequiredService<GetSharedFeatureEndpoint>().ShouldNotBeSameAs(endpoint);
	}

	[Theory]
	[InlineData("SharedProject")]
	[InlineData("SharedFeature")]
	public async Task LocalAndReferencedEndpoints_RejectShortValuesUsingSharedValidator(string route)
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		using HttpResponseMessage response = await _client.GetAsync($"{groupPath}/{route}?Test=abcd", ct);

		response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
		JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
		problem.GetProperty("errors").GetProperty(nameof(SharedValidationTestModel.Test)).GetArrayLength().ShouldBe(1);
	}

	[Fact]
	public async Task LocalEndpoint_UsesReferencedGroupPrefix()
	{
		using HttpResponseMessage response = await _client.GetAsync($"{groupPath}/SharedProject?Test=abcde", TestContext.Current.CancellationToken);

		response.StatusCode.ShouldBe(HttpStatusCode.OK);
	}

	[Fact]
	public async Task ReferencedEndpoint_BindsQueryAndInvokesFeatureHandler()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		using HttpResponseMessage response = await _client.GetAsync($"{groupPath}/SharedFeature?Test=abcde", ct);

		response.StatusCode.ShouldBe(HttpStatusCode.OK);
		(await response.Content.ReadFromJsonAsync<string>(ct)).ShouldBe("abcde");
	}

	[Fact]
	public async Task OpenApi_IncludesBothNamedOperationsAndValidationResponses()
	{
		string json = await _client.GetStringAsync("/openapi/v2.json", TestContext.Current.CancellationToken);
		using JsonDocument document = JsonDocument.Parse(json);
		JsonElement paths = document.RootElement.GetProperty("paths");

		foreach (string route in new[] { "SharedProject", "SharedFeature" })
		{
			JsonElement operation = paths.GetProperty($"{groupPath}/{route}").GetProperty("get");
			operation.GetProperty("operationId").GetString().ShouldBe($"FluentValidation{route}");
			operation.GetProperty("responses").TryGetProperty("400", out _).ShouldBeTrue();
		}
	}
}
