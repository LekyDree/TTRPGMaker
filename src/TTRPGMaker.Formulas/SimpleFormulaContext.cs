namespace TTRPGMaker.Formulas;

/// <summary>
/// A simple in-memory <see cref="IFormulaContext"/> backed by nested
/// dictionaries: ability name -> attribute name -> value.
///
/// This is mainly useful for tests and experimentation - it lets us
/// evaluate formulas without any database involved. The real application
/// will have its own implementation that reads from a character's
/// ability instances, but the shape of the interface is the same.
/// </summary>
public sealed class SimpleFormulaContext : IFormulaContext
{
    private readonly Dictionary<string, Dictionary<string, FormulaValue>> _abilities;
    private readonly string _selfAbilityName;

    /// <param name="abilities">
    /// All abilities visible to the formula, keyed by ability name. Each
    /// ability is itself a dictionary of attribute name -> value.
    /// </param>
    /// <param name="selfAbilityName">
    /// The name of the ability that owns the formula being evaluated -
    /// this is what <c>"this"</c> resolves to.
    /// </param>
    public SimpleFormulaContext(
        Dictionary<string, Dictionary<string, FormulaValue>> abilities,
        string selfAbilityName)
    {
        _abilities = abilities;
        _selfAbilityName = selfAbilityName;
    }

    public bool TryResolve(string abilityName, string attributeName, out FormulaValue value)
    {
        var resolvedName = abilityName == "this" ? _selfAbilityName : abilityName;

        if (_abilities.TryGetValue(resolvedName, out var attributes)
            && attributes.TryGetValue(attributeName, out var found))
        {
            value = found;
            return true;
        }

        value = null!;
        return false;
    }

    public IReadOnlyCollection<string> GetKnownAbilityNames()
    {
        // Include "this" alongside the real ability names, since it's a
        // valid way to refer to the owning ability.
        var names = new HashSet<string>(_abilities.Keys) { "this" };
        return names;
    }

    public IReadOnlyCollection<string> GetAttributeNames(string abilityName)
    {
        var resolvedName = abilityName == "this" ? _selfAbilityName : abilityName;

        return _abilities.TryGetValue(resolvedName, out var attributes)
            ? attributes.Keys.ToList()
            : Array.Empty<string>();
    }
}
