namespace TTRPGMaker.Formulas;

/// <summary>
/// Supplies the values that a formula's references resolve to. The
/// <see cref="Evaluator"/> doesn't know anything about characters,
/// abilities, or the database - it just asks this interface "what's the
/// value of Ability.Attribute?" and gets back a <see cref="FormulaValue"/>.
///
/// This separation is what lets the formula engine be tested in complete
/// isolation (with a simple in-memory implementation like
/// <see cref="SimpleFormulaContext"/>) while the real application provides
/// an implementation backed by a character's ability instances.
/// </summary>
public interface IFormulaContext
{
    /// <summary>
    /// Attempts to resolve <c>[abilityName].[attributeName]</c> to a value.
    ///
    /// <paramref name="abilityName"/> is null for <c>this.[attributeName]</c>:
    /// it means whichever ability owns the formula currently being evaluated.
    ///
    /// Implementations may throw a <see cref="FormulaException"/> to explain
    /// why a value that exists can't be used (for example, because the
    /// referenced attribute's own formula has an error).
    ///
    /// Returns <c>false</c> if no such ability/attribute exists. The
    /// evaluator turns that into a friendly "I couldn't find ..." error,
    /// using <see cref="GetKnownAbilityNames"/> and
    /// <see cref="GetAttributeNames"/> to suggest corrections.
    /// </summary>
    bool TryResolve(string? abilityName, string attributeName, out FormulaValue value);

    /// <summary>
    /// All ability names visible to the formula. Used to build "did you
    /// mean" suggestions when an unknown ability name is referenced.
    /// </summary>
    IReadOnlyCollection<string> GetKnownAbilityNames();

    /// <summary>
    /// All attribute names that exist on the given ability. Used to build
    /// "did you mean" suggestions when an unknown attribute name is
    /// referenced on an ability that *does* exist. Null means the ability
    /// that owns the formula. Returns an empty collection if the ability
    /// itself doesn't exist.
    /// </summary>
    IReadOnlyCollection<string> GetAttributeNames(string? abilityName);
}
