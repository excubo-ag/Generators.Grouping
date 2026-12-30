using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;

namespace Excubo.Generators.Grouping
{
    [Generator]
    public partial class GroupingGenerator : IIncrementalGenerator
    {
        private const string GroupAttributeMetadataName = "Excubo.Generators.Grouping.GroupAttribute";

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(static postInitContext =>
            {
                postInitContext.AddCode("GroupAttribute", AttributeText);
            });

            var methodEntries = context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    fullyQualifiedMetadataName: GroupAttributeMetadataName,
                    predicate: static (syntaxNode, _) => syntaxNode is MethodDeclarationSyntax,
                    transform: static (ctx, ct) => TransformMethod(ctx, ct))
                .Where(static m => m is not null)
                .Select(static (m, _) => m!.Value);

            var groupedMethods = methodEntries.SelectMany(static (entry, _) => entry.Methods.AsImmutableArray());
            context.RegisterSourceOutput(groupedMethods, static (spc, method) =>
            {
                spc.AddCode(method.HintName, ProcessMethod(method));
            });

            var distinctGroups = methodEntries
                .Select(static (entry, _) => entry.Groups)
                .Collect()
                .SelectMany(static (allGroups, _) => allGroups
                    .SelectMany(static g => g)
                    .Distinct()
                    .ToImmutableArray());

