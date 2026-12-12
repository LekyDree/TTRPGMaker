using System.Globalization;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Formulas.Resolution;

/// <summary>One attribute of a character, as the resolution engine sees it. Value and FormulaError are written by the engine.</summary>
public sealed class ResolvableAttribute
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required AttributeType Type { get; init; }
    public string? Formula { get; init; }
    public IReadOnlyList<string> EnumOptions { get; init; } = Array.Empty<string>();

    /// <summary>The stored value: user-set for plain attributes, the last computed result for formula attributes.</summary>
    public string? Value { get; set; }

    /// <summary>Why the formula couldn't produce a value, or null. Always null for plain attributes.</summary>
    public string? FormulaError { get; set; }

    internal ResolvableAbility Ability { get; set; } = null!;
}

/// <summary>One ability on a character, with its attributes. Ability names are unique per character.</summary>
public sealed class ResolvableAbility
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required IReadOnlyList<ResolvableAttribute> Attributes { get; init; }
}

/// <summary>"DependentId's formula references DependsOnId" - one row of the AttributeDependencies table.</summary>
public sealed record DependencyEdge(Guid DependentId, Guid DependsOnId);

/// <summary>
/// Computes formula attribute values for one character, with no database
/// involved: the caller loads the character into <see cref="ResolvableAbility"/>
/// objects, runs the engine, and saves the Value / FormulaError it wrote.
///
/// Formulas are evaluated in dependency order, so every formula sees
/// up-to-date values for what it references. A formula that can't produce a
/// value gets a plain-English <see cref="ResolvableAttribute.FormulaError"/>
/// and no value: a syntax error, a missing ability or attribute, a result of
/// the wrong type, a circular reference, or a reference to an attribute whose
/// own formula has an error (so errors propagate downstream).
/// </summary>
public sealed class ResolutionEngine
{
    private readonly List<ResolvableAbility> _abilities;
    private readonly Dictionary<string, ResolvableAbility> _abilitiesByName;
    private readonly Dictionary<Guid, ResolvableAttribute> _attributes;
    private readonly int? _maxValueLength;
    private readonly Dictionary<Guid, (AstNode? Ast, string? Error)> _parsed = new();

    /// <param name="maxValueLength">The longest value that can be stored; longer text results become an error.</param>
    public ResolutionEngine(IEnumerable<ResolvableAbility> abilities, int? maxValueLength = null)
    {
        _abilities = abilities.ToList();
        _abilitiesByName = new Dictionary<string, ResolvableAbility>();
        _attributes = new Dictionary<Guid, ResolvableAttribute>();
        _maxValueLength = maxValueLength;

        foreach (var ability in _abilities)
        {
            _abilitiesByName.TryAdd(ability.Name, ability);
            foreach (var attribute in ability.Attributes)
            {
                attribute.Ability = ability;
                _attributes[attribute.Id] = attribute;
            }
        }
    }

    /// <summary>
    /// The dependency edges implied by every formula: one per distinct
    /// attribute a formula references that exists on the character.
    /// References to things that don't exist produce no edge (evaluating them
    /// reports the error instead).
    /// </summary>
    public List<DependencyEdge> BuildEdges()
    {
        var edges = new HashSet<DependencyEdge>();

        foreach (var attribute in _attributes.Values.Where(a => a.Formula is not null))
        {
            var (ast, _) = Parse(attribute);
            if (ast is null)
            {
                continue;
            }

            foreach (var reference in DependencyExtractor.ExtractReferences(ast))
            {
                var target = Find(attribute.Ability, reference.AbilityName, reference.AttributeName);
                if (target is not null)
                {
                    edges.Add(new DependencyEdge(attribute.Id, target.Id));
                }
            }
        }

        return edges.ToList();
    }

    /// <summary>Recomputes every formula on the character. Returns the dependency edges, for saving.</summary>
    public List<DependencyEdge> ResolveAll()
    {
        var edges = BuildEdges();
        var formulaIds = _attributes.Values.Where(a => a.Formula is not null).Select(a => a.Id).ToHashSet();
        Resolve(formulaIds, edges);

        foreach (var attribute in _attributes.Values.Where(a => a.Formula is null))
        {
            attribute.FormulaError = null;
        }

        return edges;
    }

