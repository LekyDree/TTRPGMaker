using TTRPGMaker.Formulas;

string formula = "this.Base + Strength.Modifier + (Acrobatics.Bonus & \"x\")".Replace(" & \"x\"", "");
// Real example: Health.Max formula referencing two abilities + itself's base
string formula2 = "(Endurance.Score * 2) + this.Base + Level.Value";

var tokens = new Lexer(formula2).Tokenize();
var ast = new Parser(tokens).ParseFormula();
var refs = DependencyExtractor.ExtractReferences(ast);

Console.WriteLine($"Formula: {formula2}");
foreach (var r in refs)
{
    Console.WriteLine($"  depends on: {r.AbilityName}.{r.AttributeName} (pos {r.Position})");
}
