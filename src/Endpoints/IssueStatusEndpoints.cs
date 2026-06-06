using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;
using EigenfocusApi.Models;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers issue-status write endpoints (per project): create, partial-update, and guarded delete (409 while issues use the status).</summary>
public static class IssueStatusEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/projects/{projectId:long}/statuses", CreateStatus);
        api.MapPut("/statuses/{id:long}", UpdateStatus);
        api.MapDelete("/statuses/{id:long}", DeleteStatus);
    }

    private static async Task<IResult> CreateStatus(long projectId, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetString(body, "name", out var name) || string.IsNullOrWhiteSpace(name))
            return ApiResults.BadRequest("name is required.");

        var initial = JsonBody.TryGetBool(body, "initial", out var i) && i.HasValue && i.Value;
        var final = JsonBody.TryGetBool(body, "final", out var f) && f.HasValue && f.Value;

        using var conn = factory.Create();
        if (!await EntityChecks.ProjectExists(conn, projectId))
            return ApiResults.NotFound($"Project {projectId} does not exist.");

        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO issue_statuses (name, project_id, initial, final, created_at, updated_at)
              VALUES (@name, @projectId, @initial, @final, @now, @now) RETURNING id",
            new { name, projectId, initial, final, now });

        var status = await LoadStatus(conn, newId);
        return Results.Created($"/api/statuses/{newId}", status);
    }

    private static async Task<IResult> UpdateStatus(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "issue_statuses", id))
            return ApiResults.NotFound($"Status {id} does not exist.");

        var updates = new List<string>();
        var p = new DynamicParameters();
        p.Add("id", id);

        if (JsonBody.TryGetProperty(body, "name", out var nameProp))
        {
            if (nameProp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(nameProp.GetString()))
                return ApiResults.BadRequest("name cannot be blank.");
            updates.Add("name = @name");
            p.Add("name", nameProp.GetString());
        }
        if (JsonBody.TryGetProperty(body, "initial", out var initialProp))
        {
            if (!JsonBody.TryReadBool(initialProp, out var initial) || initial is null)
                return ApiResults.BadRequest("initial must be a boolean.");
            updates.Add("initial = @initial");
            p.Add("initial", initial.Value);
        }
        if (JsonBody.TryGetProperty(body, "final", out var finalProp))
        {
            if (!JsonBody.TryReadBool(finalProp, out var final) || final is null)
                return ApiResults.BadRequest("final must be a boolean.");
            updates.Add("final = @final");
            p.Add("final", final.Value);
        }

        if (updates.Count > 0)
        {
            updates.Add("updated_at = @now");
            p.Add("now", DateTime.UtcNow);
            await conn.ExecuteAsync($"UPDATE issue_statuses SET {string.Join(", ", updates)} WHERE id = @id", p);
        }

        var status = await LoadStatus(conn, id);
        return Results.Ok(status);
    }

    private static async Task<IResult> DeleteStatus(long id, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "issue_statuses", id))
            return ApiResults.NotFound($"Status {id} does not exist.");

        var inUse = await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM issues WHERE status_id = @id", new { id });
        if (inUse > 0)
            return ApiResults.Conflict($"Status {id} is used by {inUse} issue(s); reassign them first.");

        await conn.ExecuteAsync("DELETE FROM issue_statuses WHERE id = @id", new { id });
        return Results.NoContent();
    }

    private static async Task<IssueStatus> LoadStatus(IDbConnection conn, long id) =>
        await conn.QuerySingleAsync<IssueStatus>(
            "SELECT id, name, project_id, initial, final FROM issue_statuses WHERE id = @id", new { id });
}
