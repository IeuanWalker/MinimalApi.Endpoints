using IeuanWalker.MinimalApi.Endpoints.Generator.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;

// Syntax and symbols are used only during extraction. Never retain this parser in incremental outputs.
sealed class EndpointConfigurationParser
{
	static readonly DiagnosticDescriptor noHttpVerbDescriptor = new(
		id: "MINAPI001",
		title: "No HTTP verb configured",
		messageFormat: "Type '{0}' has no HTTP verb configured in the Configure method. At least one HTTP verb (Get, Post, Put, Patch, Delete) must be specified.",
		category: "MinimalApiEndpoints",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor multipleHttpVerbsDescriptor = new(
		id: "MINAPI002",
		title: "Multiple HTTP verbs configured",
		messageFormat: "Multiple HTTP verbs are configured in the Configure method. Only one HTTP verb should be specified per endpoint. Remove this '{0}' call or the other conflicting HTTP verb calls.",
		category: "MinimalApiEndpoints",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor noMapGroupDescriptor = new(
		id: "MINAPI003",
		title: "No MapGroup configured",
		messageFormat: "Endpoint group '{0}' has no MapGroup configured in the Configure method. Exactly one MapGroup call must be specified.",
		category: "MinimalApiEndpoints",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor multipleMapGroupsDescriptor = new(
		id: "MINAPI004",
		title: "Multiple MapGroup calls configured",
		messageFormat: "Multiple MapGroup calls are configured in the Configure method. Only one MapGroup call should be specified per endpoint group. Remove this 'MapGroup' call or the other conflicting MapGroup calls.",
		category: "MinimalApiEndpoints",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor multipleGroupCallsDescriptor = new(
		id: "MINAPI005",
		title: "Multiple Group calls configured",
		messageFormat: "Multiple Group calls are configured in the Configure method. Only one Group call should be specified per endpoint. Remove this 'Group' call or the other conflicting Group calls.",
		category: "MinimalApiEndpoints",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor multipleRequestTypeMethodsDescriptor = new(
		id: "MINAPI010",
		title: "Multiple request type methods configured",
		messageFormat: "Multiple request type methods are configured in the Configure method. Only one request type method should be specified per endpoint. Remove this '{0}' call or the other conflicting request type method calls.",
		category: "Request type",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	static readonly DiagnosticDescriptor constantRequired = new(
		"MINAPI017", "Non-constant endpoint configuration",
		"'{0}' requires a compile-time constant string so the generator can emit the correct route or binding name",
		"MinimalApiEndpoints", DiagnosticSeverity.Error, true);

	readonly SemanticModel _model;
	readonly CancellationToken _ct;
	readonly MethodDeclarationSyntax? _configure;
	readonly List<InvocationExpressionSyntax> _verbs = [];
	readonly List<InvocationExpressionSyntax> _mappings = [];
	readonly List<InvocationExpressionSyntax> _groups = [];
	readonly List<InvocationExpressionSyntax> _bindings = [];

	public string? WithName { get; }
	public string? WithTags { get; }
	public bool DisableValidation { get; }
	public bool HasGroup => _groups.Count > 0;

	public EndpointConfigurationParser(TypeDeclarationSyntax declaration, SemanticModel model, CancellationToken ct = default)
	{
		this._ct = ct;
		_configure = declaration.Members.GetConfigureMethod(model);
		// The syntax provider visits declarations with a base list. Configure can live in a
		// different partial file, where constants and aliases need that file's semantic model.
		if (_configure is null && declaration.Modifiers.Any(SyntaxKind.PartialKeyword) &&
			model.GetDeclaredSymbol(declaration, ct) is INamedTypeSymbol type)
		{
			foreach (SyntaxReference part in type.DeclaringSyntaxReferences)
			{
				if (part.GetSyntax(ct) is TypeDeclarationSyntax { BaseList: null } other)
				{
					SemanticModel otherModel = model.Compilation.GetSemanticModel(other.SyntaxTree);
					if (other.Members.GetConfigureMethod(otherModel) is { } method)
					{
						_configure = method;
						model = otherModel;
						break;
					}
				}
			}
		}

		this._model = model;
		if (_configure is null)
		{
			return;
		}

		foreach (InvocationExpressionSyntax call in _configure.DescendantNodes().OfType<InvocationExpressionSyntax>())
		{
			if (call.Expression is not MemberAccessExpressionSyntax member)
			{
				continue;
			}

			string name = member.Name.Identifier.ValueText;
			switch (name)
			{
				case "Get" or "Post" or "Put" or "Patch" or "Delete" when IsMarker(call, "MapEndpointExtensions"):
					_verbs.Add(call);
					break;
				case "MapGroup" when IsAspNetCall(call):
					_mappings.Add(call);
					break;
				case "Group" when IsMarker(call, "EndpointGroupExtensions"):
					_groups.Add(call);
					break;
				case "RequestFromBody" or "RequestFromHeader" or "RequestFromQuery" or "RequestFromForm" or
					"RequestFromRoute" or "RequestAsParameters" when IsMarker(call, "RequestBindingTypeExtensions"):
					_bindings.Add(call);
					break;
				case "DisableValidation" when IsAspNetCall(call):
					DisableValidation = true;
					break;
				case "WithName" when IsAspNetCall(call):
					WithName ??= ReadString(call);
					break;
				case "WithTags" when IsAspNetCall(call):
					WithTags ??= ReadString(call);
					break;
			}
		}
	}

	// Ignore unrelated methods with the same names. Allow incomplete syntax while editing.
	bool IsMarker(InvocationExpressionSyntax call, string owner)
	{
		if (_model.GetSymbolInfo(call, _ct).Symbol is not IMethodSymbol method)
		{
			return true;
		}

		INamedTypeSymbol type = (method.ReducedFrom ?? method).ContainingType;
		while (type.ContainingType is { } parent)
		{
			type = parent;
		}

		return type.Name == owner && type.ContainingNamespace.ToDisplayString() == "IeuanWalker.MinimalApi.Endpoints";
	}

	bool IsAspNetCall(InvocationExpressionSyntax call) =>
		_model.GetSymbolInfo(call, _ct).Symbol is not IMethodSymbol method ||
		method.ContainingAssembly.Name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal);

	public (HttpVerb verb, string pattern)? GetVerbAndPattern(string typeName, List<DiagnosticInfo> diagnostics)
	{
		if (_configure is null)
		{
			return null;
		}

		if (_verbs.Count == 0)
		{
			Report(diagnostics, noHttpVerbDescriptor, _configure.Identifier.GetLocation(), typeName);
			return null;
		}

		if (ReportDuplicates(_verbs, multipleHttpVerbsDescriptor, diagnostics))
		{
			return null;
		}

		InvocationExpressionSyntax call = _verbs[0];
		HttpVerb verb = MethodName(call) switch
		{
			"Get" => HttpVerb.Get,
			"Post" => HttpVerb.Post,
			"Put" => HttpVerb.Put,
			"Patch" => HttpVerb.Patch,
			"Delete" => HttpVerb.Delete,
			_ => throw new InvalidOperationException()
		};
		string? pattern = ReadString(call, diagnostics);
		return diagnostics.Count > 0 ? null : (verb, pattern ?? string.Empty);
	}

	public string? GetPatternFromEndpointGroup(string typeName, List<DiagnosticInfo> diagnostics)
	{
		if (_configure is null)
		{
			return null;
		}

		if (_mappings.Count == 0)
		{
			Report(diagnostics, noMapGroupDescriptor, _configure.Identifier.GetLocation(), typeName);
			return null;
		}

		return ReportDuplicates(_mappings, multipleMapGroupsDescriptor, diagnostics)
			? null : ReadString(_mappings[0], diagnostics);
	}

	public string? GetGroup(INamedTypeSymbol? groupInterface, List<DiagnosticInfo> diagnostics)
	{
		if (groupInterface is null || _groups.Count == 0 || ReportDuplicates(_groups, multipleGroupCallsDescriptor, diagnostics))
		{
			return null;
		}

		// Keep the group identity even if its Configure method is invalid. The host resolves
		// all groups after merging manifests and rejects missing groups before generating routes.
		if (_groups[0].Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax generic } &&
			generic.TypeArgumentList.Arguments.Count == 1 &&
			_model.GetTypeInfo(generic.TypeArgumentList.Arguments[0], _ct).Type is INamedTypeSymbol group &&
			group.AllInterfaces.Contains(groupInterface, SymbolEqualityComparer.Default))
		{
			return group.ToDisplayString();
		}

		return null;
	}

	public (RequestBindingTypeEnum requestType, string? name)? GetRequestTypeAndName(List<DiagnosticInfo> diagnostics)
	{
		if (_bindings.Count == 0 || ReportDuplicates(_bindings, multipleRequestTypeMethodsDescriptor, diagnostics))
		{
			return null;
		}

		InvocationExpressionSyntax call = _bindings[0];
		RequestBindingTypeEnum binding = MethodName(call) switch
		{
			"RequestFromBody" => RequestBindingTypeEnum.FromBody,
			"RequestFromQuery" => RequestBindingTypeEnum.FromQuery,
			"RequestFromRoute" => RequestBindingTypeEnum.FromRoute,
			"RequestFromHeader" => RequestBindingTypeEnum.FromHeader,
			"RequestFromForm" => RequestBindingTypeEnum.FromForm,
			"RequestAsParameters" => RequestBindingTypeEnum.AsParameters,
			_ => throw new InvalidOperationException()
		};

		return (binding, ReadString(call, diagnostics));
	}

	string? ReadString(InvocationExpressionSyntax call, List<DiagnosticInfo>? diagnostics = null)
	{
		if (call.ArgumentList.Arguments.Count == 0)
		{
			return null;
		}

		ExpressionSyntax expression = call.ArgumentList.Arguments[0].Expression;
		if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
		{
			return literal.Token.ValueText;
		}

		Optional<object?> constant = _model.GetConstantValue(expression, _ct);
		if (constant.HasValue)
		{
			return constant.Value as string;
		}

		// String.Empty is a static readonly field, not a const.
		if (_model.GetSymbolInfo(expression, _ct).Symbol is IFieldSymbol { Name: "Empty", ContainingType.SpecialType: SpecialType.System_String })
		{
			return string.Empty;
		}

		if (diagnostics is not null)
		{
			Report(diagnostics, constantRequired, expression.GetLocation(), MethodName(call));
		}

		return null;
	}

	static string MethodName(InvocationExpressionSyntax call) => ((MemberAccessExpressionSyntax)call.Expression).Name.Identifier.ValueText;

	static bool ReportDuplicates(List<InvocationExpressionSyntax> calls, DiagnosticDescriptor descriptor, List<DiagnosticInfo> diagnostics)
	{
		if (calls.Count <= 1)
		{
			return false;
		}

		foreach (InvocationExpressionSyntax call in calls)
		{
			Report(diagnostics, descriptor, call.GetLocation(), MethodName(call));
		}
		return true;
	}

	static void Report(List<DiagnosticInfo> diagnostics, DiagnosticDescriptor descriptor, Location location, params object[] args) =>
		diagnostics.Add(new DiagnosticInfo(descriptor.Id, descriptor.Title.ToString(), descriptor.MessageFormat.ToString(),
			descriptor.Category, descriptor.DefaultSeverity, CachableLocation.FromLocation(location), args));
}
