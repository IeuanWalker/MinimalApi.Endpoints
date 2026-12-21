using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;


namespace IeuanWalker.MinimalApi.Endpoints.Generator.Extensions;

static class SourceGeneratorExtensions
{
	internal static TypeDeclarationSyntax? ToTypeDeclarationSyntax(this INamedTypeSymbol symbol, ImmutableArray<TypeDeclarationSyntax?> allTypeDeclarations, Compilation compilation)
	{
		foreach (TypeDeclarationSyntax? typeDeclaration in allTypeDeclarations)
		{
			if (typeDeclaration is null)
			{
				continue;
			}

			SemanticModel semanticModel = compilation.GetSemanticModel(typeDeclaration.SyntaxTree);
			INamedTypeSymbol? declaredSymbol = semanticModel.GetDeclaredSymbol(typeDeclaration);

			if (declaredSymbol is not null && SymbolEqualityComparer.Default.Equals(declaredSymbol, symbol))
			{
				return typeDeclaration;
			}
		}

		return null;
	}

	internal static MethodDeclarationSyntax? GetConfigureMethod(this SyntaxList<MemberDeclarationSyntax> members, SemanticModel? model = null)
	{
		return members
			.OfType<MethodDeclarationSyntax>()
			.FirstOrDefault(m => m.Identifier.ValueText == "Configure"
				&& m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
				&& HasRouteHandlerBuilderParameter(m));

		bool HasRouteHandlerBuilderParameter(MethodDeclarationSyntax method)
		{
			// Check if method has exactly one parameter of type RouteHandlerBuilder
			if (method.ParameterList.Parameters.Count != 1)
			{
				return false;
			}

			ParameterSyntax parameter = method.ParameterList.Parameters[0];

			// Resolve aliases before falling back to the syntax of incomplete declarations.
			if (model is not null && parameter.Type is not null &&
				model.GetTypeInfo(parameter.Type).Type is { TypeKind: not TypeKind.Error } type)
			{
				return type.Name is "RouteHandlerBuilder" or "WebApplication";
			}

			return parameter.Type switch
			{
				IdentifierNameSyntax identifierName => identifierName.Identifier.ValueText is "RouteHandlerBuilder" or "WebApplication",
				QualifiedNameSyntax qualifiedName => qualifiedName.Right.Identifier.ValueText is "RouteHandlerBuilder" or "WebApplication",
				_ => false
			};
		}
	}


}
