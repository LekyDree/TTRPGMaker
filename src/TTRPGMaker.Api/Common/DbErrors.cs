using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TTRPGMaker.Api.Common;

/// <summary>
/// Recognizes specific PostgreSQL failures inside a <see cref="DbUpdateException"/>,
/// so a controller can turn the ones that mean "this request lost a race with
/// another" into a proper 409/404 instead of letting them surface as a 500.
/// Anything else is left alone, so genuine failures are never hidden.
/// </summary>
public static class DbErrors
{
    // PostgreSQL error codes: https://www.postgresql.org/docs/current/errcodes-appendix.html
    private const string UniqueViolation = "23505";
    private const string ForeignKeyViolation = "23503";

    /// <summary>A unique index or primary key rejected the row - e.g. two identical requests arrived at once.</summary>
    public static bool IsUniqueViolation(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: UniqueViolation };

    /// <summary>A foreign key rejected the change - e.g. deleting a row that something else still references.</summary>
    public static bool IsForeignKeyViolation(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: ForeignKeyViolation };

    /// <summary>
    /// The same check for bulk statements (ExecuteDelete/ExecuteUpdate), which
    /// throw the PostgresException directly instead of wrapping it.
    /// </summary>
    public static bool IsForeignKeyViolation(this PostgresException exception) =>
        exception.SqlState == ForeignKeyViolation;
}
