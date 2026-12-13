using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class AbilityInstanceConfiguration : IEntityTypeConfiguration<AbilityInstance>
{
    public void Configure(EntityTypeBuilder<AbilityInstance> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(a => a.Name).IsRequired().HasMaxLength(100);
        builder.Property(a => a.Description).HasMaxLength(2000);

        builder.Property(a => a.CreatedAt).HasDefaultValueSql("now()");

        // Ability names are unique within a character (case-sensitive) - formulas look abilities up by name.
        builder.HasIndex(a => new { a.CharacterId, a.Name }).IsUnique();

        builder.HasOne(a => a.Character)
            .WithMany(c => c.Abilities)
            .HasForeignKey(a => a.CharacterId)
            .OnDelete(DeleteBehavior.Cascade);

        // Optional: null means uncategorized. Deleting a category deletes
        // the abilities in it, matching default-character templates.
        builder.HasOne(a => a.Category)
            .WithMany(c => c.Abilities)
            .HasForeignKey(a => a.CategoryId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Cascade);

        // Soft reference to the definition this was copied from - but
        // unlike most soft references in this schema, this one blocks
        // deletion of the definition while it's still referenced (the
        // owner has to remove the ability from every character first).
        // This enforces "you can't delete an AbilityDefinition while you
        // still have an instance of it on a character" at the database
        // level.
        builder.HasOne(a => a.Source)
            .WithMany()
            .HasForeignKey(a => a.SourceId)
            .OnDelete(DeleteBehavior.Restrict);

        // The community posting this ability came from, carried over from its definition.
        builder.HasOne(a => a.OriginPosting)
            .WithMany()
            .HasForeignKey(a => a.OriginPostingId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class AttributeInstanceConfiguration : IEntityTypeConfiguration<AttributeInstance>
{
    public void Configure(EntityTypeBuilder<AttributeInstance> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(a => a.Name).IsRequired().HasMaxLength(100);
        builder.Property(a => a.Description).HasMaxLength(2000);
        builder.Property(a => a.Value).HasMaxLength(1000);
        builder.Property(a => a.Formula).HasMaxLength(2000);
        builder.Property(a => a.FormulaError).HasMaxLength(2000);

        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);

        // Attribute names are unique within an ability instance, like on definitions.
        builder.HasIndex(a => new { a.AbilityInstanceId, a.Name }).IsUnique();

        builder.HasOne(a => a.AbilityInstance)
            .WithMany(ai => ai.Attributes)
            .HasForeignKey(a => a.AbilityInstanceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class EnumInstanceOptionConfiguration : IEntityTypeConfiguration<EnumInstanceOption>
{
    public void Configure(EntityTypeBuilder<EnumInstanceOption> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(e => e.Value).IsRequired().HasMaxLength(100);

        builder.HasOne(e => e.AttributeInstance)
            .WithMany(a => a.EnumOptions)
            .HasForeignKey(e => e.AttributeInstanceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// Configuration for the dependency graph edges.
///
/// This entity has two foreign keys pointing at the *same* table
/// (AttributeInstance) - one for the attribute that has the formula
/// (<see cref="AttributeDependency.Dependent"/>) and one for the attribute
/// it references (<see cref="AttributeDependency.DependsOn"/>). EF needs
/// each relationship configured separately with its own inverse navigation
/// (<see cref="AttributeInstance.Dependencies"/> and
/// <see cref="AttributeInstance.Dependents"/> respectively), since it can't
/// infer which FK goes with which navigation when there are two of them.
/// </summary>
public class AttributeDependencyConfiguration : IEntityTypeConfiguration<AttributeDependency>
{
    public void Configure(EntityTypeBuilder<AttributeDependency> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasDefaultValueSql("gen_random_uuid()");

        // Don't allow the same edge to be recorded twice.
        builder.HasIndex(d => new { d.DependentId, d.DependsOnId }).IsUnique();

        // "this.Dependencies" = the attributes I depend on.
        builder.HasOne(d => d.Dependent)
            .WithMany(a => a.Dependencies)
            .HasForeignKey(d => d.DependentId)
            .OnDelete(DeleteBehavior.Cascade);

        // "this.Dependents" = the attributes that depend on me.
        builder.HasOne(d => d.DependsOn)
            .WithMany(a => a.Dependents)
            .HasForeignKey(d => d.DependsOnId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
