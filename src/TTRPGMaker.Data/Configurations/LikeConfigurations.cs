using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class AbilityLikeConfiguration : IEntityTypeConfiguration<AbilityLike>
{
    public void Configure(EntityTypeBuilder<AbilityLike> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(l => l.CreatedAt).HasDefaultValueSql("now()");

        // One like per (user, posting) pair.
        builder.HasIndex(l => new { l.UserId, l.PostingId }).IsUnique();

        builder.HasOne(l => l.User)
            .WithMany(u => u.AbilityLikes)
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(l => l.Posting)
            .WithMany(p => p.Likes)
            .HasForeignKey(l => l.PostingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PackageLikeConfiguration : IEntityTypeConfiguration<PackageLike>
{
    public void Configure(EntityTypeBuilder<PackageLike> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(l => l.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(l => new { l.UserId, l.PostingId }).IsUnique();

        builder.HasOne(l => l.User)
            .WithMany(u => u.PackageLikes)
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(l => l.Posting)
            .WithMany(p => p.Likes)
            .HasForeignKey(l => l.PostingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class CharacterLikeConfiguration : IEntityTypeConfiguration<CharacterLike>
{
    public void Configure(EntityTypeBuilder<CharacterLike> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(l => l.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(l => new { l.UserId, l.PostingId }).IsUnique();

        builder.HasOne(l => l.User)
            .WithMany(u => u.CharacterLikes)
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(l => l.Posting)
            .WithMany(p => p.Likes)
            .HasForeignKey(l => l.PostingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
