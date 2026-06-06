using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;
using EigenfocusApi.Models;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers issue-type write endpoints (per project): create, partial-update, and guarded delete (409 while issues use the type).</summary>
public static class IssueTypeEndpoints
{
    private const string DefaultHexColor = "#464555";

    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/projects/{projectId:long}/types", CreateType);
        api.MapPut("/types/{id:long}", UpdateType);
        api.MapDelete("/types/{id:long}", DeleteType);
    }

    private static async Task<IResult> CreateType(long projectId, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetString(body, "name", out var name) || string.IsNullOrWhiteSpace(name))
            return ApiResults.BadRequest("name is required.");

        var isDefault = JsonBody.TryGetBool(body, "default", out var d) && d.HasValue && d.Value;
        // hex_color is NOT NULL in the schema; default it when the caller omits one.
        var hexColor = JsonBody.TryGetString(body, "hexColor", out var hc) && !string.IsNullOrWhiteSpace(hc)
            ? hc
            : DefaultHexColor;

        using var conn = factory.Create();
        if (!await EntityChecks.ProjectExists(conn, projectId))
            return ApiResults.NotFound($"Project {projectId} does not exist.");

        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO issue_types (name, project_id, ""default"", hex_color, created_at, updated_at)
              VALUES (@name, @projectId, @isDefault, @hexColor, @now, @now) RETURNING id",
            new { name, projectId, isDefault, hexColor, now });

        var type = await LoadType(conn, newId);
        return Results.Created($"/api/types/{newId}", type);
    }

    private static async Task<IResult> UpdateType(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "issue_types", id))
            return ApiResults.NotFound($"Type {id} does not exist.");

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
        if (JsonBody.TryGetProperty(body, "default", out var defaultProp))
        {
            if (!JsonBody.TryReadBool(defaultProp, out var isDefault) || isDefault is null)
                return ApiResults.BadRequest("default must be a boolean.");
            updates.Add(@"""default"" = @isDefault");
            p.Add("isDefault", isDefault.Value);
        }
        if (JsonBody.TryGetProperty(body, "hexColor", out var hexProp))
        {
            if (hexProp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(hexProp.GetString()))
                return ApiResults.BadRequest("hexColor cannot be blank.");
            updates.Add("hex_color = @hexColor");
            p.Add("hexColor", hexProp.GetString());
        }

        if (updates.Count > 0)
        {
            updates.Add("updated_at = @now");
            p.Add("now", DateTime.UtcNow);
            await conn.ExecuteAsync($"UPDATE issue_types SET {string.Join(", ", updates)} WHERE id = @id", p);
        }

        var type = await LoadType(conn, id);
        return Results.Ok(type);
    }

    private static async Task<IResult> DeleteType(long id, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "issue_types", id))
            return ApiResults.NotFound($"Type {id} does not exist.");

        var inUse = await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM issues WHERE type_id = @id", new { id });
        if (inUse > 0)
            return ApiResults.Conflict($"Type {id} is used by {inUse} issue(s); reassign them first.");

        await conn.ExecuteAsync("DELETE FROM issue_types WHERE id = @id", new { id });
        return Results.NoContent();
    }

    private static async Task<IssueType> LoadType(IDbConnection conn, long id) =>
        await conn.QuerySingleAsync<IssueType>(
            @"SELECT id, name, project_id, ""default"", hex_color FROM issue_types WHERE id = @id", new { id });
}
