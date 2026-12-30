namespace Excubo.Generators.Grouping
{
    internal readonly record struct GroupedMethod(
        string HintName,
        string CommentsOnMethod,
        string ReturnType,
        string TypeParameters,
        string Constraints,
        string Parameters,
        string Arguments,
        string GroupAccessibility,
        string GroupTypeKind,
        bool GroupIsInterface,
        string GroupName,
        string MethodName,
        string TargetName,
        EquatableArray<ContainingTypeModel> OuterTypes,
        string NamespaceName);

    internal readonly record struct MethodGroupingResult(
        EquatableArray<GroupedMethod> Methods,
        EquatableArray<GroupModel> Groups);
}
