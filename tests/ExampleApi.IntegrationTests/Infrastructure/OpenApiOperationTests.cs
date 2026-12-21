using System.Text.Json;
using IeuanWalker.MinimalApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ExampleApi.IntegrationTests.Infrastructure;

public class OpenApiOperationTests
{
	[Fact]
	public async Task SharedPath_UsesTheParametersAndRulesOfEachVersionAndMethod()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		WebApplicationBuilder builder = WebApplication.CreateBuilder();
		builder.WebHost.UseTestServer();
		foreach (string version in new[] { "v1", "v2" })
		{
			builder.Services.AddOpenApi(version, options => options.EnhancePropertiesAndValidation(
				autoDocumentFluentValidation: false, autoDocumentDataAnnotationValidation: false));
		}

		await using WebApplication app = builder.Build();
		app.MapOpenApi();
		app.MapGet("/items", ([AsParameters] SearchV1 request) => request.Name)
			.WithGroupName("v1")
			.WithValidationRules<SearchV1>(rules => rules.Property(x => x.Name).MinLength(2));
		app.MapGet("/items", ([AsParameters] SearchV2 request) => request.Name)
			.WithGroupName("v2")
			.WithValidationRules<SearchV2>(rules => rules.Property(x => x.Name).MinLength(4));
		app.MapDelete("/items", ([AsParameters] DeleteV2 request) => request.Name)
			.WithGroupName("v2")
			.WithValidationRules<DeleteV2>(rules => rules.Property(x => x.Name).MinLength(6));

		await app.StartAsync(ct);
		using HttpClient client = app.GetTestClient();
		using JsonDocument v1 = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json", ct));
		using JsonDocument v2 = JsonDocument.Parse(await client.GetStringAsync("/openapi/v2.json", ct));

		MinLength(v1, "get").ShouldBe(2);
		MinLength(v2, "get").ShouldBe(4);
		MinLength(v2, "delete").ShouldBe(6);

		static int MinLength(JsonDocument document, string method) => document.RootElement
			.GetProperty("paths").GetProperty("/items").GetProperty(method)
			.GetProperty("parameters")[0].GetProperty("schema").GetProperty("minLength").GetInt32();
	}

	public record SearchV1(string Name);
	public record SearchV2(string Name);
	public record DeleteV2(string Name);
}
