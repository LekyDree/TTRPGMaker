namespace TTRPGMaker.Formulas;

/// <summary>
/// Thrown whenever something goes wrong while lexing, parsing, or
/// evaluating a formula. The message is always written to be shown
/// directly to a non-technical user - plain English, no jargon.
///
/// <c>Position</c> is the character index in the original formula
/// string where the problem occurs, if known. The frontend can use
/// this to highlight the offending part of the formula. It's nullable
/// because some errors (like "circular reference detected") don't map
/// to a single location.
/// </summary>
public sealed class FormulaException : Exception
{
    public int? Position { get; }

    public FormulaException(string message, int? position = null) : base(message)
    {
        Position = position;
    }
}
