using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;
using TTRPGMaker.Formulas.Resolution;

namespace TTRPGMaker.Api.Characters;

/// <summary>
/// The resolution service: keeps a character's formula values, formula
/// errors and dependency rows (AttributeDependencies) up to date, using the
/// database-free <see cref="ResolutionEngine"/>.
///
/// Two entry points:
/// <list type="bullet">
/// <item><see cref="RecomputeAsync"/> after any structural change (abilities or
/// attributes added, removed or renamed, formulas or types changed, enum options
/// edited): rebuilds the dependency rows and recomputes every formula.</item>
/// <item><see cref="SetValueAsync"/> when a plain value changes: recomputes only
/// the formulas downstream of it, found through the saved dependency rows.</item>
/// </list>
///
/// Each run uses its own DbContext, takes a row lock on the character so runs
/// for one character never interleave, and retries if a concurrent edit gets in
/// the way. Callers that return data afterwards must read it fresh (no
/// tracking), since their own context still holds the old values.
/// </summary>
public sealed class CharacterResolution
{
    private const int MaxAttempts = 3;

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CharacterResolution> _logger;

    public CharacterResolution(IServiceScopeFactory scopes, ILogger<CharacterResolution> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    /// <summary>
    /// Rebuilds the character's dependency rows and recomputes every formula on
    /// it. If concurrent edits keep getting in the way, gives up quietly: the
    /// values are recomputed on the character's next change.
    /// </summary>
    public async Task RecomputeAsync(Guid characterId)
    {
        try
        {
            await RecomputeOrThrowAsync(characterId);
        }
        catch (ResolutionConflictException ex)
        {
            _logger.LogWarning(ex, "Gave up recomputing character {CharacterId} after repeated conflicts.", characterId);
        }
    }

    private async Task RecomputeOrThrowAsync(Guid characterId)
    {
        await RunAsync(characterId, async (db, engine, attributeIds) =>
        {
            var edges = engine.ResolveAll();

            await db.AttributeDependencies.Where(d => attributeIds.Contains(d.DependentId)).ExecuteDeleteAsync();
            db.AttributeDependencies.AddRange(edges.Select(e => new AttributeDependency
            {
                DependentId = e.DependentId,
                DependsOnId = e.DependsOnId,
            }));
        }, changedAttributeId: null, newValue: null);
    }

    /// <summary>
    /// Sets a plain attribute's (already validated) value and recomputes the
    /// formulas downstream of it. Returns every attribute whose value or error
    /// changed, the edited one always included, or null if it no longer exists.
    /// Throws <see cref="ResolutionConflictException"/> if concurrent edits keep
    /// getting in the way (nothing is saved then).
    /// </summary>
    public Task<List<AttributeValueChange>?> SetValueAsync(Guid characterId, Guid attributeId, string? value) =>
        RunAsync(characterId, async (db, engine, attributeIds) =>
        {
            var edges = await db.AttributeDependencies
                .Where(d => attributeIds.Contains(d.DependentId))
                .Select(d => new DependencyEdge(d.DependentId, d.DependsOnId))
                .ToListAsync();

            engine.ResolveDownstream(new[] { attributeId }, edges);
        }, attributeId, value);

    private async Task<List<AttributeValueChange>?> RunAsync(
        Guid characterId,
        Func<TTRPGMakerDbContext, ResolutionEngine, List<Guid>, Task> resolve,
        Guid? changedAttributeId,
        string? newValue)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TTRPGMakerDbContext>();

            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync();

                // Serializes resolution runs for this character.
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Characters\" WHERE \"Id\" = {characterId} FOR UPDATE");

                var abilities = await db.AbilityInstances
                    .Where(a => a.CharacterId == characterId)
                    .Include(a => a.Attributes).ThenInclude(t => t.EnumOptions)
                    .AsSplitQuery()
                    .ToListAsync();

                var entities = abilities.SelectMany(a => a.Attributes).ToDictionary(t => t.Id);
                if (changedAttributeId is { } changedId && !entities.ContainsKey(changedId))
                {
                    return null; // deleted in the meantime
                }

                var before = entities.Values.ToDictionary(t => t.Id, t => (t.Value, t.FormulaError));

                if (changedAttributeId is { } id)
                {
                    entities[id].Value = newValue;
                }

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

                var engine = new ResolutionEngine(resolvables, FieldValidation.MaxLength<AttributeInstance>(db, nameof(AttributeInstance.Value)));
                await resolve(db, engine, entities.Keys.ToList());

                var errorLimit = FieldValidation.MaxLength<AttributeInstance>(db, nameof(AttributeInstance.FormulaError));
                foreach (var attribute in resolvables.SelectMany(a => a.Attributes))
                {
                    var entity = entities[attribute.Id];
                    entity.Value = attribute.Value;
                    entity.FormulaError = Truncate(attribute.FormulaError, errorLimit);
                }

                await db.SaveChangesAsync();
                await transaction.CommitAsync();

                return entities.Values
                    .Where(t => t.Id == changedAttributeId || before[t.Id] != (t.Value, t.FormulaError))
                    .Select(t => new AttributeValueChange(t.Id, t.AbilityInstanceId, t.Value, t.FormulaError))
                    .ToList();
            }
            catch (DbUpdateException ex)
            {
                // A concurrent edit (e.g. an attribute deleted mid-way) got in the way. That
                // edit triggers its own recompute, but retry so this run's result isn't lost.
                if (attempt >= MaxAttempts)
                {
                    throw new ResolutionConflictException(ex);
                }

                _logger.LogInformation(ex, "Resolution for character {CharacterId} conflicted; retrying.", characterId);
            }
        }
    }

    private static string? Truncate(string? text, int? max)
    {
        if (text is null || max is not { } limit)
        {
            return text;
        }

        var runes = text.EnumerateRunes().ToList();
        return runes.Count <= limit ? text : string.Concat(runes.Take(limit - 1).Select(r => r.ToString())) + "…";
    }
}

/// <summary>Resolution kept conflicting with concurrent edits and gave up without saving.</summary>
public sealed class ResolutionConflictException : Exception
{
    public ResolutionConflictException(Exception inner)
        : base("The character kept changing while its formulas were being recalculated.", inner)
    {
    }
}
