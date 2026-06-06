using System.Data;
using Dapper;

namespace EigenfocusApi.Endpoints;

/// <summary>
/// Existence and project-scope checks shared by the write endpoints. Centralized so the
/// validation rules (404 for missing parents, 409 for cross-project references) stay identical.
/// </summary>
internal static class EntityChecks
{
    /// <summary>
    /// Tables that may be passed to <see cref="RowExists"/> / <see cref="BelongsToProject"/>. The table name is
    /// interpolated into SQL, so it is validated against this allowlist to keep that interpolation injection-proof
    /// even if a future caller were to pass a non-literal value.
    /// </summary>
    private static readonly HashSet<string> AllowedTables = new(StringComparer.Ordinal)
    {
        "projects", "issues", "users", "project_groups", "custom_field_definitions",
        "issue_statuses", "issue_types", "issue_labels",
    };

    private static string SafeTable(string table) =>
        AllowedTables.Contains(table) ? table : throw new ArgumentException($"Unknown table '{table}'.", nameof(table));

    /// <summary>Does a <c>projects</c> row with this id exist?</summary>
    public static async Task<bool> ProjectExists(IDbConnection conn, long id, IDbTransaction? tx = null) =>
        await RowExists(conn, "projects", id, tx);

    /// <summary>Does an <c>issues</c> row with this id exist?</summary>
    public static async Task<bool> IssueExists(IDbConnection conn, long id, IDbTransaction? tx = null) =>
        await RowExists(conn, "issues", id, tx);

    /// <summary>Does a <c>users</c> row with this id exist?</summary>
    public static async Task<bool> UserExists(IDbConnection conn, long id, IDbTransaction? tx = null) =>
        await RowExists(conn, "users", id, tx);

    /// <summary>Generic single-row existence check by primary key for the given (allowlisted) table.</summary>
    public static async Task<bool> RowExists(IDbConnection conn, string table, long id, IDbTransaction? tx = null) =>
        await conn.ExecuteScalarAsync<long>(
            $"SELECT COUNT(1) FROM {SafeTable(table)} WHERE id = @id", new { id }, tx) > 0;

    /// <summary>Does the row in <paramref name="table"/> (allowlisted) exist AND belong to <paramref name="projectId"/>?</summary>
    public static async Task<bool> BelongsToProject(IDbConnection conn, string table, long rowId, long projectId, IDbTransaction? tx = null) =>
        await conn.ExecuteScalarAsync<long>(
            $"SELECT COUNT(1) FROM {SafeTable(table)} WHERE id = @rowId AND project_id = @projectId",
            new { rowId, projectId }, tx) > 0;
}
