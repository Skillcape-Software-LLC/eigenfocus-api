using System.Data;
using Dapper;
using EigenfocusApi.Models;

namespace EigenfocusApi.Data;

/// <summary>
/// Read-only queries backing the @mention notification poller (<see cref="EigenfocusApi.Notifications.MentionPollingService"/>).
/// This feature never writes to <c>production.sqlite3</c>, so nothing here takes an <see cref="IDbTransaction"/>.
/// </summary>
public static class NotificationRepository
{
    private const string CommentColumns = "id, content, issue_id, author_id, created_at, updated_at";
    private const string UserColumns = "id, alias, locale, timezone, role, created_at";

    /// <summary>Highest existing comment id, or 0 when the table is empty. Seeds the watermark on cold start.</summary>
    public static async Task<long> MaxCommentIdAsync(IDbConnection conn) =>
        await conn.ExecuteScalarAsync<long?>("SELECT MAX(id) FROM issue_comments") ?? 0;

    /// <summary>Comments created after the watermark, oldest first, capped at <paramref name="limit"/>.</summary>
    public static async Task<IReadOnlyList<IssueComment>> LoadCommentsAfterIdAsync(
        IDbConnection conn, long afterId, int limit)
    {
        var rows = await conn.QueryAsync<IssueComment>(
            $@"SELECT {CommentColumns} FROM issue_comments
               WHERE id > @afterId ORDER BY id LIMIT @limit",
            new { afterId, limit });
        return rows.ToList();
    }

    /// <summary>Every user. The table is small; alias matching happens in memory to avoid SQLite collation surprises.</summary>
    public static async Task<IReadOnlyList<User>> LoadAllUsersAsync(IDbConnection conn)
    {
        var rows = await conn.QueryAsync<User>($"SELECT {UserColumns} FROM users ORDER BY alias");
        return rows.ToList();
    }

    /// <summary>
    /// Resolves the email address for a mentioned user by joining to <c>accounts</c>.
    /// This is a narrow, read-only exception to the "do not join accounts" rule, approved
    /// specifically for this feature - see CLAUDE.md "Background Notifications". Email is
    /// never exposed over the public API; this method is only ever called from the poller.
    /// </summary>
    public static async Task<string?> LoadRecipientEmailAsync(IDbConnection conn, long userId) =>
        await conn.ExecuteScalarAsync<string?>(
            @"SELECT a.email FROM users u
              INNER JOIN accounts a ON a.id = u.account_id
              WHERE u.id = @userId",
            new { userId });

    /// <summary>Display names for the project, status, and type an issue points at. Null when the issue row is gone.</summary>
    public static async Task<IssueContext?> LoadIssueContextAsync(IDbConnection conn, long issueId) =>
        await conn.QuerySingleOrDefaultAsync<IssueContext>(
            @"SELECT p.name AS project_name, s.name AS status_name, t.name AS type_name
              FROM issues i
              LEFT JOIN projects p ON p.id = i.project_id
              LEFT JOIN issue_statuses s ON s.id = i.status_id
              LEFT JOIN issue_types t ON t.id = i.type_id
              WHERE i.id = @issueId",
            new { issueId });
}
