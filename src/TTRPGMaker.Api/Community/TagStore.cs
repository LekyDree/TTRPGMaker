using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>Turns tag names into Tag rows, creating the missing ones (safe against races).</summary>
public static class TagStore
{
    public const int MaxTags = 50;

    public static async Task<(List<Tag> Tags, string? Error)> GetOrCreate(TTRPGMakerDbContext db, IEnumerable<string?> names)
    {
        var normalized = new List<string>();
        foreach (var raw in names)
        {
            var name = TagNames.Normalize(raw);
            if (name.Length == 0)
            {
                return (new List<Tag>(), "Tag names can't be blank.");
            }

            var error = FieldValidation.CheckText<Tag>(db, nameof(Tag.Name), name, "Tag name");
            if (error is not null)
            {
                return (new List<Tag>(), error);
            }

            normalized.Add(name);
        }

        normalized = normalized.Distinct(StringComparer.Ordinal).ToList();
        if (normalized.Count > MaxTags)
        {
            return (new List<Tag>(), $"At most {MaxTags} tags.");
        }

        if (normalized.Count > 0)
        {
            // Insert the missing ones; a tag someone else creates at the same moment is simply skipped.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"Tags\" (\"Name\") SELECT unnest({normalized.ToArray()}) ON CONFLICT (\"Name\") DO NOTHING");
        }

        var tags = await db.Tags.Where(t => normalized.Contains(t.Name)).ToListAsync();
        return (tags, null);
    }
}
