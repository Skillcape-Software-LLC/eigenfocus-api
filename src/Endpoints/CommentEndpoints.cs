using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;
using EigenfocusApi.Models;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers issue-comment write endpoints: create, update, and delete (each maintains the issues.comments_count counter cache).</summary>
public static class CommentEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/issues/{issueId:long}/comments", CreateComment);
        api.MapPut("/issues/{issueId:long}/comments/{id:long}", UpdateComment);
        api.MapDelete("/issues/{issueId:long}/comments/{id:long}", DeleteComment);
    }

    private static async Task<IResult> CreateComment(
        long issueId,
        JsonElement body,
        IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        if (!JsonBody.TryGetString(body, "content", out var content) || string.IsNullOrWhiteSpace(content))
            return ApiResults.BadRequest("content is required.");

        if (!JsonBody.TryGetLong(body, "authorId", out var authorId) || authorId is null)
            return ApiResults.BadRequest("authorId is required.");

        using var conn = factory.Create();

        if (!await EntityChecks.IssueExists(conn, issueId))
            return ApiResults.NotFound($"Issue {issueId} does not exist.");
        if (!await EntityChecks.UserExists(conn, authorId.Value))
            return ApiResults.Conflict($"authorId {authorId} does not exist.");

        using var tx = conn.BeginTransaction();
        var now = DateTime.UtcNow;

        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO issue_comments (content, issue_id, author_id, created_at, updated_at)
              VALUES (@content, @issueId, @authorId, @now, @now)
              RETURNING id",
            new { content, issueId, authorId = authorId.Value, now }, tx);

        await conn.ExecuteAsync(
            "UPDATE issues SET comments_count = comments_count + 1, updated_at = @now WHERE id = @issueId",
            new { issueId, now }, tx);

        tx.Commit();

        var comment = await LoadComment(conn, newId);
        return Results.Created($"/api/issues/{issueId}/comments/{newId}", comment);
    }

    private static async Task<IResult> UpdateComment(
        long issueId,
        long id,
        JsonElement body,
        IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        if (!JsonBody.TryGetString(body, "content", out var content) || string.IsNullOrWhiteSpace(content))
            return ApiResults.BadRequest("content is required.");

        using var conn = factory.Create();
        if (!await CommentBelongsToIssue(conn, id, issueId))
            return ApiResults.NotFound($"Comment {id} does not exist on issue {issueId}.");

        var now = DateTime.UtcNow;
        await conn.ExecuteAsync(
            "UPDATE issue_comments SET content = @content, updated_at = @now WHERE id = @id",
            new { content, now, id });

        var comment = await LoadComment(conn, id);
        return Results.Ok(comment);
    }

    private static async Task<IResult> DeleteComment(
        long issueId,
        long id,
        IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await CommentBelongsToIssue(conn, id, issueId))
            return ApiResults.NotFound($"Comment {id} does not exist on issue {issueId}.");

        using var tx = conn.BeginTransaction();
        var now = DateTime.UtcNow;

        await conn.ExecuteAsync("DELETE FROM issue_comments WHERE id = @id", new { id }, tx);
        await conn.ExecuteAsync(
            @"UPDATE issues SET comments_count = MAX(comments_count - 1, 0), updated_at = @now
              WHERE id = @issueId",
            new { issueId, now }, tx);

        tx.Commit();
        return Results.NoContent();
    }

    private static async Task<IssueComment> LoadComment(IDbConnection conn, long id) =>
        await conn.QuerySingleAsync<IssueComment>(
            @"SELECT id, content, issue_id, author_id, created_at, updated_at
              FROM issue_comments WHERE id = @id",
            new { id });

    private static async Task<bool> CommentBelongsToIssue(IDbConnection conn, long id, long issueId) =>
        await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM issue_comments WHERE id = @id AND issue_id = @issueId",
            new { id, issueId }) > 0;
}
