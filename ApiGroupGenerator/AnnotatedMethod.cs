namespace Excubo.Generators.Grouping
{
    internal readonly record struct ContainingTypeModel(
        string Accessibility,
        string TypeKind,
        string Name,
        string TypeParameters);

    internal readonly record struct GroupModel(
        string HintName,
        string CommentsOnGroup,
        string Initializer,
        string OuterFullName,
        string GroupAccessibility,
        string GroupTypeKind,
        bool GroupIsInterface,
        string GroupName,
        string InterfaceImplementation,
        EquatableArray<ContainingTypeModel> OuterTypes,
        string NamespaceName);
}
