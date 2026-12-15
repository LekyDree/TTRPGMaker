using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class ReportConfiguration : IEntityTypeConfiguration<Report>
{
    public void Configure(EntityTypeBuilder<Report> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(r => r.Reason).HasConversion<string>().HasMaxLength(30);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Details).HasMaxLength(1000);
        builder.Property(r => r.CommentBody).HasMaxLength(5000);
        builder.Property(r => r.ReportedUsername).HasMaxLength(32);
        builder.Property(r => r.CreatedAt).HasDefaultValueSql("now()");

        // One report per user per item, ever (withdrawing deletes the row).
        builder.HasIndex(r => new { r.ReporterId, r.PostingId })
            .IsUnique()
            .HasFilter("\"CommentId\" IS NULL")
            .HasDatabaseName("IX_Reports_ReporterId_PostingId_Posting");
        builder.HasIndex(r => new { r.ReporterId, r.CommentId })
            .IsUnique()
            .HasFilter("\"CommentId\" IS NOT NULL")
            .HasDatabaseName("IX_Reports_ReporterId_CommentId_Comment");

        builder.HasIndex(r => new { r.Status, r.CreatedAt });
        builder.HasIndex(r => r.PostingId);
        builder.HasIndex(r => r.CommentId);
        builder.HasIndex(r => r.ReportedUserId);

        builder.HasOne(r => r.Reporter).WithMany().HasForeignKey(r => r.ReporterId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(r => r.ReportedUser).WithMany().HasForeignKey(r => r.ReportedUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(r => r.ResolvedBy).WithMany().HasForeignKey(r => r.ResolvedById).OnDelete(DeleteBehavior.SetNull);

        // Reported postings are published, and published postings are never hard-deleted.
        builder.HasOne(r => r.Posting).WithMany().HasForeignKey(r => r.PostingId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class AppealConfiguration : IEntityTypeConfiguration<Appeal>
{
    public void Configure(EntityTypeBuilder<Appeal> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Text).IsRequired().HasMaxLength(2000);
        builder.Property(a => a.DecisionNote).HasMaxLength(2000);
        builder.Property(a => a.CreatedAt).HasDefaultValueSql("now()");

        // One appeal per suspension. (Items: one per removal, checked in code.)
        builder.HasIndex(a => a.SuspensionId).IsUnique().HasFilter("\"SuspensionId\" IS NOT NULL");
        builder.HasIndex(a => new { a.Status, a.CreatedAt });
        builder.HasIndex(a => a.PostingId);
        builder.HasIndex(a => a.CommentId);
        builder.HasIndex(a => a.UserId);

        builder.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(a => a.Posting).WithMany().HasForeignKey(a => a.PostingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.Suspension).WithMany().HasForeignKey(a => a.SuspensionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(a => a.DecidedBy).WithMany().HasForeignKey(a => a.DecidedById).OnDelete(DeleteBehavior.SetNull);

        builder.ToTable(t => t.HasCheckConstraint("CK_Appeals_Subject", "(\"SuspensionId\" IS NULL) <> (\"PostingId\" IS NULL)"));
    }
}

public class SuspensionConfiguration : IEntityTypeConfiguration<Suspension>
{
    public void Configure(EntityTypeBuilder<Suspension> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Reason).HasMaxLength(2000);
        builder.Property(s => s.LiftNote).HasMaxLength(2000);
        builder.Property(s => s.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(s => new { s.UserId, s.LiftedAt });

        builder.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(s => s.CreatedBy).WithMany().HasForeignKey(s => s.CreatedById).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(s => s.LiftedBy).WithMany().HasForeignKey(s => s.LiftedById).OnDelete(DeleteBehavior.SetNull);
    }
}

public class ModerationActionConfiguration : IEntityTypeConfiguration<ModerationAction>
{
    public void Configure(EntityTypeBuilder<ModerationAction> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(a => a.Note).HasMaxLength(2000);
        builder.Property(a => a.Details).HasMaxLength(200);
        builder.Property(a => a.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(a => a.UserId);
        builder.HasIndex(a => a.PostingId);
        builder.HasIndex(a => a.CommentId);

        builder.HasOne(a => a.Admin).WithMany().HasForeignKey(a => a.AdminId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(a => a.Posting).WithMany().HasForeignKey(a => a.PostingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.Suspension).WithMany().HasForeignKey(a => a.SuspensionId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(a => a.Appeal).WithMany().HasForeignKey(a => a.AppealId).OnDelete(DeleteBehavior.SetNull);
    }
}
