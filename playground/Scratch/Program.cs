// One-off tool: converts formulas written in the old syntax (Strength.Score,
// this.Score) to the bracketed syntax ([Strength].[Score], this.[Score]) in
// both ability definitions and character attribute instances, then
// recomputes every character's formula values and dependency rows.
//
// Usage (from the repo root):
//   dotnet run --project playground/Scratch            -> dry run, shows what would change
//   dotnet run --project playground/Scratch -- --apply -> writes the changes
//
// The connection string is read from src/TTRPGMaker.Api/appsettings.Development.json
// and never printed.

using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;
using TTRPGMaker.Formulas.Resolution;

var apply = args.Contains("--apply");

var settingsPath = Path.Combine("src", "TTRPGMaker.Api", "appsettings.Development.json");
using var settings = JsonDocument.Parse(File.ReadAllText(settingsPath));
var connectionString = settings.RootElement.GetProperty("ConnectionStrings").GetProperty("Default").GetString()!;

var options = new DbContextOptionsBuilder<TTRPGMakerDbContext>().UseNpgsql(connectionString).Options;
await using var db = new TTRPGMakerDbContext(options);

var definitionChanges = 0;
foreach (var attribute in await db.AttributeDefinitions.Include(a => a.Ability).Where(a => a.Formula != null).ToListAsync())
{
    var converted = LegacyFormulas.Convert(attribute.Formula!);
    if (converted != attribute.Formula)
    {
        Console.WriteLine($"definition {attribute.Ability.Name}.{attribute.Name}:\n    {attribute.Formula}\n -> {converted}");
        attribute.Formula = converted;
        definitionChanges++;
    }
}

var instanceChanges = 0;
foreach (var attribute in await db.AttributeInstances.Include(a => a.AbilityInstance).Where(a => a.Formula != null).ToListAsync())
{
    var converted = LegacyFormulas.Convert(attribute.Formula!);
    if (converted != attribute.Formula)
    {
        Console.WriteLine($"instance {attribute.AbilityInstance.Name}.{attribute.Name}:\n    {attribute.Formula}\n -> {converted}");
        attribute.Formula = converted;
        instanceChanges++;
    }
}

var scannedDefinitions = await db.AttributeDefinitions.CountAsync(a => a.Formula != null);
var scannedInstances = await db.AttributeInstances.CountAsync(a => a.Formula != null);
Console.WriteLine($"\nScanned {scannedDefinitions} definition formula(s) and {scannedInstances} instance formula(s).");
Console.WriteLine($"\n{definitionChanges} definition formula(s) and {instanceChanges} instance formula(s) to convert.");

if (!apply)
{
    Console.WriteLine("Dry run: nothing written. Run with --apply to save.");
    return;
}

await db.SaveChangesAsync();
Console.WriteLine("Saved converted formulas.");

// Recompute every character, the same way CharacterResolution.RecomputeAsync does.
var characterIds = await db.Characters.Select(c => c.Id).ToListAsync();
foreach (var characterId in characterIds)
{
    var abilities = await db.AbilityInstances
        .Where(a => a.CharacterId == characterId)
        .Include(a => a.Attributes).ThenInclude(t => t.EnumOptions)
        .AsSplitQuery()
        .ToListAsync();

    var resolvables = abilities.Select(a => new ResolvableAbility
    {
        Id = a.Id,
        Name = a.Name,
        Attributes = a.Attributes.Select(t => new ResolvableAttribute
        {
            Id = t.Id,
            Name = t.Name,
            Type = t.Type,
            Formula = t.Formula,
            Value = t.Value,
            FormulaError = t.FormulaError,
            EnumOptions = t.EnumOptions.OrderBy(o => o.DisplayOrder).ThenBy(o => o.Id).Select(o => o.Value).ToList(),
        }).ToList(),
    }).ToList();

    var edges = new ResolutionEngine(resolvables, 1000).ResolveAll();

    var entities = abilities.SelectMany(a => a.Attributes).ToDictionary(t => t.Id);
    foreach (var attribute in resolvables.SelectMany(a => a.Attributes))
    {
        entities[attribute.Id].Value = attribute.Value;
        entities[attribute.Id].FormulaError = attribute.FormulaError is { Length: > 2000 } e ? e[..1999] + "…" : attribute.FormulaError;
    }

    var ids = entities.Keys.ToList();
    await db.AttributeDependencies.Where(d => ids.Contains(d.DependentId)).ExecuteDeleteAsync();
    db.AttributeDependencies.AddRange(edges.Select(e => new AttributeDependency { DependentId = e.DependentId, DependsOnId = e.DependsOnId }));
    await db.SaveChangesAsync();
}

Console.WriteLine($"Recomputed {characterIds.Count} character(s).");

static class LegacyFormulas
{
    /// <summary>
    /// Rewrites every old-style reference, Name.Name, to [Name].[Name] (and
    /// this.Name to this.[Name]). Text literals, // comments and anything
    /// already in brackets are copied unchanged, so running it twice is safe.
    /// </summary>
    public static string Convert(string formula)
    {
        var output = new StringBuilder();
        var i = 0;

        while (i < formula.Length)
        {
            var c = formula[i];

            if (c == '"' || c == '[')
            {
                var close = c == '"' ? '"' : ']';
                var start = i++;
                while (i < formula.Length && formula[i] != close)
                {
                    i += formula[i] == '\\' ? 2 : 1;
                }

                i = Math.Min(i + 1, formula.Length);
                output.Append(formula, start, i - start);
                continue;
            }

            if (c == '/' && i + 1 < formula.Length && formula[i + 1] == '/')
            {
                output.Append(formula, i, formula.Length - i);
                break;
            }

            if (IsIdentifierStart(c) && (i == 0 || !IsIdentifierPart(formula[i - 1])))
            {
                var first = ReadIdentifier(formula, i);
                var j = SkipSpaces(formula, i + first.Length);
                if (j < formula.Length && formula[j] == '.')
                {
                    var k = SkipSpaces(formula, j + 1);
                    if (k < formula.Length && IsIdentifierStart(formula[k]))
                    {
                        var second = ReadIdentifier(formula, k);
                        output.Append(first == "this" ? "this" : $"[{first}]").Append(".[").Append(second).Append(']');
                        i = k + second.Length;
                        continue;
                    }
                }

                output.Append(first);
                i += first.Length;
                continue;
            }

            output.Append(c);
            i++;
        }

        return output.ToString();
    }

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';
    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string ReadIdentifier(string text, int start)
    {
        var end = start;
        while (end < text.Length && IsIdentifierPart(text[end])) end++;
        return text[start..end];
    }

    private static int SkipSpaces(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index;
    }
}
