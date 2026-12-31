using System.Net;
using System.Text.Json;
using IeuanWalker.MinimalApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ExampleApi.IntegrationTests.Infrastructure;

public class OpenApiOperationTests
{
	[Fact]
	public async Task StandardEndpoints_DocumentRequestRulesWhenOtherParametersComeFirst()
	{
		CancellationToken ct = TestContext.Current.CancellationToken;
		WebApplicationBuilder builder = WebApplication.CreateBuilder();
		builder.WebHost.UseTestServer();
		builder.Services.AddSingleton<ProbeService>();
		builder.Services.AddOpenApi(options => options.EnhancePropertiesAndValidation(false, false));
		await using WebApplication app = builder.Build();
		app.MapOpenApi();
		app.MapGet("/guid", ([FromQuery] Guid tenantId, [AsParameters] SearchV1 request) => request.Name)
			.WithValidationRules<SearchV1>(rules => rules.Property(x => x.Name).MinLength(4));
		app.MapGet("/service", (ProbeService service, [AsParameters] SearchV2 request) => request.Name)
			.WithValidationRules<SearchV2>(rules => rules.Property(x => x.Name).MinLength(6));
		app.MapGet("/address", ([FromQuery] IPAddress address, [AsParameters] SearchV1 request) => request.Name)
			.WithValidationRules<SearchV1>(rules => rules.Property(x => x.Name).MinLength(4));
		app.MapGet("/header", ([AsParameters] HeaderSearch request) => request.Token)
			.WithValidationRules<HeaderSearch>(rules => rules.Property(x => x.Token).MinLength(8));
		app.MapGet("/route/{id}", ([AsParameters] RouteSearch request) => request.Id)
			.WithValidationRules<RouteSearch>(rules => rules.Property(x => x.Id).MinLength(9));
		app.MapGet("/multiple", ([AsParameters] SearchV1 request, [AsParameters] SecondSearch other) => request.Name)
			.WithValidationRules<SearchV1>(rules => rules.Property(x => x.Name).MinLength(4))
			.WithValidationRules<SecondSearch>(rules => rules.Property(x => x.Code).MinLength(7));
		await app.StartAsync(ct);
		using HttpClient client = app.GetTestClient();
		using JsonDocument document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json", ct));

		MinLength("/guid", "Name").ShouldBe(4);
		MinLength("/service", "Name").ShouldBe(6);
		MinLength("/address", "Name").ShouldBe(4);
		MinLength("/header", "Token").ShouldBe(8);
		MinLength("/route/{id}", "Id").ShouldBe(9);
		JsonElement addressSchema = Parameter("/address", "address").GetProperty("schema");
		if (addressSchema.TryGetProperty("type", out JsonElement type))
		{
			type.GetString().ShouldNotBe("integer");
		}
		else
		{
			addressSchema.TryGetProperty("$ref", out _).ShouldBeTrue();
		}
		MinLength("/multiple", "Name").ShouldBe(4);
		MinLength("/multiple", "Code").ShouldBe(7);

		int MinLength(string path, string parameterName)
		{
			return Parameter(path, parameterName).GetProperty("schema").GetProperty("minLength").GetInt32();
		}

		JsonElement Parameter(string path, string parameterName) => document.RootElement.GetProperty("paths")
			.GetProperty(path).GetProperty("get").GetProperty("parameters").EnumerateArray().Single(p =>
				p.GetProperty("name").GetString()!.Equals(parameterName, StringComparison.OrdinalIgnoreCase));
	}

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
	public record SecondSearch(string Code);
	public record HeaderSearch([property: FromHeader] string Token);
	public record RouteSearch([property: FromRoute] string Id);
	public sealed class ProbeService;
}
