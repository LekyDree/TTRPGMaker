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

        builder.HasOne(p => p.Owner)
            .WithMany(u => u.Packages)
            .HasForeignKey(p => p.OwnerId)
            .OnDelete(DeleteBehavior.Cascade);

        // Personal package names are unique per user (case-sensitive, like
        // usernames); group package names are unique per group.
        builder.HasIndex(p => new { p.OwnerId, p.Name }).IsUnique().HasFilter("\"GroupId\" IS NULL");
        builder.HasIndex(p => new { p.GroupId, p.Name }).IsUnique().HasFilter("\"GroupId\" IS NOT NULL");

        builder.HasOne(p => p.Group)
            .WithMany()
            .HasForeignKey(p => p.GroupId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t => t.HasCheckConstraint("CK_Packages_Owner", "\"OwnerId\" IS NOT NULL OR \"GroupId\" IS NOT NULL"));

        // Where this came from on the community page. A posting is never
        // hard-deleted once published (deleting one leaves a tombstone), so
        // SetNull only matters for a discarded draft, which nothing can have
        // downloaded anyway.
        builder.HasOne(p => p.OriginPosting)
            .WithMany()
            .HasForeignKey(p => p.OriginPostingId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
