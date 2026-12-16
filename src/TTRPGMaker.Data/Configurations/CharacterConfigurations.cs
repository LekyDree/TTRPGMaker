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
            .OnDelete(DeleteBehavior.SetNull); // deleting the package leaves the character standalone

        // Soft reference to the template this character was created from -
        // if the template is deleted, the character is unaffected.
        builder.HasOne(c => c.DefaultCharacter)
            .WithMany()
            .HasForeignKey(c => c.DefaultCharacterId)
            .OnDelete(DeleteBehavior.SetNull);

        // Where this came from on the community page. A posting is never
        // hard-deleted once published (deleting one leaves a tombstone), so
        // SetNull only matters for a discarded draft, which nothing can have
        // downloaded anyway.
        builder.HasOne(c => c.OriginPosting)
            .WithMany()
            .HasForeignKey(c => c.OriginPostingId)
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
