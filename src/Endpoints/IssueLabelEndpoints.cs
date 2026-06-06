using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;
using EigenfocusApi.Models;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers issue-label write endpoints (per project): create (unique title per project), partial-update, and delete (cascades label links).</summary>
public static class IssueLabelEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/projects/{projectId:long}/labels", CreateLabel);
        api.MapPut("/labels/{id:long}", UpdateLabel);
        api.MapDelete("/labels/{id:long}", DeleteLabel);
    }

    private static async Task<IResult> CreateLabel(long projectId, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetString(body, "title", out var title) || string.IsNullOrWhiteSpace(title))
            return ApiResults.BadRequest("title is required.");

        JsonBody.TryGetString(body, "hexColor", out var hexColor);

        using var conn = factory.Create();
        if (!await EntityChecks.ProjectExists(conn, projectId))
            return ApiResults.NotFound($"Project {projectId} does not exist.");
        if (await TitleExistsInProject(conn, projectId, title!, excludeId: null))
            return ApiResults.Conflict($"A label titled '{title}' already exists in project {projectId}.");

        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO issue_labels (title, project_id, hex_color, created_at, updated_at)
              VALUES (@title, @projectId, @hexColor, @now, @now) RETURNING id",
            new { title, projectId, hexColor, now });

        var label = await LoadLabel(conn, newId);
        return Results.Created($"/api/labels/{newId}", label);
    }

    private static async Task<IResult> UpdateLabel(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        var projectId = await conn.QuerySingleOrDefaultAsync<long?>(
            "SELECT project_id FROM issue_labels WHERE id = @id", new { id });
        if (projectId is null)
            return ApiResults.NotFound($"Label {id} does not exist.");

        var updates = new List<string>();
        var p = new DynamicParameters();
        p.Add("id", id);

        if (JsonBody.TryGetProperty(body, "title", out var titleProp))
        {
            if (titleProp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(titleProp.GetString()))
                return ApiResults.BadRequest("title cannot be blank.");
            var title = titleProp.GetString()!;
            if (await TitleExistsInProject(conn, projectId.Value, title, excludeId: id))
                return ApiResults.Conflict($"A label titled '{title}' already exists in project {projectId.Value}.");
            updates.Add("title = @title");
            p.Add("title", title);
        }
        if (JsonBody.TryGetProperty(body, "hexColor", out var hexProp))
        {
            if (!JsonBody.TryReadString(hexProp, out var hexColor))
                return ApiResults.BadRequest("hexColor must be a string or null.");
            updates.Add("hex_color = @hexColor");
            p.Add("hexColor", hexColor);
        }

        if (updates.Count > 0)
        {
            updates.Add("updated_at = @now");
            p.Add("now", DateTime.UtcNow);
            await conn.ExecuteAsync($"UPDATE issue_labels SET {string.Join(", ", updates)} WHERE id = @id", p);
        }

        var label = await LoadLabel(conn, id);
        return Results.Ok(label);
    }

    private static async Task<IResult> DeleteLabel(long id, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "issue_labels", id))
            return ApiResults.NotFound($"Label {id} does not exist.");

        using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("DELETE FROM issue_label_links WHERE issue_label_id = @id", new { id }, tx);
        await conn.ExecuteAsync("DELETE FROM issue_labels WHERE id = @id", new { id }, tx);
        tx.Commit();

        return Results.NoContent();
    }

    private static async Task<bool> TitleExistsInProject(IDbConnection conn, long projectId, string title, long? excludeId)
    {
        var sql =
            @"SELECT COUNT(1) FROM issue_labels
              WHERE project_id = @projectId AND title = @title COLLATE NOCASE"
            + (excludeId.HasValue ? " AND id <> @excludeId" : string.Empty);
        return await conn.ExecuteScalarAsync<long>(sql, new { projectId, title, excludeId }) > 0;
    }

    private static async Task<IssueLabel> LoadLabel(IDbConnection conn, long id) =>
        await conn.QuerySingleAsync<IssueLabel>(
            "SELECT id, title, project_id, hex_color FROM issue_labels WHERE id = @id", new { id });
}