    /// <summary>
    /// Recomputes only the formulas affected by a change to
    /// <paramref name="changedIds"/>: those attributes themselves if they're
    /// formulas, and every formula that depends on them directly or
    /// indirectly, according to <paramref name="edges"/> (the saved
    /// dependency rows).
    /// </summary>
    public void ResolveDownstream(IEnumerable<Guid> changedIds, IReadOnlyCollection<DependencyEdge> edges)
    {
        var dependents = edges.ToLookup(e => e.DependsOnId, e => e.DependentId);

        var affected = new HashSet<Guid>();
        var queue = new Queue<Guid>(changedIds);
        var seen = new HashSet<Guid>(queue);

        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (_attributes.TryGetValue(id, out var attribute) && attribute.Formula is not null)
            {
                affected.Add(id);
            }

            foreach (var dependent in dependents[id])
            {
                if (seen.Add(dependent))
                {
                    queue.Enqueue(dependent);
                }
            }
        }

        Resolve(affected, edges);
    }

    /// <summary>
    /// Evaluates the given formula attributes in dependency order. Uses
    /// Tarjan's algorithm on the dependency graph restricted to them: it yields
    /// strongly connected components with dependencies before dependents, and
    /// any component with more than one attribute (or a self-reference) is a
    /// circular reference.
    /// </summary>
    private void Resolve(HashSet<Guid> targets, IReadOnlyCollection<DependencyEdge> edges)
    {
        var dependsOn = edges
            .Where(e => targets.Contains(e.DependentId) && targets.Contains(e.DependsOnId))
            .ToLookup(e => e.DependentId, e => e.DependsOnId);

        foreach (var component in StronglyConnectedComponents(targets, dependsOn))
        {
            var isCycle = component.Count > 1 || dependsOn[component[0]].Contains(component[0]);
            if (isCycle)
            {
                var members = string.Join(", ", component.Select(id => Describe(_attributes[id])));
                foreach (var id in component)
                {
                    var attribute = _attributes[id];
                    attribute.Value = null;
                    attribute.FormulaError = component.Count == 1
                        ? "This formula uses its own value, which is a circular reference."
                        : $"This formula is part of a circular reference between {members}.";
                }

                continue;
            }

            Evaluate(_attributes[component[0]]);
        }
    }

    private void Evaluate(ResolvableAttribute attribute)
    {
        var (ast, parseError) = Parse(attribute);
        if (ast is null)
        {
            attribute.Value = null;
            attribute.FormulaError = parseError;
            return;
        }

        try
        {
            var context = new CharacterContext(this, attribute.Ability);
            var options = attribute.Type == AttributeType.Enum ? attribute.EnumOptions : null;
            var result = new Evaluator(context).Evaluate(ast, attribute.Type, options);

            var text = Format(result);
            if (_maxValueLength is { } max && text.EnumerateRunes().Count() > max)
            {
                throw new FormulaException($"The result is longer than {max} characters, which is too long to store.");
            }

            attribute.Value = text;
            attribute.FormulaError = null;
        }
        catch (FormulaException ex)
        {
            attribute.Value = null;
            attribute.FormulaError = WithPosition(ex);
        }
    }

    private (AstNode? Ast, string? Error) Parse(ResolvableAttribute attribute)
    {
        if (_parsed.TryGetValue(attribute.Id, out var cached))
        {
            return cached;
        }

        (AstNode?, string?) result;
        try
        {
            var tokens = new Lexer(attribute.Formula!).Tokenize();
            result = (new Parser(tokens).ParseFormula(), null);
        }
        catch (FormulaException ex)
        {
            result = (null, WithPosition(ex));
        }

        _parsed[attribute.Id] = result;
        return result;
    }

    private ResolvableAttribute? Find(ResolvableAbility self, string? abilityName, string attributeName)
    {
        var ability = abilityName is null ? self : _abilitiesByName.GetValueOrDefault(abilityName);
        return ability?.Attributes.FirstOrDefault(a => a.Name == attributeName);
    }

    private static string Describe(ResolvableAttribute attribute) =>
        FormulaRewriter.QuoteName(attribute.Ability.Name) + "." + FormulaRewriter.QuoteName(attribute.Name);

    private static string WithPosition(FormulaException ex) =>
        ex.Position is { } position ? $"{ex.Message} (position {position})" : ex.Message;

    /// <summary>Stores a result in the same text form plain values use: canonical numbers, lowercase true/false.</summary>
    private static string Format(FormulaValue value) => value switch
    {
        FormulaValue.Number n => FormatNumber(n.Value),
        FormulaValue.Boolean b => b.Value ? "true" : "false",
        FormulaValue.Text t => t.Value,
        _ => throw new FormulaException("Internal error: unknown result type."),
    };

    private static string FormatNumber(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new FormulaException("The result is too large to store as a number.");
        }

        if (value == 0)
        {
            return "0"; // also folds -0 into 0
        }

        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('E')
            ? value.ToString("0.###################################", CultureInfo.InvariantCulture)
            : text;
    }

    /// <summary>Turns a stored value into what a formula sees when it references the attribute.</summary>
    private static FormulaValue ToFormulaValue(ResolvableAttribute attribute)
    {
        switch (attribute.Type)
        {
            case AttributeType.Number:
                if (attribute.Value is null)
                {
                    return new FormulaValue.Number(0);
                }

                if (double.TryParse(attribute.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var number))
                {
                    return new FormulaValue.Number(number);
                }

                throw new FormulaException($"This uses {Describe(attribute)}, which doesn't hold a valid number.");

            case AttributeType.Boolean:
                return new FormulaValue.Boolean(string.Equals(attribute.Value, "true", StringComparison.OrdinalIgnoreCase));

            default:
                return new FormulaValue.Text(attribute.Value ?? "");
        }
    }

    /// <summary>Tarjan's algorithm. Components come out with each one's dependencies before it.</summary>
    private static List<List<Guid>> StronglyConnectedComponents(HashSet<Guid> nodes, ILookup<Guid, Guid> dependsOn)
    {
        var index = 0;
        var indexes = new Dictionary<Guid, int>();
        var lowLinks = new Dictionary<Guid, int>();
        var stack = new Stack<Guid>();
        var onStack = new HashSet<Guid>();
        var components = new List<List<Guid>>();

        // Deterministic order so errors and results don't depend on hash ordering.
        foreach (var node in nodes.OrderBy(n => n))
        {
            if (!indexes.ContainsKey(node))
            {
                Visit(node);
            }
        }

        return components;

        void Visit(Guid node)
        {
            indexes[node] = lowLinks[node] = index++;
            stack.Push(node);
            onStack.Add(node);

            foreach (var next in dependsOn[node])
            {
                if (!indexes.ContainsKey(next))
                {
                    Visit(next);
                    lowLinks[node] = Math.Min(lowLinks[node], lowLinks[next]);
                }
                else if (onStack.Contains(next))
                {
                    lowLinks[node] = Math.Min(lowLinks[node], indexes[next]);
                }
            }

            if (lowLinks[node] == indexes[node])
            {
                var component = new List<Guid>();
                Guid member;
                do
                {
                    member = stack.Pop();
                    onStack.Remove(member);
                    component.Add(member);
                }
                while (member != node);

                components.Add(component);
            }
        }
    }

    /// <summary>The <see cref="IFormulaContext"/> for one formula: the character's attributes, with "this" being the formula's own ability.</summary>
    private sealed class CharacterContext : IFormulaContext
    {
        private readonly ResolutionEngine _engine;
        private readonly ResolvableAbility _self;

        public CharacterContext(ResolutionEngine engine, ResolvableAbility self)
        {
            _engine = engine;
            _self = self;
        }

        public bool TryResolve(string? abilityName, string attributeName, out FormulaValue value)
        {
            var attribute = _engine.Find(_self, abilityName, attributeName);
            if (attribute is null)
            {
                value = null!;
                return false;
            }

            if (attribute.Formula is not null && (attribute.FormulaError is not null || attribute.Value is null))
            {
                throw new FormulaException($"This uses {Describe(attribute)}, which has an error.");
            }

            value = ToFormulaValue(attribute);
            return true;
        }

        public IReadOnlyCollection<string> GetKnownAbilityNames() => _engine._abilitiesByName.Keys.ToList();

        public IReadOnlyCollection<string> GetAttributeNames(string? abilityName)
        {
            var ability = abilityName is null ? _self : _engine._abilitiesByName.GetValueOrDefault(abilityName);
            return ability?.Attributes.Select(a => a.Name).ToList() ?? new List<string>();
        }
    }
}
