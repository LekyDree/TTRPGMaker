using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class PackageConfiguration : IEntityTypeConfiguration<Package>
{
    public void Configure(EntityTypeBuilder<Package> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(p => p.Name).IsRequired().HasMaxLength(100);
        builder.Property(p => p.Description).HasMaxLength(2000);

        builder.Property(p => p.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(p => p.UpdatedAt).HasDefaultValueSql("now()");

        // OwnerId is nullable: null means this is a frozen, ownerless copy
        // referenced only by a PackagePosting. For rows that DO have an
        // owner, deleting that user cascades - these are private working
        // copies, not the published article.
        builder.HasOne(p => p.Owner)
            .WithMany(u => u.Packages)
            .HasForeignKey(p => p.OwnerId)
            .OnDelete(DeleteBehavior.Cascade);

        // Package names are unique per user (case-sensitive, like usernames).
        // Ownerless frozen copies have a NULL OwnerId, so they're exempt.
        builder.HasIndex(p => new { p.OwnerId, p.Name }).IsUnique();
    }
}

/// <summary>
/// See <see cref="Configurations.AbilityLineageConfiguration"/> remarks -
/// same reasoning, no FK constraint on ChildId/ParentId.
/// </summary>
public class PackageLineageConfiguration : IEntityTypeConfiguration<PackageLineage>
{
    public void Configure(EntityTypeBuilder<PackageLineage> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.HasIndex(l => l.ChildId);
        builder.HasIndex(l => l.ParentId);
    }
}
