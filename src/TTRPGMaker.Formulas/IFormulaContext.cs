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
    /// Attempts to resolve <c>abilityName.attributeName</c> to a value.
    ///
    /// Implementations are responsible for handling the special ability
    /// name <c>"this"</c> - it should resolve to whichever ability owns
    /// the formula currently being evaluated. From the evaluator's
    /// perspective, "this" is just another ability name to look up.
    ///
    /// Returns <c>false</c> if no such ability/attribute exists. The
    /// evaluator turns that into a friendly "I couldn't find ..." error,
    /// using <see cref="GetKnownAbilityNames"/> and
    /// <see cref="GetAttributeNames"/> to suggest corrections.
    /// </summary>
    bool TryResolve(string abilityName, string attributeName, out FormulaValue value);

    /// <summary>
    /// All ability names visible to the formula (including "this" if
    /// relevant). Used to build "did you mean" suggestions when an
    /// unknown ability name is referenced.
    /// </summary>
    IReadOnlyCollection<string> GetKnownAbilityNames();

    /// <summary>
    /// All attribute names that exist on the given ability. Used to build
    /// "did you mean" suggestions when an unknown attribute name is
    /// referenced on an ability that *does* exist. Returns an empty
    /// collection if the ability itself doesn't exist.
    /// </summary>
    IReadOnlyCollection<string> GetAttributeNames(string abilityName);
}
