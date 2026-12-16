using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public void Configure(EntityTypeBuilder<Group> builder)
    {
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(g => g.Name).IsRequired().HasMaxLength(100);
        builder.Property(g => g.Description).HasMaxLength(2000);

        builder.HasIndex(g => g.OwnerId);

        // Account deletion hands the group on first; SetNull is the backstop.
        builder.HasOne(g => g.Owner).WithMany().HasForeignKey(g => g.OwnerId).OnDelete(DeleteBehavior.SetNull);
    }
}

public class GroupMemberConfiguration : IEntityTypeConfiguration<GroupMember>
{
    public void Configure(EntityTypeBuilder<GroupMember> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(m => m.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(m => new { m.GroupId, m.UserId }).IsUnique();
        builder.HasIndex(m => new { m.UserId, m.Status });

        builder.HasOne(m => m.Group).WithMany(g => g.Members).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(m => m.PlayerRole).WithMany().HasForeignKey(m => m.PlayerRoleId).OnDelete(DeleteBehavior.SetNull);

        builder.ToTable(t => t.HasCheckConstraint("CK_GroupMembers_GmSince",
            "(\"Role\" = 'Gm') = (\"GmSince\" IS NOT NULL)"));
    }
}

public class PlayerRoleConfiguration : IEntityTypeConfiguration<PlayerRole>
{
    public void Configure(EntityTypeBuilder<PlayerRole> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(r => r.Name).IsRequired().HasMaxLength(50);

        builder.HasIndex(r => new { r.GroupId, r.Name }).IsUnique();
        builder.HasIndex(r => r.GroupId).IsUnique().HasFilter("\"IsDefault\"")
            .HasDatabaseName("IX_PlayerRoles_GroupId_Default");

        builder.HasOne(r => r.Group).WithMany(g => g.PlayerRoles).HasForeignKey(r => r.GroupId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class GroupInviteConfiguration : IEntityTypeConfiguration<GroupInvite>
{
    public void Configure(EntityTypeBuilder<GroupInvite> builder)
    {
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(i => new { i.GroupId, i.UserId }).IsUnique().HasFilter("\"Status\" = 'Pending'")
            .HasDatabaseName("IX_GroupInvites_GroupId_UserId_Pending");
        builder.HasIndex(i => new { i.UserId, i.Status });

        builder.HasOne(i => i.Group).WithMany().HasForeignKey(i => i.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(i => i.User).WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(i => i.InvitedBy).WithMany().HasForeignKey(i => i.InvitedById).OnDelete(DeleteBehavior.SetNull);
    }
}

public class GroupInviteCodeConfiguration : IEntityTypeConfiguration<GroupInviteCode>
{
    public void Configure(EntityTypeBuilder<GroupInviteCode> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(c => c.Code).IsRequired().HasMaxLength(16);

        builder.HasIndex(c => c.Code).IsUnique();
        builder.HasIndex(c => new { c.GroupId, c.ExpiresAt });

        builder.HasOne(c => c.Group).WithMany().HasForeignKey(c => c.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(c => c.CreatedBy).WithMany().HasForeignKey(c => c.CreatedById).OnDelete(DeleteBehavior.SetNull);
    }
}
