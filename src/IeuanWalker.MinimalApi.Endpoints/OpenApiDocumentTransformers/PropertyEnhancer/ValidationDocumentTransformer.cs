using IeuanWalker.MinimalApi.Endpoints.Extensions;
using IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers.PropertyEnhancer.Core;
using IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers.PropertyEnhancer.Validation;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using ValidationRule = IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers.PropertyEnhancer.Validation.ValidationRule;

namespace IeuanWalker.MinimalApi.Endpoints.OpenApiDocumentTransformers.RequestPropertyEnhancer;

/// <summary>
/// OpenAPI document transformer that applies validation rules from both WithValidation and FluentValidation to schemas.
/// <para>
/// This transformer runs in the following steps:
/// <list type="number">
///   <item>Auto-discover FluentValidation rules (if enabled)</item>
///   <item>Auto-discover DataAnnotations validation rules (if enabled)</item>
///   <item>Discover manual validation rules from .WithValidationRules&lt;T&gt;()</item>
///   <item>Apply collected rules to OpenAPI schemas (request bodies)</item>
///   <item>Apply collected rules to query/path parameters</item>
/// </list>
/// </para>
/// </summary>
sealed partial class ValidationDocumentTransformer : IOpenApiDocumentTransformer
{
	/// <summary>
	/// Gets or sets whether to auto-document FluentValidation rules. Default is true.
	/// </summary>
	public bool AutoDocumentFluentValidation { get; set; } = true;

	/// <summary>
	/// Gets or sets whether to auto-document DataAnnotation validation rules. Default is true.
	/// </summary>
	public bool AutoDocumentDataAnnotationValidation { get; set; } = true;

	/// <summary>
	/// Gets or sets whether to append validation rules to property descriptions in OpenAPI documentation. Default is true.
	/// </summary>
	public bool AppendRulesToPropertyDescription { get; set; } = true;

	/// <inheritdoc />
	public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
	{
		Dictionary<Type, (List<ValidationRule>, bool appendRulesToPropertyDescription)> allValidationRules = [];

		if (AutoDocumentFluentValidation)
		{
			DiscoverFluentValidationRules(context, allValidationRules);
		}

		if (AutoDocumentDataAnnotationValidation)
		{
			DiscoverDataAnnotationValidationRules(context, allValidationRules);
		}

		DiscoverManualValidationRules(context, allValidationRules);

		foreach (KeyValuePair<Type, (List<ValidationRule> rules, bool appendRulesToPropertyDescription)> kvp in allValidationRules)
		{
			Type requestType = kvp.Key;
			List<ValidationRule> rules = kvp.Value.rules;
			bool typeAppendRulesToPropertyDescription = kvp.Value.appendRulesToPropertyDescription;

			ApplyValidationToSchemas(document, requestType, rules, typeAppendRulesToPropertyDescription, AppendRulesToPropertyDescription);
		}

		ApplyValidationToParameters(document, context, allValidationRules, AppendRulesToPropertyDescription);

		return Task.CompletedTask;
	}

	static void ApplyValidationToSchemas(OpenApiDocument document, Type requestType, List<ValidationRule> rules, bool typeAppendRulesToPropertyDescription, bool appendRulesToPropertyDescription)
	{
		string schemaName = requestType.FullName ?? requestType.Name;

		if (document.Components?.Schemas is null || !document.Components.Schemas.TryGetValue(schemaName, out IOpenApiSchema? schemaInterface))
		{
			return;
		}

		if (!OpenApiSchemaHelper.TryAsOpenApiSchema(schemaInterface, out OpenApiSchema? schema) || schema?.Properties is null)
		{
			return;
		}

		List<ValidationRule> topLevelRules = [];
		Dictionary<string, List<ValidationRule>> nestedRulesBySchema = [];

		foreach (ValidationRule rule in rules)
		{
			if (rule.PropertyName.Contains('.') || rule.PropertyName.Contains("[*]"))
			{
				(string targetSchemaPath, string nestedPropertyName) = ExtractNestedPath(rule.PropertyName);

				if (!nestedRulesBySchema.TryGetValue(targetSchemaPath, out List<ValidationRule>? value))
				{
					value = [];
					nestedRulesBySchema[targetSchemaPath] = value;
				}

				ValidationRule nestedRule = rule with { PropertyName = nestedPropertyName };
				value.Add(nestedRule);
			}
			else
			{
				topLevelRules.Add(rule);
			}
		}

		ApplyValidationToProperties(schema, topLevelRules, typeAppendRulesToPropertyDescription, appendRulesToPropertyDescription, document);

		foreach (KeyValuePair<string, List<ValidationRule>> nestedRules in nestedRulesBySchema)
		{
			ApplyNestedValidation(document, schema, nestedRules.Key, nestedRules.Value, typeAppendRulesToPropertyDescription, appendRulesToPropertyDescription);
		}
	}

