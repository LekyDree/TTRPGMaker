using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class CharacterConfiguration : IEntityTypeConfiguration<Character>
{
    public void Configure(EntityTypeBuilder<Character> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(c => c.Name).IsRequired().HasMaxLength(100);

        builder.Property(c => c.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(c => c.UpdatedAt).HasDefaultValueSql("now()");

        // OwnerId is nullable: null means this is a frozen, ownerless copy
        // referenced only by a CharacterPosting. For rows that DO have an
        // owner, deleting that user cascades - these are private working
        // copies, not the published article.
        builder.HasOne(c => c.Owner)
            .WithMany(u => u.Characters)
            .HasForeignKey(c => c.OwnerId)
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict, not cascade: a package shouldn't be deletable while
        // characters still depend on it. The package owner would need to
        // deal with those characters first (or we add an "archive" concept
        // later) - this just stops an accidental delete from wiping out
        // other users' characters.
        // Optional (standalone characters have no package).
        builder.HasOne(c => c.Package)
            .WithMany(p => p.Characters)
            .HasForeignKey(c => c.PackageId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        // Soft reference to the template this character was created from -
        // if the template is deleted, the character is unaffected.
        builder.HasOne(c => c.DefaultCharacter)
            .WithMany()
            .HasForeignKey(c => c.DefaultCharacterId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class CharacterCategoryConfiguration : IEntityTypeConfiguration<CharacterCategory>
{
    public void Configure(EntityTypeBuilder<CharacterCategory> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(c => c.Name).IsRequired().HasMaxLength(100);

        // Category names are unique within a character (case-sensitive).
        builder.HasIndex(c => new { c.CharacterId, c.Name }).IsUnique();

        builder.HasOne(c => c.Character)
            .WithMany(ch => ch.Categories)
            .HasForeignKey(c => c.CharacterId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class CharacterShareConfiguration : IEntityTypeConfiguration<CharacterShare>
{
    public void Configure(EntityTypeBuilder<CharacterShare> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(s => s.Permission).HasConversion<string>().HasMaxLength(10);
        builder.Property(s => s.CreatedAt).HasDefaultValueSql("now()");

        // One permission record per (character, user) pair.
        builder.HasIndex(s => new { s.CharacterId, s.UserId }).IsUnique();

        builder.HasOne(s => s.Character)
            .WithMany(c => c.Shares)
            .HasForeignKey(s => s.CharacterId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.User)
            .WithMany(u => u.CharacterShares)
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// See <see cref="AbilityLineageConfiguration"/> remarks - same reasoning,
/// no FK constraint on ChildId/ParentId.
/// </summary>
public class CharacterLineageConfiguration : IEntityTypeConfiguration<CharacterLineage>
{
    public void Configure(EntityTypeBuilder<CharacterLineage> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.HasIndex(l => l.ChildId);
        builder.HasIndex(l => l.ParentId);
    }
}
