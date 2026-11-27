namespace Hrms.Web.Data.Migrations;

/// <summary>
/// Data fixes inside migrations go through <see cref="Deferred"/>. In a SQL script
/// (<c>dotnet ef migrations script</c>), SQL Server compiles a whole batch before running it, so a
/// statement that uses a column added or renamed earlier in the same migration fails with "Invalid
/// column name". Wrapped in EXEC, the statement is compiled only when it runs. Applying migrations
/// from the app is unaffected either way.
/// </summary>
internal static class MigrationSql
{
    public static string Deferred(string sql) => $"EXEC(N'{sql.Replace("'", "''")}')";
}
