using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class AbilityPostingConfiguration : IEntityTypeConfiguration<AbilityPosting>
{
    public void Configure(EntityTypeBuilder<AbilityPosting> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.CreatedAt).HasDefaultValueSql("now()");

        // If the publisher's account is deleted, the posting stays up -
        // it just loses its publisher attribution (shows as e.g.
        // "Deleted User"). Hard-deleting a user never takes down content
        // they've published.
        builder.HasOne(p => p.Publisher)
            .WithMany(u => u.AbilityPostings)
            .HasForeignKey(p => p.PublisherId)
            .OnDelete(DeleteBehavior.SetNull);

        // The posted ability is a frozen, ownerless copy that exists only
        // for this posting to point at - nothing else references it, so
        // deleting the posting deletes the copy too. One posting per
        // posted ability (a frozen copy is never shared between postings).
        builder.HasOne(p => p.PostedAbility)
            .WithOne(a => a.Posting)
            .HasForeignKey<AbilityPosting>(p => p.PostedAbilityId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.PostedAbilityId).IsUnique();
    }
}

public class PackagePostingConfiguration : IEntityTypeConfiguration<PackagePosting>
{
    public void Configure(EntityTypeBuilder<PackagePosting> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.CreatedAt).HasDefaultValueSql("now()");

        builder.HasOne(p => p.Publisher)
            .WithMany(u => u.PackagePostings)
            .HasForeignKey(p => p.PublisherId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(p => p.PostedPackage)
            .WithOne(pkg => pkg.Posting)
            .HasForeignKey<PackagePosting>(p => p.PostedPackageId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.PostedPackageId).IsUnique();
    }
}

public class CharacterPostingConfiguration : IEntityTypeConfiguration<CharacterPosting>
{
    public void Configure(EntityTypeBuilder<CharacterPosting> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.CreatedAt).HasDefaultValueSql("now()");

        builder.HasOne(p => p.Publisher)
            .WithMany(u => u.CharacterPostings)
            .HasForeignKey(p => p.PublisherId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(p => p.PostedCharacter)
            .WithOne(c => c.Posting)
            .HasForeignKey<CharacterPosting>(p => p.PostedCharacterId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.PostedCharacterId).IsUnique();
    }
}
