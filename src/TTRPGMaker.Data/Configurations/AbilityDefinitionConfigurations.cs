using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class AbilityDefinitionConfiguration : IEntityTypeConfiguration<AbilityDefinition>
{
    public void Configure(EntityTypeBuilder<AbilityDefinition> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(a => a.Name).IsRequired().HasMaxLength(100);
        builder.Property(a => a.Description).HasMaxLength(2000);

        builder.Property(a => a.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(a => a.UpdatedAt).HasDefaultValueSql("now()");

        // OwnerId is nullable: null means this is a frozen, ownerless copy
        // referenced only by an AbilityPosting (see that class's remarks).
        // For rows that DO have an owner, deleting that user cascades -
        // these are private working copies, not the published article.
        builder.HasOne(a => a.Owner)
            .WithMany(u => u.AbilityDefinitions)
            .HasForeignKey(a => a.OwnerId)
            .OnDelete(DeleteBehavior.Cascade);

        // Deleting a package deletes every ability inside it too (per
        // current product decision - this is a deliberate change from an
        // earlier design where abilities survived in the owner's personal
        // library). A user who wants to keep an ability needs to move it
        // out of the package first.
        builder.HasOne(a => a.Package)
            .WithMany(p => p.AbilityDefinitions)
            .HasForeignKey(a => a.PackageId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AttributeDefinitionConfiguration : IEntityTypeConfiguration<AttributeDefinition>
{
    public void Configure(EntityTypeBuilder<AttributeDefinition> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(a => a.Name).IsRequired().HasMaxLength(100);
        builder.Property(a => a.DefaultValue).HasMaxLength(1000);
        builder.Property(a => a.Formula).HasMaxLength(2000);

        // Store the enum as its name ("Number", "String", ...) rather than
        // an integer - much easier to read when looking at the database
        // directly, and safe to reorder the enum's members later without
        // corrupting stored data.
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);

        // Attribute names must be unique within their ability - this is
        // what lets formulas unambiguously reference "Strength.Score".
        builder.HasIndex(a => new { a.AbilityId, a.Name }).IsUnique();

        builder.HasOne(a => a.Ability)
            .WithMany(ab => ab.Attributes)
            .HasForeignKey(a => a.AbilityId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class EnumOptionConfiguration : IEntityTypeConfiguration<EnumOption>
{
    public void Configure(EntityTypeBuilder<EnumOption> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(e => e.Value).IsRequired().HasMaxLength(100);

        builder.HasOne(e => e.Attribute)
            .WithMany(a => a.EnumOptions)
            .HasForeignKey(e => e.AttributeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(t => t.Name).IsRequired().HasMaxLength(50);

        // Tag names are shared/reused and meant to be case-insensitive
        // ("Combat" and "combat" should be the same tag). This index only
        // enforces uniqueness on the EXACT casing as stored (Postgres's
        // default collation is case-sensitive) - it does NOT by itself
        // stop "Combat" and "combat" from existing as two separate rows.
        // TagsController.Create does a case-insensitive lookup before
        // inserting, which handles this for all normal usage; see the
        // TODO below for the remaining narrow race-condition gap and what
        // a fully airtight fix would need.
        builder.HasIndex(t => t.Name).IsUnique().HasDatabaseName("IX_Tags_Name");
    }
}

// TODO (case-insensitive tag uniqueness): the index above does not yet
// guarantee "Combat" and "combat" can't both exist as separate Tag rows -
// it only prevents two rows with the EXACT same casing. The application
// layer (TagsController.Create) checks case-insensitively before
// inserting, which closes this for all normal usage, but a true
// belt-and-suspenders fix needs either:
//   (a) a Postgres functional unique index on lower("Name") added via a
//       raw SQL migration step (HasIndex(...).HasFilter(...) doesn't
//       cover this; it'd need migrationBuilder.Sql(...) in the generated
//       migration, or an EF "computed column" property), or
//   (b) the citext column type/extension.
// Revisit this once we're running a real migration review pass - flagging
// here rather than guessing at exact EF/Npgsql API shapes without being
// able to compile-verify them in this environment.

public class AbilityDefinitionTagConfiguration : IEntityTypeConfiguration<AbilityDefinitionTag>
{
    public void Configure(EntityTypeBuilder<AbilityDefinitionTag> builder)
    {
        // Composite key - one row per (ability, tag) pair, no separate Id needed.
        builder.HasKey(t => new { t.AbilityDefinitionId, t.TagId });

        builder.HasOne(t => t.AbilityDefinition)
            .WithMany(a => a.Tags)
            .HasForeignKey(t => t.AbilityDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);

        // Deleting a Tag is blocked while any ability still uses it - the
        // owner of the delete action (an admin/cleanup flow, or a user
        // tidying up unused tags) needs to detach it from every ability
        // first. Enforced at the database level so this can't be bypassed
        // by an application bug.
        builder.HasOne(t => t.Tag)
            .WithMany()
            .HasForeignKey(t => t.TagId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Configuration for AbilityLineage. Deliberately does NOT call HasOne/
/// HasForeignKey for ChildId/ParentId - those are plain Guid columns with
/// no FK constraint at all (see the entity's remarks for why). We just
/// index them for the lookups the application needs: "find this ability's
/// parent" (by ChildId) and "find everything copied from this ability /
/// does this ability have any copies" (by ParentId, used both for the
/// lineage-pruning check on delete and for posting download counts).
/// </summary>
public class AbilityLineageConfiguration : IEntityTypeConfiguration<AbilityLineage>
{
    public void Configure(EntityTypeBuilder<AbilityLineage> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.HasIndex(l => l.ChildId);
        builder.HasIndex(l => l.ParentId);
    }
}
