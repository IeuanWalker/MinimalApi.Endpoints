using IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers.PropertyEnhancer.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.OpenApi;

namespace IeuanWalker.MinimalApi.Endpoints.Tests.OpenApiDocumentTransformers.PropertyEnhancer.Core;

public class EndpointRequestTypeMapperTests
{
	#region ResolveRequestTypeForPath Tests

	[Fact]
	public void ResolveRequestTypeForPath_MatchesVersionedRoute()
	{
		// Arrange
		Dictionary<string, Type> map = new(StringComparer.OrdinalIgnoreCase)
		{
			["/api/v{version:apiVersion}/todos/{id}"] = typeof(TestRequest)
		};

		// Act
		Type? result = EndpointRequestTypeMapper.ResolveRequestTypeForPath("/api/v1/todos/{id}", map);

		// Assert
		result.ShouldBe(typeof(TestRequest));
	}

	[Fact]
	public void BuildEndpointToRequestTypeMapping_IgnoresNonRouteEndpoint_ReturnsEmptyMapping()
	{
		// Arrange
		Endpoint endpoint = new((RequestDelegate)(_ => Task.CompletedTask), new EndpointMetadataCollection(), "non-route");
		EndpointDataSource endpointDataSource = new SimpleEndpointDataSource(new[]
		{
			endpoint
		});

		ServiceProvider services = new ServiceCollection()
			.AddSingleton<EndpointDataSource>(endpointDataSource)
			.BuildServiceProvider();

		OpenApiDocumentTransformerContext context = new()
		{
			DocumentName = "v1",
			ApplicationServices = services,
			DescriptionGroups = new List<ApiDescriptionGroup>()
		};

		// Act
		Dictionary<string, Dictionary<string, Type>> result = EndpointRequestTypeMapper.BuildEndpointToRequestTypeMapping(context);

		// Assert
		result.ShouldBeEmpty();
	}

	[Fact]
	public void BuildEndpointToRequestTypeMapping_RouteEndpointWithNoMethodInfo_ReturnsEmptyMapping()
	{
		// Arrange
		string routePatternText = "/api/test/{id}";

		RoutePattern routePattern = RoutePatternFactory.Parse(routePatternText);
		RouteEndpoint routeEndpoint = new(
			(RequestDelegate)(_ => Task.CompletedTask),
			routePattern,
			order: 0,
			metadata: new EndpointMetadataCollection(),
			displayName: "test");

		EndpointDataSource endpointDataSource = new SimpleEndpointDataSource([routeEndpoint]);

		ServiceProvider services = new ServiceCollection()
			.AddSingleton<EndpointDataSource>(endpointDataSource)
			.BuildServiceProvider();

		OpenApiDocumentTransformerContext context = new()
		{
			DocumentName = "v1",
			ApplicationServices = services,
			DescriptionGroups = []
		};

		// Act
		Dictionary<string, Dictionary<string, Type>> result = EndpointRequestTypeMapper.BuildEndpointToRequestTypeMapping(context);

		// Assert
		result.ShouldBeEmpty();
	}

	[Fact]
	public void BuildEndpointToRequestTypeMapping_RouteEndpointWithEmptyRoutePattern_ReturnsEmptyMapping()
	{
		// Arrange
		RoutePattern routePattern = RoutePatternFactory.Parse(string.Empty);
		RouteEndpoint routeEndpoint = new(
			(RequestDelegate)(_ => Task.CompletedTask),
			routePattern,
			order: 0,
			metadata: new EndpointMetadataCollection(),
			displayName: "test");

		EndpointDataSource endpointDataSource = new SimpleEndpointDataSource([routeEndpoint]);

		ServiceProvider services = new ServiceCollection()
			.AddSingleton<EndpointDataSource>(endpointDataSource)
			.BuildServiceProvider();

		OpenApiDocumentTransformerContext context = new()
		{
			DocumentName = "v1",
			ApplicationServices = services,
			DescriptionGroups = []
		};

		// Act
		Dictionary<string, Dictionary<string, Type>> result = EndpointRequestTypeMapper.BuildEndpointToRequestTypeMapping(context);

		// Assert
		result.ShouldBeEmpty();
	}

	[Fact]
	public void BuildEndpointToRequestTypeMapping_NoEndpointDataSource_ReturnsEmptyMapping()
	{
		// Arrange
		ServiceProvider services = new ServiceCollection().BuildServiceProvider();
		OpenApiDocumentTransformerContext context = new()
		{
			DocumentName = "v1",
			ApplicationServices = services,
			DescriptionGroups = new List<ApiDescriptionGroup>()
		};

		// Act
		Dictionary<string, Dictionary<string, Type>> result = EndpointRequestTypeMapper.BuildEndpointToRequestTypeMapping(context);

		// Assert
		result.ShouldBeEmpty();
	}