	static (string schemaPath, string propertyName) ExtractNestedPath(string fullPath)
	{
		int lastDot = fullPath.LastIndexOf('.');
		if (lastDot == -1)
		{
			return (string.Empty, fullPath);
		}

		string schemaPath = fullPath[..lastDot];
		string propertyName = fullPath[(lastDot + 1)..];

		return (schemaPath, propertyName);
	}

	static void ApplyNestedValidation(
		OpenApiDocument document,
		OpenApiSchema parentSchema,
		string nestedPath,
		List<ValidationRule> rules,
		bool typeAppendRulesToPropertyDescription,
		bool appendRulesToPropertyDescription)
	{
		string[] pathParts = nestedPath.Split('.');
		IOpenApiSchema? currentSchemaInterface = parentSchema;

		foreach (string part in pathParts)
		{
			if (!OpenApiSchemaHelper.TryAsOpenApiSchema(currentSchemaInterface, out OpenApiSchema? currentSchema) ||
				currentSchema?.Properties is null)
			{
				return;
			}

			bool isArray = part.EndsWith("[*]");
			string propertyName = isArray ? part[..^3] : part;
			string propertyKey = propertyName.ToCamelCase();

			if (!currentSchema.Properties.TryGetValue(propertyKey, out IOpenApiSchema? propertySchema))
			{
				return;
			}

			if (isArray)
			{
				if (propertySchema is OpenApiSchema arraySchema && arraySchema.Items is not null)
				{
					currentSchemaInterface = arraySchema.Items;
				}
				else if (propertySchema is OpenApiSchema oneOfSchema && oneOfSchema.OneOf?.Count > 0)
				{
					IOpenApiSchema? arraySchemaInOneOf = oneOfSchema.OneOf
						.OfType<OpenApiSchema>()
						.FirstOrDefault(s => s.Type == JsonSchemaType.Array && s.Items is not null);

					if (arraySchemaInOneOf is OpenApiSchema foundArraySchema)
					{
						currentSchemaInterface = foundArraySchema.Items;
					}
					else
					{
						return;
					}
				}
				else
				{
					return;
				}
			}
			else
			{
				currentSchemaInterface = propertySchema;
			}
		}

		if (currentSchemaInterface is null)
		{
			return;
		}

		OpenApiSchema? targetSchema = ResolveSchemaReference(currentSchemaInterface, document);

		if (targetSchema is not null)
		{
			ApplyValidationToProperties(targetSchema, rules, typeAppendRulesToPropertyDescription, appendRulesToPropertyDescription, document);
		}
	}

	static OpenApiSchema? ResolveSchemaReference(IOpenApiSchema schemaInterface, OpenApiDocument document)
	{
		if (schemaInterface is OpenApiSchemaReference schemaRef)
		{
			string refId = schemaRef.Reference?.Id ?? string.Empty;
			if (document.Components?.Schemas is not null &&
				document.Components.Schemas.TryGetValue(refId, out IOpenApiSchema? referencedSchemaInterface) &&
				referencedSchemaInterface is OpenApiSchema referencedSchema)
			{
				return referencedSchema;
			}
			return null;
		}

		if (OpenApiSchemaHelper.TryAsOpenApiSchema(schemaInterface, out OpenApiSchema? schema) && schema?.AllOf?.Count > 0)
		{
			foreach (IOpenApiSchema allOfSchema in schema.AllOf)
			{
				OpenApiSchema? resolved = ResolveSchemaReference(allOfSchema, document);
				if (resolved is not null)
				{
					return resolved;
				}
			}
		}

		return schemaInterface as OpenApiSchema;
	}

