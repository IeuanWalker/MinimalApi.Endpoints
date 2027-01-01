using IeuanWalker.MinimalApi.Endpoints.Generator.Extensions;
using Microsoft.CodeAnalysis.CSharp;

namespace IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;

static class EndpointGeneratorHelpers
{
	internal static void ToEndpoint(this IndentedTextBuilder builder, EndpointInfo endpoint, int routeNumber, ICollection<string> validatedModels, (EndpointGroupInfo groupInfo, string groupName)? group)
	{
		string routePattern = CombineRoutePatterns(group?.groupInfo.Pattern, endpoint.RoutePattern);
		string prefix = WithNameHelpers.GenerateNamePrefix(endpoint.HttpVerb, routePattern).ToLowerFirstLetter();
		string variableName = $"{prefix}_{routeNumber}";

		builder.AppendLine($"// {endpoint.HttpVerb.ToString().ToUpper()}: {SymbolDisplay.FormatLiteral(routePattern, false)}");

		builder.AppendLine($"RouteHandlerBuilder {variableName} = {group?.groupName ?? "app"}");
		builder.IncreaseIndent();
		builder.AppendLine($".{endpoint.HttpVerb.ToMap()}({SymbolDisplay.FormatLiteral(endpoint.RoutePattern, true)}, static (");

		builder.IncreaseIndent();

		if (endpoint.RequestType is not null)
		{
			builder.AppendLine($"{endpoint.GetBindingType()}global::{endpoint.RequestType} request,");
		}
		string instance = "endpoint";
		if (endpoint.Dependencies.IsDefault)
		{
			builder.AppendLine($"[FromServices] global::{endpoint.TypeName} endpoint,");
		}
		else
		{
			string[] arguments = new string[endpoint.Dependencies.Length];
			if (arguments.Length > 0)
			{
				builder.AppendLine("#nullable enable annotations");
			}
			for (int i = 0; i < arguments.Length; i++)
			{
				arguments[i] = $"dependency{i}";
				builder.AppendLine($"{endpoint.Dependencies[i]} {arguments[i]},");
			}
			if (arguments.Length > 0)
			{
				builder.AppendLine("#nullable disable annotations");
			}
			instance = $"new global::{endpoint.TypeName}({string.Join(", ", arguments)})";
		}
		builder.Append($"CancellationToken ct) => {instance}.Handle({(endpoint.RequestType is not null ? "request, " : string.Empty)}ct))");

		builder.DecreaseIndent();

		if (endpoint.WithTags is null && group?.groupInfo.WithTags is null)
		{
			builder.GenerateAndAddTags(routePattern);
		}

		if (endpoint.WithName is null && group?.groupInfo.WithName is null)
		{
			builder.AppendLine();
			builder.Append($".WithName(\"{WithNameHelpers.GenerateWithName(prefix, endpoint.TypeName)}\")");
		}

		bool addDefaultSuccessResponse = false;
		if (endpoint.RequestType is not null && !endpoint.DisableValidation && validatedModels.Contains(endpoint.RequestType))
		{
			builder.AppendLine();
			builder.AppendLine(".DisableValidation()");
			builder.AppendLine($".AddEndpointFilter<FluentValidationFilter<global::{endpoint.RequestType}>>()");
			builder.Append(".ProducesValidationProblem()");
			addDefaultSuccessResponse = endpoint.ResponseType is null;
		}

		builder.AppendLine(";");
		builder.DecreaseIndent();
		builder.AppendEmptyLine();

		// Configure the endpoint
		builder.AppendLine($"global::{endpoint.TypeName}.Configure({variableName});");
		if (endpoint.ResponseIsNullable)
		{
			builder.AppendLine($"global::IeuanWalker.MinimalApi.Endpoints.OpenApiExtensions.WithNullableResponse({variableName});");
		}
		if (addDefaultSuccessResponse)
		{
			builder.AppendLine($"global::IeuanWalker.MinimalApi.Endpoints.OpenApiExtensions.WithDefaultSuccessResponse({variableName});");
		}
	}

	static string CombineRoutePatterns(string? groupPattern, string endpointPattern)
	{
		if (string.IsNullOrEmpty(groupPattern))
		{
			return endpointPattern;
		}

		if (string.IsNullOrEmpty(endpointPattern))
		{
			return groupPattern!;
		}

		return $"{groupPattern!.TrimEnd('/')}/{endpointPattern.TrimStart('/')}";
	}

	static string GetBindingType(this EndpointInfo endpoint)
	{
		if (endpoint.RequestType is null)
		{
			return string.Empty;
		}

		if (endpoint.RequestBindingType is null)
		{
			return string.Empty;
		}


		return $"[{endpoint.RequestBindingType.Value.requestType.ConvertFromRequestBindingType()}{(endpoint.RequestBindingType.Value.name is not null ? $"(Name = {SymbolDisplay.FormatLiteral(endpoint.RequestBindingType.Value.name, true)})" : string.Empty)}] ";
	}
}
