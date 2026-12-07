using System.Runtime.CompilerServices;

namespace Spinneret.EventSourcing.Testing;

public static class UnionCases
{
    /// <summary>The case types of a C# <c>union</c>: one constructor per case, each taking that case.</summary>
    public static IReadOnlyList<Type> Of<TUnion>() where TUnion : IUnion =>
        typeof(TUnion).GetConstructors()
            .Select(constructor => constructor.GetParameters())
            .Where(parameters => parameters.Length == 1)
            .Select(parameters => parameters[0].ParameterType)
            .ToList();

    public static Type CaseOf<TUnion>(TUnion value) where TUnion : IUnion =>
        value.Value?.GetType() ?? throw new ArgumentException("A default union holds no case.", nameof(value));
}