	[Fact]
	public void ResolveRequestTypeForPath_NoMatch_ReturnsNull()
	{
		// Arrange
		Dictionary<string, Type> map = new(StringComparer.OrdinalIgnoreCase)
		{
			["/api/other/{id}"] = typeof(TestRequest)
		};

		// Act
		Type? result = EndpointRequestTypeMapper.ResolveRequestTypeForPath("/api/v1/todos/{id}", map);

		// Assert
		result.ShouldBeNull();
	}

	[Fact]
	public void ResolveRequestTypeForPath_ExactMatch_ReturnsType()
	{
		// Arrange
		Dictionary<string, Type> map = new(StringComparer.OrdinalIgnoreCase)
		{
			["/api/users/{id}"] = typeof(TestRequest)
		};

		// Act
		Type? result = EndpointRequestTypeMapper.ResolveRequestTypeForPath("/api/users/{id}", map);

		// Assert
		result.ShouldBe(typeof(TestRequest));
	}

	[Fact]
	public void ResolveRequestTypeForPath_CaseInsensitiveMatch_ReturnsType()
	{
		// Arrange
		Dictionary<string, Type> map = new(StringComparer.OrdinalIgnoreCase)
		{
			["/API/USERS/{ID}"] = typeof(TestRequest)
		};

		// Act
		Type? result = EndpointRequestTypeMapper.ResolveRequestTypeForPath("/api/users/{id}", map);

		// Assert
		result.ShouldBe(typeof(TestRequest));
	}

	[Fact]
	public void ResolveRequestTypeForPath_EmptyMap_ReturnsNull()
	{
		// Arrange
		Dictionary<string, Type> map = new(StringComparer.OrdinalIgnoreCase);

		// Act
		Type? result = EndpointRequestTypeMapper.ResolveRequestTypeForPath("/api/users/{id}", map);

		// Assert
		result.ShouldBeNull();
	}

	[Fact]
	public void ResolveRequestTypeForPath_MultipleMatches_PrefersExactMatch()
	{
		// Arrange
		Dictionary<string, Type> map = new(StringComparer.OrdinalIgnoreCase)
		{
			["/api/v{version:apiVersion}/items/{id}"] = typeof(TestRequest),
			["/api/v1/items/{id}"] = typeof(AnotherRequest)
		};

		// Act
		Type? result = EndpointRequestTypeMapper.ResolveRequestTypeForPath("/api/v1/items/{id}", map);

		// Assert
		result.ShouldBe(typeof(AnotherRequest));
	}

	#endregion

	[Fact]
	public void GetParameterGroups_ResolvesByMethodAndSkipsAmbiguousVersionsWithoutOperationMetadata()
	{
		RoutePattern pattern = RoutePatternFactory.Parse("/items");
		using ServiceProvider services = new ServiceCollection()
			.AddSingleton<EndpointDataSource>(new SimpleEndpointDataSource([
				Route("GET", (TestRequest request) => request.Name),
				Route("GET", (AnotherRequest request) => request.Id),
				Route("POST", ([FromKeyedServices("blue")] TestRequest service) => service.Name),
				Route("PUT", ([Microsoft.AspNetCore.Mvc.FromServices] IServiceProvider services, AnotherRequest request) => request.Id)
			]))
			.BuildServiceProvider();
		OpenApiDocumentTransformerContext context = new()
		{
			DocumentName = "v1",
			ApplicationServices = services,
			DescriptionGroups = []
		};
		EndpointRequestTypeMapper.BuildEndpointToRequestTypeMapping(context)["POST"]["/items"].ShouldBe(typeof(void));
		OpenApiOperation get = new() { Parameters = [new OpenApiParameter { Name = "Name" }] };
		OpenApiOperation put = new() { Parameters = [new OpenApiParameter { Name = "Id" }] };
		OpenApiDocument document = new()
		{
			Paths = new OpenApiPaths
			{
				["/items"] = new OpenApiPathItem { Operations = new Dictionary<HttpMethod, OpenApiOperation> { [HttpMethod.Get] = get, [HttpMethod.Put] = put } }
			}
		};

		List<(IList<IOpenApiParameter> Parameters, Type? RequestType)> groups = EndpointRequestTypeMapper.GetParameterGroups(document, context).ToList();

		groups.Single(g => g.Parameters == get.Parameters).RequestType.ShouldBeNull();
		groups.Single(g => g.Parameters == put.Parameters).RequestType.ShouldBe(typeof(AnotherRequest));

		RouteEndpoint Route(string method, Delegate handler) => new(
			_ => Task.CompletedTask, pattern, order: 0,
			new EndpointMetadataCollection(handler.Method, new HttpMethodMetadata([method])), method);
	}

	#region Test Types

	class TestRequest { public string? Name { get; set; } }
	class AnotherRequest { public int Id { get; set; } }

	class SimpleEndpointDataSource : EndpointDataSource
	{
		public SimpleEndpointDataSource(IEnumerable<Endpoint> endpoints)
		{
			Endpoints = endpoints.ToList();
		}

		public override IReadOnlyList<Endpoint> Endpoints { get; }

		public override IChangeToken GetChangeToken()
		{
			return new CancellationChangeToken(new CancellationToken());
		}
	}

	#endregion
}
