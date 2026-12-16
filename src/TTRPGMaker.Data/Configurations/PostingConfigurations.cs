using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

public class PostingConfiguration : IEntityTypeConfiguration<Posting>
{
    public void Configure(EntityTypeBuilder<Posting> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(p => p.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);

        // Copied from the item, so the same limit as ability/package/character names.
        builder.Property(p => p.Name).IsRequired().HasMaxLength(100);
        builder.Property(p => p.Description).HasMaxLength(2000);
        builder.Property(p => p.RemovalNote).HasMaxLength(2000);

        builder.HasOne(p => p.RemovedBySuspension)
            .WithMany()
            .HasForeignKey(p => p.RemovedBySuspensionId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Property(p => p.CreatedAt).HasDefaultValueSql("now()");

        // The posting stays up when its publisher's account is deleted.
        builder.HasOne(p => p.Publisher)
            .WithMany(u => u.Postings)
            .HasForeignKey(p => p.PublisherId)
            .OnDelete(DeleteBehavior.SetNull);

        // Browse filters on kind and status and sorts on these.
        builder.HasIndex(p => new { p.Kind, p.Status, p.LikeCount });
        builder.HasIndex(p => new { p.Kind, p.Status, p.DownloadCount });
        builder.HasIndex(p => new { p.Kind, p.Status, p.PublishedAt });
        builder.HasIndex(p => new { p.Kind, p.Status, p.Name });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Postings_LikeCount", "\"LikeCount\" >= 0");
            t.HasCheckConstraint("CK_Postings_DownloadCount", "\"DownloadCount\" >= 0");
            t.HasCheckConstraint("CK_Postings_CommentCount", "\"CommentCount\" >= 0");
        });
    }
}

