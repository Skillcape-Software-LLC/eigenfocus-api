using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;
using EigenfocusApi.Models;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers project write endpoints: create, partial-update, archive, and unarchive (no hard delete — archive is terminal).</summary>
public static class ProjectEndpoints
{
    private const string ProjectColumns =
        "id, name, archived_at, time_tracking_enabled, open_to_all_users, group_id, created_at, updated_at";

    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/projects", CreateProject);
        api.MapPut("/projects/{id:long}", UpdateProject);
        api.MapPost("/projects/{id:long}/archive", ArchiveProject);
        api.MapPost("/projects/{id:long}/unarchive", UnarchiveProject);
    }

    private static async Task<IResult> CreateProject(JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        if (!JsonBody.TryGetString(body, "name", out var name) || string.IsNullOrWhiteSpace(name))
            return ApiResults.BadRequest("name is required.");

        var timeTrackingEnabled = JsonBody.TryGetBool(body, "timeTrackingEnabled", out var tt) && tt.HasValue ? tt.Value : true;
        var openToAllUsers = JsonBody.TryGetBool(body, "openToAllUsers", out var ou) && ou.HasValue ? ou.Value : true;
        JsonBody.TryGetLong(body, "groupId", out var groupId);

        using var conn = factory.Create();

        if (groupId.HasValue && !await EntityChecks.RowExists(conn, "project_groups", groupId.Value))
            return ApiResults.Conflict($"groupId {groupId} does not exist.");

        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO projects
                (name, time_tracking_enabled, open_to_all_users, group_id, created_at, updated_at)
              VALUES (@name, @timeTrackingEnabled, @openToAllUsers, @groupId, @now, @now)
              RETURNING id",
            new { name, timeTrackingEnabled, openToAllUsers, groupId, now });

        var project = await LoadProject(conn, newId);
        return Results.Created($"/api/projects/{newId}", project);
    }

    private static async Task<IResult> UpdateProject(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        if (!await EntityChecks.ProjectExists(conn, id))
            return ApiResults.NotFound($"Project {id} does not exist.");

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
        if (JsonBody.TryGetProperty(body, "timeTrackingEnabled", out var ttProp))
        {
            if (!JsonBody.TryReadBool(ttProp, out var tt) || tt is null)
                return ApiResults.BadRequest("timeTrackingEnabled must be a boolean.");
            updates.Add("time_tracking_enabled = @timeTrackingEnabled");
            p.Add("timeTrackingEnabled", tt.Value);
        }
        if (JsonBody.TryGetProperty(body, "openToAllUsers", out var ouProp))
        {
            if (!JsonBody.TryReadBool(ouProp, out var ou) || ou is null)
                return ApiResults.BadRequest("openToAllUsers must be a boolean.");
            updates.Add("open_to_all_users = @openToAllUsers");
            p.Add("openToAllUsers", ou.Value);
        }
        if (JsonBody.TryGetProperty(body, "groupId", out var groupProp))
        {
            if (!JsonBody.TryReadLong(groupProp, out var groupId))
                return ApiResults.BadRequest("groupId must be a number or null.");
            if (groupId.HasValue && !await EntityChecks.RowExists(conn, "project_groups", groupId.Value))
                return ApiResults.Conflict($"groupId {groupId} does not exist.");
            updates.Add("group_id = @groupId");
            p.Add("groupId", groupId);
        }

        if (updates.Count > 0)
        {
            updates.Add("updated_at = @now");
            p.Add("now", DateTime.UtcNow);
            await conn.ExecuteAsync($"UPDATE projects SET {string.Join(", ", updates)} WHERE id = @id", p);
        }

        var project = await LoadProject(conn, id);
        return Results.Ok(project);
    }

    private static async Task<IResult> ArchiveProject(long id, IDbConnectionFactory factory) =>
        await SetArchivedAt(id, factory, DateTime.UtcNow);

    private static async Task<IResult> UnarchiveProject(long id, IDbConnectionFactory factory) =>
        await SetArchivedAt(id, factory, null);

    private static async Task<IResult> SetArchivedAt(long id, IDbConnectionFactory factory, DateTime? value)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.ProjectExists(conn, id))
            return ApiResults.NotFound($"Project {id} does not exist.");

        await conn.ExecuteAsync(
            "UPDATE projects SET archived_at = @value, updated_at = @now WHERE id = @id",
            new { id, value, now = DateTime.UtcNow });

        var project = await LoadProject(conn, id);
        return Results.Ok(project);
    }

    private static async Task<Project> LoadProject(IDbConnection conn, long id) =>
        await conn.QuerySingleAsync<Project>(
            $"SELECT {ProjectColumns} FROM projects WHERE id = @id", new { id });
}
