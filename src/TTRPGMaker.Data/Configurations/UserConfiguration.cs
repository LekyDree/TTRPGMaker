using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data.Configurations;

/// <summary>
/// EF Core mapping for <see cref="User"/>.
///
/// A few patterns introduced here that we'll reuse for every entity:
///
/// <list type="bullet">
/// <item><c>HasDefaultValueSql("gen_random_uuid()")</c> - lets PostgreSQL
/// generate the UUID for <c>Id</c> itself (Postgres 13+ has
/// <c>gen_random_uuid()</c> built in), rather than generating it in C#.
/// Either approach works; doing it in the database means it's still set
/// even for rows inserted outside of EF.</item>
///
/// <item><c>HasDefaultValueSql("now()")</c> - same idea for
/// <c>CreatedAt</c> timestamps.</item>
///
/// <item><c>HasMaxLength(...)</c> - without this, EF/Npgsql maps
/// <c>string</c> to an unbounded <c>text</c> column. Setting explicit
/// lengths gives PostgreSQL a chance to validate input size and makes the
/// schema self-documenting.</item>
///
/// <item><c>HasIndex(...).IsUnique()</c> - enforces uniqueness at the
/// database level, not just in application code.</item>
/// </list>
/// </summary>
public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).HasDefaultValueSql("gen_random_uuid()");

        builder.Property(u => u.Username).IsRequired().HasMaxLength(32);
        builder.Property(u => u.Email).IsRequired().HasMaxLength(256);
        builder.Property(u => u.PasswordHash).IsRequired();

        builder.Property(u => u.CreatedAt).HasDefaultValueSql("now()");

        // Defaults are set on the entity (Sometimes, Sometimes, off), not in the database.
        builder.Property(u => u.PostNotifications).HasConversion<string>().HasMaxLength(20);
        builder.Property(u => u.CommentNotifications).HasConversion<string>().HasMaxLength(20);

        // Usernames and emails must be unique across all users. Usernames are
        // case-sensitive ("Bob" and "bob" are different accounts). Emails are
        // not: they're always stored trimmed and lowercase (AuthController
        // normalizes them before saving), so this unique index only has to
        // compare exact strings to be case-insensitive in effect.
        builder.HasIndex(u => u.Username).IsUnique();
        builder.HasIndex(u => u.Email).IsUnique();

        // Backstop for the rule above: the database itself refuses an email
        // that isn't already lowercase, so a bug in application code can't
        // let "Bob@Example.com" and "bob@example.com" coexist.
        builder.ToTable(t => t.HasCheckConstraint("CK_Users_Email_Lowercase", "\"Email\" = lower(\"Email\")"));
    }
}
