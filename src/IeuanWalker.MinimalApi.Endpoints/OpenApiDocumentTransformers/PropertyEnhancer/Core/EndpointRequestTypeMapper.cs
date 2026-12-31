using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi;

namespace IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers.PropertyEnhancer.Core;

static class EndpointRequestTypeMapper
{
	const string requestTypeKey = "IeuanWalker.MinimalApi.Endpoints.RequestType";

	// API Explorer has already selected the correct handler for this verb and API version.
	// Metadata is shared with the document transformers and isn't serialized into the contract.
	public static Task CaptureRequestType(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
	{
		if (operation.Parameters is { Count: > 0 } &&
			context.Description.ActionDescriptor?.EndpointMetadata?.OfType<MethodInfo>().FirstOrDefault() is { } handler)
		{
			operation.Metadata ??= new Dictionary<string, object>();
			// A handler without a request must not inherit the model from another version.
			operation.Metadata[requestTypeKey] = GetRequestType(handler);
		}

		return Task.CompletedTask;
	}

	public static IEnumerable<(IList<IOpenApiParameter> Parameters, Type? RequestType)> GetParameterGroups(
		OpenApiDocument document, OpenApiDocumentTransformerContext context)
	{
		if (document.Paths is null)
		{
			yield break;
		}

		Dictionary<string, Dictionary<string, Type>>? fallback = null;
		foreach ((string path, IOpenApiPathItem item) in document.Paths)
		{
			if (item is not OpenApiPathItem { Operations: { } operations })
			{
				continue;
			}

			foreach ((HttpMethod method, OpenApiOperation operation) in operations)
			{
				if (operation.Parameters is not { Count: > 0 } parameters)
				{
					continue;
				}

				Type? requestType;
				if (operation.Metadata?.TryGetValue(requestTypeKey, out object? model) == true)
				{
					requestType = model as Type;
				}
				else
				{
					// Operations supplied by other document transformers can lack API Explorer metadata.
					fallback ??= BuildEndpointToRequestTypeMapping(context);
					requestType = ResolveRequestTypeForPath(path, fallback.GetValueOrDefault(method.Method))
						?? ResolveRequestTypeForPath(path, fallback.GetValueOrDefault(string.Empty));
				}

				yield return (parameters, requestType == typeof(void) ? null : requestType);
			}
		}
	}

	static Type GetRequestType(MethodInfo handler)
	{
		foreach (ParameterInfo parameter in handler.GetParameters())
		{
			Type type = parameter.ParameterType;
			if (!type.IsPrimitive && type != typeof(string) && type != typeof(CancellationToken) &&
				type != typeof(HttpContext) && !parameter.IsDefined(typeof(IFromServiceMetadata), false))
			{
				return type;
			}
		}

		return typeof(void);
	}

	internal static Dictionary<string, Dictionary<string, Type>> BuildEndpointToRequestTypeMapping(OpenApiDocumentTransformerContext context)
	{
		Dictionary<string, Dictionary<string, Type>> mapping = new(StringComparer.OrdinalIgnoreCase);
		if (context.ApplicationServices.GetService(typeof(EndpointDataSource)) is not EndpointDataSource source)
		{
			return mapping;
		}

		foreach (Endpoint endpoint in source.Endpoints)
		{
			if (endpoint is not RouteEndpoint route || string.IsNullOrEmpty(route.RoutePattern.RawText) ||
				route.Metadata.GetMetadata<MethodInfo>() is not { } handler)
			{
				continue;
			}

			Type requestType = GetRequestType(handler);
			IReadOnlyList<string>? methods = route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
			foreach (string method in methods is { Count: > 0 } ? methods : [string.Empty])
			{
				if (!mapping.TryGetValue(method, out Dictionary<string, Type>? routes))
				{
					routes = new(StringComparer.OrdinalIgnoreCase);
					mapping.Add(method, routes);
				}

				// Without the operation's metadata there is no safe way to choose between versions.
				string path = route.RoutePattern.RawText;
				if (!routes.TryAdd(path, requestType) && routes[path] != requestType)
				{
					routes[path] = typeof(void);
				}
			}
		}

		return mapping;
	}

	internal static Type? ResolveRequestTypeForPath(string path, Dictionary<string, Type>? routes)
	{
		if (routes is null || routes.Count == 0)
		{
			return null;
		}

		if (routes.TryGetValue(path, out Type? exact))
		{
			return exact;
		}

		Type? match = null;
		foreach ((string pattern, Type type) in routes)
		{
			if (OpenApiPathMatcher.PathsMatch(path, pattern))
			{
				if (match is not null && match != type)
				{
					return typeof(void);
				}
				match = type;
			}
		}

		return match;
	}
}
