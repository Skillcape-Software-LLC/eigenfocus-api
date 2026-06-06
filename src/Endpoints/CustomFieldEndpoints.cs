using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;
using EigenfocusApi.Models;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers custom-field write endpoints: global definition CRUD plus per-project attach/layout/detach links.</summary>
public static class CustomFieldEndpoints
{
    private const string LinkColumns =
        "id, project_id, custom_field_definition_id, position, col_span_size, created_at, updated_at";

    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        // Global custom-field definitions
        api.MapPost("/custom-field-definitions", CreateDefinition);
        api.MapPut("/custom-field-definitions/{id:long}", UpdateDefinition);
        api.MapDelete("/custom-field-definitions/{id:long}", DeleteDefinition);

        // Per-project links (attach / configure layout / detach)
        api.MapPost("/projects/{projectId:long}/custom-fields", AttachField);
        api.MapPut("/projects/{projectId:long}/custom-fields/{linkId:long}", UpdateLink);
        api.MapDelete("/projects/{projectId:long}/custom-fields/{linkId:long}", DetachField);
    }

    private static async Task<IResult> CreateDefinition(JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetString(body, "type", out var type) || string.IsNullOrWhiteSpace(type))
            return ApiResults.BadRequest("type is required.");
        if (!JsonBody.TryGetString(body, "name", out var name) || string.IsNullOrWhiteSpace(name))
            return ApiResults.BadRequest("name is required.");

        if (!TryReadSettings(body, out var settings, out var error))
            return ApiResults.BadRequest(error!);

        using var conn = factory.Create();
        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO custom_field_definitions (""type"", name, settings, created_at, updated_at)
              VALUES (@type, @name, @settings, @now, @now) RETURNING id",
            new { type, name, settings, now });

        var definition = await CustomFieldRepository.LoadDefinitionByIdAsync(conn, newId);
        return Results.Created($"/api/custom-field-definitions/{newId}", definition);
    }

    private static async Task<IResult> UpdateDefinition(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "custom_field_definitions", id))
            return ApiResults.NotFound($"Custom field definition {id} does not exist.");

        var updates = new List<string>();
        var p = new DynamicParameters();
        p.Add("id", id);

        if (JsonBody.TryGetProperty(body, "type", out var typeProp))
        {
            if (typeProp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(typeProp.GetString()))
                return ApiResults.BadRequest("type cannot be blank.");
            updates.Add(@"""type"" = @type");
            p.Add("type", typeProp.GetString());
        }
        if (JsonBody.TryGetProperty(body, "name", out var nameProp))
        {
            if (nameProp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(nameProp.GetString()))
                return ApiResults.BadRequest("name cannot be blank.");
            updates.Add("name = @name");
            p.Add("name", nameProp.GetString());
        }
        if (JsonBody.TryGetProperty(body, "settings", out var settingsProp))
        {
            if (settingsProp.ValueKind != JsonValueKind.Object)
                return ApiResults.BadRequest("settings must be a JSON object.");
            updates.Add("settings = @settings");
            p.Add("settings", settingsProp.GetRawText());
        }

        if (updates.Count > 0)
        {
            updates.Add("updated_at = @now");
            p.Add("now", DateTime.UtcNow);
            await conn.ExecuteAsync($"UPDATE custom_field_definitions SET {string.Join(", ", updates)} WHERE id = @id", p);
        }

        var definition = await CustomFieldRepository.LoadDefinitionByIdAsync(conn, id);
        return Results.Ok(definition);
    }

    private static async Task<IResult> DeleteDefinition(long id, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.RowExists(conn, "custom_field_definitions", id))
            return ApiResults.NotFound($"Custom field definition {id} does not exist.");

        var linkCount = await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM project_custom_field_links WHERE custom_field_definition_id = @id", new { id });
        if (linkCount > 0)
            return ApiResults.Conflict($"Custom field definition {id} is attached to {linkCount} project(s); detach it first.");

        await conn.ExecuteAsync("DELETE FROM custom_field_definitions WHERE id = @id", new { id });
        return Results.NoContent();
    }

    private static async Task<IResult> AttachField(long projectId, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetLong(body, "customFieldDefinitionId", out var definitionId) || definitionId is null)
            return ApiResults.BadRequest("customFieldDefinitionId is required.");

        var colSpanSize = JsonBody.TryGetLong(body, "colSpanSize", out var cs) && cs.HasValue ? cs.Value : 1L;
        if (colSpanSize < 1)
            return ApiResults.BadRequest("colSpanSize must be a positive integer.");

        using var conn = factory.Create();
        if (!await EntityChecks.ProjectExists(conn, projectId))
            return ApiResults.NotFound($"Project {projectId} does not exist.");
        if (!await EntityChecks.RowExists(conn, "custom_field_definitions", definitionId.Value))
            return ApiResults.Conflict($"customFieldDefinitionId {definitionId} does not exist.");

        var alreadyLinked = await conn.ExecuteScalarAsync<long>(
            @"SELECT COUNT(1) FROM project_custom_field_links
              WHERE project_id = @projectId AND custom_field_definition_id = @definitionId",
            new { projectId, definitionId = definitionId.Value });
        if (alreadyLinked > 0)
            return ApiResults.Conflict($"Definition {definitionId} is already attached to project {projectId}.");

        var nextPosition = (await conn.ExecuteScalarAsync<long?>(
            "SELECT MAX(position) FROM project_custom_field_links WHERE project_id = @projectId",
            new { projectId }) ?? 0L) + 1;

        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO project_custom_field_links
                (project_id, custom_field_definition_id, position, col_span_size, created_at, updated_at)
              VALUES (@projectId, @definitionId, @position, @colSpanSize, @now, @now) RETURNING id",
            new { projectId, definitionId = definitionId.Value, position = nextPosition, colSpanSize, now });

        var link = await LoadLink(conn, newId);
        return Results.Created($"/api/projects/{projectId}/custom-fields/{newId}", link);
    }

    private static async Task<IResult> UpdateLink(long projectId, long linkId, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        if (!await LinkBelongsToProject(conn, linkId, projectId))
            return ApiResults.NotFound($"Custom field link {linkId} does not exist on project {projectId}.");

        var updates = new List<string>();
        var p = new DynamicParameters();
        p.Add("id", linkId);

        if (JsonBody.TryGetProperty(body, "colSpanSize", out var csProp))
        {
            if (!JsonBody.TryReadLong(csProp, out var cs) || cs is null || cs.Value < 1)
                return ApiResults.BadRequest("colSpanSize must be a positive integer.");
            updates.Add("col_span_size = @colSpanSize");
            p.Add("colSpanSize", cs.Value);
        }
        if (JsonBody.TryGetProperty(body, "position", out var posProp))
        {
            if (!JsonBody.TryReadLong(posProp, out var pos))
                return ApiResults.BadRequest("position must be a number or null.");
            updates.Add("position = @position");
            p.Add("position", pos);
        }

        if (updates.Count > 0)
        {
            updates.Add("updated_at = @now");
            p.Add("now", DateTime.UtcNow);
            await conn.ExecuteAsync($"UPDATE project_custom_field_links SET {string.Join(", ", updates)} WHERE id = @id", p);
        }

        var link = await LoadLink(conn, linkId);
        return Results.Ok(link);
    }

    private static async Task<IResult> DetachField(long projectId, long linkId, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await LinkBelongsToProject(conn, linkId, projectId))
            return ApiResults.NotFound($"Custom field link {linkId} does not exist on project {projectId}.");

        await conn.ExecuteAsync("DELETE FROM project_custom_field_links WHERE id = @id", new { id = linkId });
        return Results.NoContent();
    }

    private static bool TryReadSettings(JsonElement body, out string settings, out string? error)
    {
        settings = "{}";
        error = null;
        if (!JsonBody.TryGetProperty(body, "settings", out var prop))
            return true;
        if (prop.ValueKind != JsonValueKind.Object)
        {
            error = "settings must be a JSON object.";
            return false;
        }
        settings = prop.GetRawText();
        return true;
    }

    private static async Task<bool> LinkBelongsToProject(IDbConnection conn, long linkId, long projectId) =>
        await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM project_custom_field_links WHERE id = @linkId AND project_id = @projectId",
            new { linkId, projectId }) > 0;

    private static async Task<ProjectCustomFieldLink> LoadLink(IDbConnection conn, long id) =>
        await conn.QuerySingleAsync<ProjectCustomFieldLink>(
            $"SELECT {LinkColumns} FROM project_custom_field_links WHERE id = @id", new { id });
}
