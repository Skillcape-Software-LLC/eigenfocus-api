using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;
using EigenfocusApi.Models;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers project-group write endpoints: create, rename, and guarded delete (409 while projects reference the group).</summary>
public static class ProjectGroupEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/project-groups", CreateProjectGroup);
        api.MapPut("/project-groups/{id:long}", UpdateProjectGroup);
        api.MapDelete("/project-groups/{id:long}", DeleteProjectGroup);
    }

    private static async Task<IResult> CreateProjectGroup(JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetString(body, "name", out var name) || string.IsNullOrWhiteSpace(name))
            return ApiResults.BadRequest("name is required.");

        using var conn = factory.Create();
        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO project_groups (name, created_at, updated_at)
              VALUES (@name, @now, @now) RETURNING id",
            new { name, now });

        var group = await LoadGroup(conn, newId);
        return Results.Created($"/api/project-groups/{newId}", group);
    }

    private static async Task<IResult> UpdateProjectGroup(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetString(body, "name", out var name) || string.IsNullOrWhiteSpace(name))
            return ApiResults.BadRequest("name is required.");

        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "project_groups", id))
            return ApiResults.NotFound($"Project group {id} does not exist.");

        await conn.ExecuteAsync(
            "UPDATE project_groups SET name = @name, updated_at = @now WHERE id = @id",
            new { name, now = DateTime.UtcNow, id });

        var group = await LoadGroup(conn, id);
        return Results.Ok(group);
    }

    private static async Task<IResult> DeleteProjectGroup(long id, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "project_groups", id))
            return ApiResults.NotFound($"Project group {id} does not exist.");

        var memberCount = await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM projects WHERE group_id = @id", new { id });
        if (memberCount > 0)
            return ApiResults.Conflict($"Project group {id} still has {memberCount} project(s); reassign them first.");

        await conn.ExecuteAsync("DELETE FROM project_groups WHERE id = @id", new { id });
        return Results.NoContent();
    }

    private static async Task<ProjectGroup> LoadGroup(IDbConnection conn, long id) =>
        await conn.QuerySingleAsync<ProjectGroup>(
            "SELECT id, name, created_at, updated_at FROM project_groups WHERE id = @id", new { id });
}
