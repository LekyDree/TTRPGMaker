using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasDefaultValueSql("gen_random_uuid()");

        // SHA-256 hex digest is always 64 characters.
        builder.Property(t => t.TokenHash).IsRequired().HasMaxLength(64);

        builder.Property(t => t.CreatedAt).HasDefaultValueSql("now()");

        // We look up a refresh token by its hash on every refresh call -
        // needs to be fast, and also needs to be unique (collisions would
        // mean we can't tell two tokens apart).
        builder.HasIndex(t => t.TokenHash).IsUnique();

        // If a user is deleted, their refresh tokens are meaningless -
        // delete them too rather than leaving orphaned rows.
        builder.HasOne(t => t.User)
            .WithMany(u => u.RefreshTokens)
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