public class PostingVersionConfiguration : IEntityTypeConfiguration<PostingVersion>
{
    public void Configure(EntityTypeBuilder<PostingVersion> builder)
    {
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(v => v.Name).IsRequired().HasMaxLength(100);
        builder.Property(v => v.ReleaseNotes).HasMaxLength(2000);
        builder.Property(v => v.Content).HasColumnType("jsonb");
        builder.Property(v => v.Checks).HasColumnType("jsonb");
        builder.Property(v => v.PackageRequirement).HasConversion<string>().HasMaxLength(20);
        builder.Property(v => v.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(v => new { v.PostingId, v.VersionNumber }).IsUnique();

        // At most one pending (unpublished) version per posting.
        builder.HasIndex(v => v.PostingId)
            .IsUnique()
            .HasFilter("\"PublishedAt\" IS NULL")
            .HasDatabaseName("IX_PostingVersions_PostingId_Pending");

        builder.HasOne(v => v.Posting)
            .WithMany(p => p.Versions)
            .HasForeignKey(v => v.PostingId)
            .OnDelete(DeleteBehavior.Cascade);

        // Published postings are never hard-deleted, so this only matters for drafts.
        builder.HasOne(v => v.RequiredPackagePosting)
            .WithMany()
            .HasForeignKey(v => v.RequiredPackagePostingId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public class PostingLikeConfiguration : IEntityTypeConfiguration<PostingLike>
{
    public void Configure(EntityTypeBuilder<PostingLike> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(l => l.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(l => new { l.UserId, l.PostingId }).IsUnique();
        builder.HasIndex(l => new { l.PostingId, l.CreatedAt });

        builder.HasOne(l => l.User)
            .WithMany(u => u.PostingLikes)
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(l => l.Posting)
            .WithMany(p => p.Likes)
            .HasForeignKey(l => l.PostingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PostingDownloadConfiguration : IEntityTypeConfiguration<PostingDownload>
{
    public void Configure(EntityTypeBuilder<PostingDownload> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(d => d.CreatedAt).HasDefaultValueSql("now()");

        // One per (user, posting). Rows of deleted users have a null UserId,
        // which Postgres treats as distinct, so they never clash.
        builder.HasIndex(d => new { d.UserId, d.PostingId }).IsUnique();
        builder.HasIndex(d => new { d.PostingId, d.CreatedAt });

        // Kept (with no user) when the account is deleted, so the count stays true.
        builder.HasOne(d => d.User)
            .WithMany()
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(d => d.Posting)
            .WithMany(p => p.Downloads)
            .HasForeignKey(d => d.PostingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class PostingCollaboratorConfiguration : IEntityTypeConfiguration<PostingCollaborator>
{
    public void Configure(EntityTypeBuilder<PostingCollaborator> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.InvitedAt).HasDefaultValueSql("now()");

        builder.HasIndex(c => new { c.PostingId, c.UserId }).IsUnique();
        builder.HasIndex(c => new { c.UserId, c.Status });

        builder.HasOne(c => c.Posting)
            .WithMany(p => p.Collaborators)
            .HasForeignKey(c => c.PostingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(c => c.User)
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>
/// CreditedUserId and ViaPostingId deliberately have no foreign keys: credits
/// must survive any deletion (see <see cref="PostingCredit"/>).
/// </summary>
public class PostingCreditConfiguration : IEntityTypeConfiguration<PostingCredit>
{
    public void Configure(EntityTypeBuilder<PostingCredit> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(c => c.Role).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(c => new { c.PostingId, c.CreditedUserId, c.ViaPostingId }).IsUnique();
        builder.HasIndex(c => new { c.ViaPostingId, c.CreditedUserId });

        builder.HasOne(c => c.Posting)
            .WithMany(p => p.Credits)
            .HasForeignKey(c => c.PostingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>No foreign keys: lineage must survive any deletion (see <see cref="PostingLineage"/>).</summary>
public class PostingLineageConfiguration : IEntityTypeConfiguration<PostingLineage>
{
    public void Configure(EntityTypeBuilder<PostingLineage> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.HasIndex(l => new { l.ChildPostingId, l.ParentPostingId }).IsUnique();
        builder.HasIndex(l => l.ParentPostingId);
    }
}

public class PostingTagConfiguration : IEntityTypeConfiguration<PostingTag>
{
    public void Configure(EntityTypeBuilder<PostingTag> builder)
    {
        builder.HasKey(t => new { t.PostingId, t.TagId });
        builder.HasIndex(t => t.TagId);

        builder.HasOne(t => t.Posting)
            .WithMany(p => p.Tags)
            .HasForeignKey(t => t.PostingId)
            .OnDelete(DeleteBehavior.Cascade);

        // Like ability tags: a tag in use can't be deleted.
        builder.HasOne(t => t.Tag)
            .WithMany()
            .HasForeignKey(t => t.TagId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(n => n.Type).HasConversion<string>().HasMaxLength(40);
        builder.Property(n => n.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(n => new { n.UserId, n.CreatedAt });

        builder.HasOne(n => n.User)
            .WithMany(u => u.Notifications)
            .HasForeignKey(n => n.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Published postings are never hard-deleted; a discarded draft takes its invites with it.
        builder.HasOne(n => n.Posting)
            .WithMany()
            .HasForeignKey(n => n.PostingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(n => n.Actor)
            .WithMany()
            .HasForeignKey(n => n.ActorId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(n => n.Comment)
            .WithMany()
            .HasForeignKey(n => n.CommentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(n => n.Reply)
            .WithMany()
            .HasForeignKey(n => n.ReplyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(n => n.Note).HasMaxLength(2000);

        builder.HasOne(n => n.Suspension)
            .WithMany()
            .HasForeignKey(n => n.SuspensionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(n => n.Appeal)
            .WithMany()
            .HasForeignKey(n => n.AppealId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(n => n.Group)
            .WithMany()
            .HasForeignKey(n => n.GroupId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t => t.HasCheckConstraint("CK_Notifications_Count", "\"Count\" >= 1"));
    }
}

public class CommentConfiguration : IEntityTypeConfiguration<Comment>
{
    public void Configure(EntityTypeBuilder<Comment> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(c => c.Body).HasMaxLength(5000);
        builder.Property(c => c.RemovalNote).HasMaxLength(2000);

        builder.HasOne(c => c.RemovedBySuspension)
            .WithMany()
            .HasForeignKey(c => c.RemovedBySuspensionId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Property(c => c.CreatedAt).HasDefaultValueSql("now()");

        // Each level of a thread is listed (and sorted) on its own.
        builder.HasIndex(c => new { c.PostingId, c.ParentId, c.CreatedAt });
        builder.HasIndex(c => new { c.PostingId, c.ParentId, c.LikeCount });
        builder.HasIndex(c => c.ParentId);
        builder.HasIndex(c => c.AuthorId);

        builder.HasOne(c => c.Posting)
            .WithMany(p => p.Comments)
            .HasForeignKey(c => c.PostingId)
            .OnDelete(DeleteBehavior.Cascade);

        // Replies go with their parent (used when a posting's comments are all deleted).
        builder.HasOne(c => c.Parent)
            .WithMany(c => c.Replies)
            .HasForeignKey(c => c.ParentId)
            .OnDelete(DeleteBehavior.Cascade);

        // A deleted account's comments stay, shown as "Deleted user".
        builder.HasOne(c => c.Author)
            .WithMany()
            .HasForeignKey(c => c.AuthorId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Comments_LikeCount", "\"LikeCount\" >= 0");
            t.HasCheckConstraint("CK_Comments_ReplyCount", "\"ReplyCount\" >= 0");
            // A live comment has a body; a deleted placeholder has none.
            t.HasCheckConstraint("CK_Comments_Body", "(\"DeletedAt\" IS NULL) = (\"Body\" IS NOT NULL)");
        });
    }
}

public class CommentLikeConfiguration : IEntityTypeConfiguration<CommentLike>
{
    public void Configure(EntityTypeBuilder<CommentLike> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(l => l.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(l => new { l.UserId, l.CommentId }).IsUnique();
        builder.HasIndex(l => l.CommentId);

        builder.HasOne(l => l.User)
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(l => l.Comment)
            .WithMany()
            .HasForeignKey(l => l.CommentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class NotificationTimerConfiguration : IEntityTypeConfiguration<NotificationTimer>
{
    public void Configure(EntityTypeBuilder<NotificationTimer> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(t => t.Type).HasConversion<string>().HasMaxLength(40);

        builder.HasIndex(t => new { t.UserId, t.Type, t.SubjectId }).IsUnique();
        builder.HasIndex(t => t.WindowEndsAt);

        builder.HasOne(t => t.User)
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(t => t.Posting)
            .WithMany()
            .HasForeignKey(t => t.PostingId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(t => t.Comment)
            .WithMany()
            .HasForeignKey(t => t.CommentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
