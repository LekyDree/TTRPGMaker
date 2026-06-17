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

        // If the owning user is deleted, their ability definitions go with them.
        builder.HasOne(a => a.Owner)
            .WithMany(u => u.AbilityDefinitions)
            .HasForeignKey(a => a.OwnerId)
            .OnDelete(DeleteBehavior.Cascade);

        // PackageId is just a "tag" - if the package is deleted, the
        // ability stays (it remains in the owner's personal library), it
        // just stops belonging to that package.
        builder.HasOne(a => a.Package)
            .WithMany(p => p.AbilityDefinitions)
            .HasForeignKey(a => a.PackageId)
            .OnDelete(DeleteBehavior.SetNull);

        // SourceId is a soft "copied from" reference. If the original
        // community ability is deleted, copies remain - they just lose the
        // "update available" link.
        builder.HasOne(a => a.Source)
            .WithMany(a => a.Copies)
            .HasForeignKey(a => a.SourceId)
            .OnDelete(DeleteBehavior.SetNull);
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
