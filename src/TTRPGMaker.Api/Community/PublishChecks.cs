using TTRPGMaker.Formulas;
using TTRPGMaker.Formulas.Resolution;

namespace TTRPGMaker.Api.Community;

/// <summary>A formula that has an error, which blocks publishing.</summary>
public record FormulaProblem(string AbilityName, string AttributeName, string Formula, string Error);

/// <summary>A formula that references abilities not included in what's being published.</summary>
public record ExternalReference(string AbilityName, string AttributeName, string Formula, List<string> References);

/// <summary>
/// The formula checks run before publishing ability and package definitions:
/// every formula is evaluated (with default values) against the abilities
/// being published. Errors block publishing, except where they come from a
/// reference to an ability that isn't included - those are only a warning,
/// since the downloader may well have that ability.
/// </summary>
public static class PublishChecks
{
    public static (List<FormulaProblem> Errors, List<ExternalReference> External) CheckDefinitions(IReadOnlyList<AbilitySnapshot> abilities)
    {
        var names = abilities.Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
        var resolvable = abilities.Select(a => new ResolvableAbility
        {
            Id = Guid.NewGuid(),
            Name = a.Name,
            Attributes = a.Attributes.Select(t => new ResolvableAttribute
            {
                Id = Guid.NewGuid(),
                Name = t.Name,
                Type = t.Type,
                Formula = t.Formula,
                EnumOptions = t.EnumOptions,
                Value = t.Formula is null ? t.Value : null,
            }).ToList(),
        }).ToList();

        var engine = new ResolutionEngine(resolvable);
        var edges = engine.ResolveAll();

        var external = new List<ExternalReference>();
        var tainted = new HashSet<Guid>();
        foreach (var ability in resolvable)
        {
            foreach (var attribute in ability.Attributes.Where(t => t.Formula is not null))
            {
                var outside = FormulaRewriter.FindReferences(attribute.Formula!)
                    .Where(r => r.AbilityName is not null && !names.Contains(r.AbilityName))
                    .Select(r => FormulaRewriter.QuoteName(r.AbilityName!) + "." + FormulaRewriter.QuoteName(r.AttributeName))
                    .Distinct()
                    .ToList();
                if (outside.Count > 0)
                {
                    external.Add(new ExternalReference(ability.Name, attribute.Name, attribute.Formula!, outside));
                    tainted.Add(attribute.Id);
                }
            }
        }

        // Anything that depends on an outside reference can't be judged here either.
        bool grew;
        do
        {
            grew = false;
            foreach (var edge in edges)
            {
                if (tainted.Contains(edge.DependsOnId) && tainted.Add(edge.DependentId))
                {
                    grew = true;
                }
            }
        } while (grew);

        var errors = resolvable
            .SelectMany(a => a.Attributes
                .Where(t => t.FormulaError is not null && !tainted.Contains(t.Id))
                .Select(t => new FormulaProblem(a.Name, t.Name, t.Formula!, t.FormulaError!)))
            .ToList();

        return (errors, external);
    }
}