	static void ApplyValidationToProperties(
		OpenApiSchema schema,
		List<ValidationRule> rules,
		bool typeAppendRulesToPropertyDescription,
		bool appendRulesToPropertyDescription,
		OpenApiDocument document)
	{
		if (schema.Properties is null)
		{
			return;
		}

		IEnumerable<IGrouping<string, ValidationRule>> rulesByProperty = rules.GroupBy(r => r.PropertyName);

		List<string> requiredProperties = [];

		foreach (IGrouping<string, ValidationRule> propertyRules in rulesByProperty)
		{
			string propertyKey = propertyRules.Key.ToCamelCase();

			bool hasRequiredRule = propertyRules.Any(r => r is RequiredRule);
			if (hasRequiredRule)
			{
				requiredProperties.Add(propertyKey);
			}

			if (schema.Properties.TryGetValue(propertyKey, out IOpenApiSchema? propertySchemaInterface))
			{
				if (OpenApiSchemaHelper.IsEnumSchemaReference(propertySchemaInterface, document) ||
					OpenApiSchemaHelper.IsInlineEnumSchema(propertySchemaInterface))
				{
					continue;
				}

				schema.Properties[propertyKey] = CreateInlineSchemaWithAllValidation(propertySchemaInterface, [.. propertyRules], typeAppendRulesToPropertyDescription, appendRulesToPropertyDescription, document);
			}
		}

		if (requiredProperties.Count > 0)
		{
			HashSet<string> allRequired = schema.Required is not null ? [.. schema.Required] : [];

			foreach (string prop in requiredProperties)
			{
				allRequired.Add(prop);
			}

			schema.Required = allRequired;
		}
	}

	static void ApplyValidationToParameters(
		OpenApiDocument document,
		OpenApiDocumentTransformerContext context,
		Dictionary<Type, (List<ValidationRule> rules, bool appendRulesToPropertyDescription)> allValidationRules,
		bool appendRulesToPropertyDescription)
	{
		if (allValidationRules.Count == 0)
		{
			return;
		}

		Dictionary<Type, ILookup<string, ValidationRule>> rulesByType = [];
		foreach ((IList<IOpenApiParameter> parameters, Type? requestType) in EndpointRequestTypeMapper.GetParameterGroups(document, context))
		{
			if (requestType is null || !allValidationRules.TryGetValue(requestType, out (List<ValidationRule> rules, bool appendRulesToPropertyDescription) validationInfo) || validationInfo.rules.Count == 0)
			{
				continue;
			}

			if (!rulesByType.TryGetValue(requestType, out ILookup<string, ValidationRule>? rulesByProperty))
			{
				rulesByProperty = validationInfo.rules.ToLookup(r => r.PropertyName, StringComparer.OrdinalIgnoreCase);
				rulesByType.Add(requestType, rulesByProperty);
			}

			foreach (OpenApiParameter parameter in parameters.OfType<OpenApiParameter>())
			{
				if (string.IsNullOrEmpty(parameter.Name) || !rulesByProperty.Contains(parameter.Name))
				{
					continue;
				}

				IEnumerable<ValidationRule> propertyRules = rulesByProperty[parameter.Name];
				if (propertyRules.Any(r => r is RequiredRule))
				{
					parameter.Required = true;
				}

				if (parameter.Schema is not null && !OpenApiSchemaHelper.IsEnumSchemaReference(parameter.Schema, document) &&
					!OpenApiSchemaHelper.IsInlineEnumSchema(parameter.Schema))
				{
					parameter.Schema = CreateInlineSchemaWithAllValidation(parameter.Schema, [.. propertyRules],
						validationInfo.appendRulesToPropertyDescription, appendRulesToPropertyDescription, document);
				}
			}
		}
	}
}
