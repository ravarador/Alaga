using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data;

/// <summary>What SQL Server said when a save failed.</summary>
public static class SqlErrors
{
    /// <summary>
    /// The SQL Server error number behind a failed save, or null. A deadlock comes wrapped once
    /// more, by the execution strategy, as a transient failure.
    /// </summary>
    public static int? NumberOf(Exception e) => e switch
    {
        DbUpdateException { InnerException: SqlException sql } => sql.Number,
        InvalidOperationException { InnerException: DbUpdateException { InnerException: SqlException sql } } => sql.Number,
        _ => null,
    };
}
