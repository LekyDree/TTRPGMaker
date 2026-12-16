using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class DefaultCharacterConfiguration : IEntityTypeConfiguration<DefaultCharacter>
{
    public void Configure(EntityTypeBuilder<DefaultCharacter> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(d => d.Name).IsRequired().HasMaxLength(100);
        builder.Property(d => d.Description).HasMaxLength(2000);

        // Template names are unique within a package (case-sensitive).
        builder.HasIndex(d => new { d.PackageId, d.Name }).IsUnique();

        builder.HasOne(d => d.Package)
            .WithMany(p => p.DefaultCharacters)
            .HasForeignKey(d => d.PackageId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(d => d.AddedBy)
            .WithMany()
            .HasForeignKey(d => d.AddedById)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class DefaultCharacterCategoryConfiguration : IEntityTypeConfiguration<DefaultCharacterCategory>
{
    public void Configure(EntityTypeBuilder<DefaultCharacterCategory> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(c => c.Name).IsRequired().HasMaxLength(100);

        // Category names are unique within a template (case-sensitive).
        builder.HasIndex(c => new { c.DefaultCharacterId, c.Name }).IsUnique();

        builder.HasOne(c => c.DefaultCharacter)
            .WithMany(d => d.Categories)
            .HasForeignKey(c => c.DefaultCharacterId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class DefaultCharacterAbilityConfiguration : IEntityTypeConfiguration<DefaultCharacterAbility>
{
    public void Configure(EntityTypeBuilder<DefaultCharacterAbility> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasDefaultValueSql("gen_random_uuid()");

        // An ability appears at most once per template.
        builder.HasIndex(a => new { a.DefaultCharacterId, a.AbilityId }).IsUnique();

        builder.HasOne(a => a.DefaultCharacter)
            .WithMany(d => d.Abilities)
            .HasForeignKey(a => a.DefaultCharacterId)
            .OnDelete(DeleteBehavior.Cascade);

        // Optional: null means uncategorized. Deleting a category removes
        // the entries in it from the template.
        builder.HasOne(a => a.Category)
            .WithMany(c => c.Abilities)
            .HasForeignKey(a => a.CategoryId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Cascade);

        // If the underlying ability definition is deleted, remove it from
        // any default-character templates that included it. There's no
        // inverse navigation collection on AbilityDefinition for this -
        // a template doesn't need to be reachable "from" an ability.
        builder.HasOne(a => a.Ability)
            .WithMany()
            .HasForeignKey(a => a.AbilityId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
