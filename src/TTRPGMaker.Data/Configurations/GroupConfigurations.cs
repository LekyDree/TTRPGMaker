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

public class PlayerSelectionConfiguration : IEntityTypeConfiguration<PlayerSelection>
{
    public void Configure(EntityTypeBuilder<PlayerSelection> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(40);
        builder.Property(s => s.Mode).HasConversion<string>().HasMaxLength(20);

        // One per rule per group, and one per kind per item.
        builder.HasIndex(s => new { s.GroupId, s.Kind }).IsUnique()
            .HasFilter("\"PackageId\" IS NULL AND \"AbilityId\" IS NULL AND \"DefaultCharacterId\" IS NULL")
            .HasDatabaseName("IX_PlayerSelections_GroupId_Kind_Rule");
        builder.HasIndex(s => new { s.PackageId, s.Kind }).IsUnique().HasFilter("\"PackageId\" IS NOT NULL");
        builder.HasIndex(s => new { s.AbilityId, s.Kind }).IsUnique().HasFilter("\"AbilityId\" IS NOT NULL");
        builder.HasIndex(s => new { s.DefaultCharacterId, s.Kind }).IsUnique().HasFilter("\"DefaultCharacterId\" IS NOT NULL");

        builder.HasOne(s => s.Group).WithMany().HasForeignKey(s => s.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(s => s.Package).WithMany().HasForeignKey(s => s.PackageId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(s => s.Ability).WithMany().HasForeignKey(s => s.AbilityId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(s => s.DefaultCharacter).WithMany().HasForeignKey(s => s.DefaultCharacterId).OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t => t.HasCheckConstraint("CK_PlayerSelections_Subject",
            "(CASE WHEN \"PackageId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"AbilityId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"DefaultCharacterId\" IS NULL THEN 0 ELSE 1 END) <= 1"));
    }
}

public class PlayerSelectionRoleConfiguration : IEntityTypeConfiguration<PlayerSelectionRole>
{
    public void Configure(EntityTypeBuilder<PlayerSelectionRole> builder)
    {
        builder.HasKey(r => new { r.SelectionId, r.PlayerRoleId });
        builder.HasIndex(r => r.PlayerRoleId);
        builder.HasOne(r => r.Selection).WithMany(s => s.Roles).HasForeignKey(r => r.SelectionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(r => r.PlayerRole).WithMany().HasForeignKey(r => r.PlayerRoleId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class PlayerSelectionPlayerConfiguration : IEntityTypeConfiguration<PlayerSelectionPlayer>
{
    public void Configure(EntityTypeBuilder<PlayerSelectionPlayer> builder)
    {
        builder.HasKey(p => new { p.SelectionId, p.UserId });
        builder.HasIndex(p => p.UserId);
        builder.HasOne(p => p.Selection).WithMany(s => s.Players).HasForeignKey(p => p.SelectionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
