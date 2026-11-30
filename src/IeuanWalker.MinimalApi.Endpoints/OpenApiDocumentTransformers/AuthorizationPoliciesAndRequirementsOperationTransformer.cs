using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers;

sealed class AuthorizationPoliciesAndRequirementsOperationTransformer : IOpenApiOperationTransformer
{
	public async Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
	{
		IList<object>? endpointMetadata = context.Description.ActionDescriptor?.EndpointMetadata;
		if (endpointMetadata is null || endpointMetadata.OfType<IAllowAnonymous>().Any())
		{
			return;
		}

		cancellationToken.ThrowIfCancellationRequested();

		IAuthorizationPolicyProvider? policyProvider = context.ApplicationServices.GetService<IAuthorizationPolicyProvider>();
		if (policyProvider is null)
		{
			return;
		}

		AuthorizationPolicy? policy = await ResolvePolicyAsync(endpointMetadata, policyProvider).ConfigureAwait(false);
		if (policy is null)
		{
			return;
		}

		StringBuilder authDescription = new("**Authorization Requirements:**");

		if (policy.AuthenticationSchemes.Count > 0)
		{
			authDescription.AppendLine();
			authDescription.Append("- Authentication schemes: ");
			authDescription.Append(string.Join(", ", policy.AuthenticationSchemes.Select(scheme => $"`{scheme}`")));
		}

		foreach (IAuthorizationRequirement requirement in policy.Requirements)
		{
			authDescription.AppendLine();
			authDescription.Append("- ");
			authDescription.Append(FormatRequirement(requirement));
		}

		string authText = authDescription.ToString();
		operation.Description = string.IsNullOrEmpty(operation.Description)
			? authText
			: $"{operation.Description}\n\n{authText}";
	}

	static async Task<AuthorizationPolicy?> ResolvePolicyAsync(
		IEnumerable<object> endpointMetadata,
		IAuthorizationPolicyProvider policyProvider)
	{
		// Keep this in step with AuthorizationMiddleware in ASP.NET Core 10. The middleware first
		// combines IAuthorizeData and explicit policy instances, which also selects named, default,
		// or fallback policies as appropriate.
		IReadOnlyList<IAuthorizeData> authorizeData = [.. endpointMetadata.OfType<IAuthorizeData>()];
		IReadOnlyList<AuthorizationPolicy> policies = [.. endpointMetadata.OfType<AuthorizationPolicy>()];
		AuthorizationPolicy? policy = await AuthorizationPolicy
			.CombineAsync(policyProvider, authorizeData, policies)
			.ConfigureAwait(false);

		// Minimal API endpoint routing adds requirements supplied directly as metadata after policy
		// selection. These requirements don't select the default policy by themselves.
		IReadOnlyList<IAuthorizationRequirement> metadataRequirements = [.. endpointMetadata
			.OfType<IAuthorizationRequirementData>()
			.SelectMany(requirementData => requirementData.GetRequirements())];

		if (metadataRequirements.Count == 0)
		{
			return policy;
		}

		AuthorizationPolicy requirementsPolicy = new AuthorizationPolicyBuilder()
			.AddRequirements([.. metadataRequirements])
			.Build();

		return policy is null
			? requirementsPolicy
			: AuthorizationPolicy.Combine(policy, requirementsPolicy);
	}

	static string FormatRequirement(IAuthorizationRequirement requirement)
	{
		string requirementText = requirement.ToString() ?? requirement.GetType().Name;
		string typePrefix = $"{requirement.GetType().Name}:";

		return requirementText.StartsWith(typePrefix, StringComparison.Ordinal)
			? requirementText[typePrefix.Length..].TrimStart()
			: requirementText;
	}
}