            context.RegisterSourceOutput(distinctGroups, static (spc, group) =>
            {
                spc.AddCode(group.HintName, ProcessGroup(group));
            });
        }

        private static MethodGroupingResult? TransformMethod(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            if (ctx.TargetSymbol is not IMethodSymbol methodSymbol || ctx.TargetNode is not MethodDeclarationSyntax declaration)
            {
                return null;
            }

            var containingClass = methodSymbol.ContainingType;
            if (containingClass is null)
            {
                return null;
            }

            var methodSyntaxRef = methodSymbol.DeclaringSyntaxReferences.FirstOrDefault();
            var methodSyntax = methodSyntaxRef is not null ? methodSyntaxRef.GetSyntax(ct) : declaration;
            var commentsOnMethod = string.Join(
                "",
                methodSyntax.GetLeadingTrivia()
                    .Where(static t => IsCommentOrWhitespaceKind(t))
                    .Select(static t => t.ToFullString()));

            var returnType = methodSymbol.ReturnType.ToDisplayString();
            var typeParameters = FormatTypeParameters(methodSymbol.TypeArguments);
            var constraints = declaration.ConstraintClauses.ToFullString();
            constraints = string.IsNullOrEmpty(constraints) ? constraints : " " + constraints.Trim(' ');
            var parameters = string.Join(", ", methodSymbol.Parameters.Select(static p => (p.IsParams ? "params " : "") + p.Type.ToDisplayString() + " " + p.Name));
            var arguments = string.Join(", ", methodSymbol.Parameters.Select(static p => p.Name));
            var methodDisplayString = methodSymbol.ToDisplayString();

            var methods = new List<GroupedMethod>();
            var groups = new List<GroupModel>();

            foreach (var attribute in ctx.Attributes)
            {
                ct.ThrowIfCancellationRequested();

                if (!TryGetGroupArguments(attribute, ctx.SemanticModel, ct, out var groupType, out var newName))
                {
                    continue;
                }

                var groupOuterTypes = ExtractOuterTypes(groupType);
                var groupNamespace = groupType.ContainingNamespace.ToDisplayString();
                var groupAccessibility = groupType.DeclaredAccessibility.ToString().ToLowerInvariant();
                var groupTypeKind = GetTypeKindKeyword(groupType.TypeKind);
                var groupIsInterface = groupType.TypeKind == TypeKind.Interface;

                methods.Add(new GroupedMethod(
                    HintName: $"group_{groupType.ToDisplayString()}_{methodDisplayString}",
                    CommentsOnMethod: commentsOnMethod,
                    ReturnType: returnType,
                    TypeParameters: typeParameters,
                    Constraints: constraints,
                    Parameters: parameters,
                    Arguments: arguments,
                    GroupAccessibility: groupAccessibility,
                    GroupTypeKind: groupTypeKind,
                    GroupIsInterface: groupIsInterface,
                    GroupName: groupType.Name,
                    MethodName: methodSymbol.Name,
                    TargetName: newName ?? methodSymbol.Name,
                    OuterTypes: groupOuterTypes,
                    NamespaceName: groupNamespace));

                // Every type sitting between the group type and the method's containing type is also a group type (for nested groups).
                for (INamedTypeSymbol? current = groupType;
                    current is not null && !SymbolEqualityComparer.Default.Equals(current, containingClass);
                    current = current.ContainingType)
                {
                    groups.Add(CreateGroupModel(current, containingClass, ct));
                }
            }

            if (methods.Count == 0 && groups.Count == 0)
            {
                return null;
            }

            return new MethodGroupingResult(
                methods.ToEquatableArray(),
                groups.Distinct().ToEquatableArray());
        }

        private static GroupModel CreateGroupModel(INamedTypeSymbol groupSymbol, INamedTypeSymbol containingType, CancellationToken ct)
        {
            var groupSyntaxRef = groupSymbol.DeclaringSyntaxReferences.FirstOrDefault();
            var commentsOnGroup = groupSyntaxRef is null
                ? string.Empty
                : string.Join(
                    "",
                    groupSyntaxRef.GetSyntax(ct).GetLeadingTrivia()
                        .Where(static t => IsCommentOrWhitespaceKind(t))
                        .Select(static t => t.ToFullString()));

            var groupContainingTypeIsContainingType = SymbolEqualityComparer.Default.Equals(groupSymbol.ContainingType, containingType);
            var initializer = groupContainingTypeIsContainingType ? "this" : "this.group_internal__parent";
            var outerFullName = containingType.Name + FormatTypeParameters(containingType.TypeArguments);
            var typeKind = GetTypeKindKeyword(groupSymbol.TypeKind);

            var interfaceImplementation = string.Empty;
            if (groupSymbol.ContainingType is not null)
            {
                var interfaces = groupSymbol.Interfaces;
                var parentInterfaces = groupSymbol.ContainingType.Interfaces;
                var interfaceToImplement = interfaces.FirstOrDefault(i => parentInterfaces.Any(pi => SymbolEqualityComparer.Default.Equals(i.ContainingType, pi)));
                if (interfaceToImplement is not null)
                {
                    interfaceImplementation = $@"
{interfaceToImplement.ContainingType.Name}.{interfaceToImplement.Name} {interfaceToImplement.ContainingType.Name}.{interfaceToImplement.Name.Substring(2)} => {groupSymbol.Name.Substring(1)};";
                }
            }

            return new GroupModel(
                HintName: $"group_{groupSymbol.ToDisplayString()}",
                CommentsOnGroup: commentsOnGroup,
                Initializer: initializer,
                OuterFullName: outerFullName,
                GroupAccessibility: groupSymbol.DeclaredAccessibility.ToString().ToLowerInvariant(),
                GroupTypeKind: typeKind,
                GroupIsInterface: groupSymbol.TypeKind == TypeKind.Interface,
                GroupName: groupSymbol.Name,
                InterfaceImplementation: interfaceImplementation,
                OuterTypes: ExtractOuterTypes(groupSymbol),
                NamespaceName: groupSymbol.ContainingNamespace.ToDisplayString());
        }

        private static EquatableArray<ContainingTypeModel> ExtractOuterTypes(ISymbol groupSymbol)
        {
            var outerTypes = new List<ContainingTypeModel>();
            for (var symbol = groupSymbol; symbol.ContainingSymbol is INamedTypeSymbol containingType; symbol = symbol.ContainingSymbol)
            {
                outerTypes.Add(new ContainingTypeModel(
                    Accessibility: containingType.DeclaredAccessibility.ToString().ToLowerInvariant(),
                    TypeKind: GetTypeKindKeyword(containingType.TypeKind),
                    Name: containingType.Name,
                    TypeParameters: FormatTypeParameters(containingType.TypeArguments)));
            }

            return outerTypes.ToEquatableArray();
        }

        private static string FormatTypeParameters(ImmutableArray<ITypeSymbol> typeArguments)
        {
            if (typeArguments.IsDefaultOrEmpty)
            {
                return string.Empty;
            }

            var joined = string.Join(", ", typeArguments.Select(static t => t.Name));
            return string.IsNullOrEmpty(joined) ? joined : "<" + joined + ">";
        }

        private static string GetTypeKindKeyword(TypeKind typeKind)
        {
            return typeKind switch
            {
                TypeKind.Class => "class",
                TypeKind.Interface => "interface",
                _ => "struct"
            };
        }

        private static bool TryGetGroupArguments(
            AttributeData attribute,
            SemanticModel semanticModel,
            CancellationToken ct,
            out INamedTypeSymbol groupType,
            out string? newName)
        {
            groupType = null!;
            newName = null;

            if (!attribute.ConstructorArguments.IsEmpty
                && attribute.ConstructorArguments[0].Value is INamedTypeSymbol ctorType
                && ctorType.TypeKind != TypeKind.Error)
            {
                groupType = ctorType;
                if (attribute.ConstructorArguments.Length >= 2)
                {
                    newName = attribute.ConstructorArguments[1].Value as string;
                }
                return true;
            }

            // Fallback to syntax inspection (e.g. when typeof(GGroup) inside a generic container triggers CS0416).
            if (attribute.ApplicationSyntaxReference?.GetSyntax(ct) is AttributeSyntax attrSyntax
                && attrSyntax.ArgumentList is { Arguments: { Count: > 0 } args }
                && args[0].Expression is TypeOfExpressionSyntax typeofExpression)
            {
                var symbolInfo = semanticModel.GetSymbolInfo(typeofExpression.Type, ct);
                if (symbolInfo.Symbol is INamedTypeSymbol syntaxGroupType && syntaxGroupType.TypeKind != TypeKind.Error)
                {
                    groupType = syntaxGroupType;
                    if (args.Count == 2)
                    {
                        var constantVal = semanticModel.GetConstantValue(args[1].Expression, ct);
                        newName = constantVal.HasValue && constantVal.Value is string s
                            ? s
                            : args[1].Expression.ToString().Trim('\"');
                    }
                    return true;
                }
            }

            return false;
        }
    }
}
