using System.Diagnostics.CodeAnalysis;
using Asp.Versioning;
using Asp.Versioning.Builder;
using IeuanWalker.MinimalApi.Endpoints;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ExampleApi.Infrastructure;

[ExcludeFromCodeCoverage]
public static class VersioningConfiguration
{
	public static IHostApplicationBuilder AddApiVersioning(this IHostApplicationBuilder builder)
	{
		IApiVersioningBuilder versioning = builder.Services
			.AddApiVersioning(options =>
			{
				options.ReportApiVersions = true;
				options.AssumeDefaultVersionWhenUnspecified = true;
			})
			.AddApiExplorer(config =>
			{
				config.GroupNameFormat = "'v'VVV";
				config.SubstituteApiVersionInUrl = true;
			});
#if NET11_0_OR_GREATER
		// Asp.Versioning.OpenApi 10 requires Microsoft.OpenApi 2.x.
		foreach (ApiVersion version in versions)
		{
			builder.Services.AddOpenApi($"v{version.MajorVersion}", options => ConfigureDocument(options, version.ToString()));
		}
#else
		versioning.AddOpenApi(options => ConfigureDocument(options.Document, options.Description.ApiVersion.ToString()));
#endif

		return builder;
	}

	static readonly ApiVersion[] versions = [new(1), new(2)];

	static void ConfigureDocument(OpenApiOptions options, string version)
	{
		options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
#if NET11_0_OR_GREATER
		options.AddOperationTransformer((operation, _, _) =>
		{
			foreach (OpenApiParameter parameter in (operation.Parameters ?? []).OfType<OpenApiParameter>())
			{
				if (parameter.Name == "api-version" && parameter.Schema is OpenApiSchema schema)
				{
					parameter.Description = "The requested API version";
					schema.Enum = [System.Text.Json.Nodes.JsonValue.Create($"{version}.0")];
				}
			}

			return Task.CompletedTask;
		});
#endif
		options.CreateSchemaReferenceId = jsonTypeInfo =>
			OpenApiOptions.CreateDefaultSchemaReferenceId(jsonTypeInfo) is null
				? null
				: jsonTypeInfo.Type.FullName?.Replace('+', '.');
		options.AddDocumentTransformer((document, _, _) =>
		{
			document.Info = new OpenApiInfo
			{
				Title = "Test API",
				Version = version,
				Description = "Example API demonstrating MinimalApi.Endpoints."
			};

			return Task.CompletedTask;
		});
		options.EnhancePropertiesAndValidation();
	}

	public static ApiVersionSet ApiVersionSet { get; set; } = null!;

	public static WebApplication UseApiVersioning(this WebApplication app)
	{
		ApiVersionSetBuilder versions = app.NewApiVersionSet();
		foreach (ApiVersion version in VersioningConfiguration.versions)
		{
			versions.HasApiVersion(version);
		}

		ApiVersionSet = versions.ReportApiVersions().Build();

		return app;
	}

	public static RouteHandlerBuilder Version(this RouteHandlerBuilder builder, double version)
	{
		return builder
			.WithApiVersionSet(ApiVersionSet)
			.MapToApiVersion(version);
	}
}
