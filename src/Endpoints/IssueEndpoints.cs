using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Data;

namespace EigenfocusApi.Endpoints;

/// <summary>Registers issue write endpoints: create, update, custom-fields merge, finish/unfinish, archive/unarchive, delete, reorder, and label attach/detach.</summary>
public static class IssueEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/projects/{projectId:long}/issues", CreateIssue);
        api.MapPut("/issues/{id:long}", UpdateIssue);
        api.MapPatch("/issues/{id:long}/custom-fields", UpdateCustomFields);
        api.MapPost("/issues/{id:long}/finish", FinishIssue);
        api.MapPost("/issues/{id:long}/unfinish", UnfinishIssue);
        api.MapPost("/issues/{id:long}/archive", ArchiveIssue);
        api.MapPost("/issues/{id:long}/unarchive", UnarchiveIssue);
        api.MapDelete("/issues/{id:long}", DeleteIssue);
        api.MapPost("/issues/{id:long}/move", MoveIssue);
        api.MapPost("/issues/{id:long}/labels", AddIssueLabel);
        api.MapDelete("/issues/{id:long}/labels/{labelId:long}", RemoveIssueLabel);
    }

    private static async Task<IResult> CreateIssue(
        long projectId,
        JsonElement body,
        IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        if (!JsonBody.TryGetString(body, "title", out var title) || string.IsNullOrWhiteSpace(title))
            return ApiResults.BadRequest("title is required.");

        if (!JsonBody.TryGetLong(body, "statusId", out var statusId) || statusId is null)
            return ApiResults.BadRequest("statusId is required.");
        if (!JsonBody.TryGetLong(body, "typeId", out var typeId) || typeId is null)
            return ApiResults.BadRequest("typeId is required.");

        JsonBody.TryGetString(body, "description", out var description);
        JsonBody.TryGetLong(body, "assigneeId", out var assigneeId);
        JsonBody.TryGetLong(body, "parentId", out var parentId);
        JsonBody.TryGetDate(body, "dueDate", out var dueDate);
        JsonBody.TryGetDate(body, "startDate", out var startDate);
        JsonBody.TryGetDate(body, "endDate", out var endDate);
        var labelIds = ReadLabelIds(body);

        using var conn = factory.Create();

        if (!await EntityChecks.ProjectExists(conn, projectId))
            return ApiResults.NotFound($"Project {projectId} does not exist.");
        if (!await EntityChecks.BelongsToProject(conn, "issue_statuses", statusId.Value, projectId))
            return ApiResults.Conflict($"statusId {statusId} does not belong to project {projectId}.");
        if (!await EntityChecks.BelongsToProject(conn, "issue_types", typeId.Value, projectId))
            return ApiResults.Conflict($"typeId {typeId} does not belong to project {projectId}.");
        if (assigneeId.HasValue && !await EntityChecks.UserExists(conn, assigneeId.Value))
            return ApiResults.Conflict($"assigneeId {assigneeId} does not exist.");
        foreach (var labelId in labelIds)
        {
            if (!await EntityChecks.BelongsToProject(conn, "issue_labels", labelId, projectId))
                return ApiResults.Conflict($"labelId {labelId} does not belong to project {projectId}.");
        }

        using var tx = conn.BeginTransaction();

        var nextRank = await conn.ExecuteScalarAsync<long?>(
            "SELECT MAX(rank) FROM issues WHERE project_id = @projectId",
            new { projectId }, tx) ?? 0L;
        nextRank += 1;

        var now = DateTime.UtcNow;
        var newId = await conn.ExecuteScalarAsync<long>(
            @"INSERT INTO issues
                (title, description, project_id, status_id, type_id, assignee_id, parent_id,
                 rank, due_date, start_date, end_date, custom_fields, comments_count,
                 created_at, updated_at)
              VALUES
                (@title, @description, @projectId, @statusId, @typeId, @assigneeId, @parentId,
                 @rank, @dueDate, @startDate, @endDate, '{}', 0,
                 @now, @now)
              RETURNING id",
            new
            {
                title,
                description,
                projectId,
                statusId,
                typeId,
                assigneeId,
                parentId,
                rank = nextRank,
                dueDate,
                startDate,
                endDate,
                now,
            }, tx);

        if (labelIds.Count > 0)
        {
            await conn.ExecuteAsync(
                @"INSERT INTO issue_label_links (issue_id, issue_label_id, created_at, updated_at)
                  VALUES (@issueId, @labelId, @now, @now)",
                labelIds.Select(labelId => new { issueId = newId, labelId, now }),
                tx);
        }

        tx.Commit();

        var issue = await IssueRepository.LoadByIdAsync(conn, newId);
        return Results.Created($"/api/issues/{newId}", issue);
    }

    private static async Task<IResult> UpdateIssue(
        long id,
        JsonElement body,
        IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        var projectIdNullable = await conn.QuerySingleOrDefaultAsync<long?>(
            "SELECT project_id FROM issues WHERE id = @id",
            new { id });
        if (projectIdNullable is null)
            return ApiResults.NotFound($"Issue {id} does not exist.");
        var projectId = projectIdNullable.Value;

        var updates = new List<string>();
        var p = new DynamicParameters();
        p.Add("id", id);

        if (JsonBody.TryGetProperty(body, "title", out var titleProp))
        {
            if (titleProp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(titleProp.GetString()))
                return ApiResults.BadRequest("title cannot be blank.");
            updates.Add("title = @title");
            p.Add("title", titleProp.GetString());
        }
        if (JsonBody.TryGetProperty(body, "description", out var descProp))
        {
            updates.Add("description = @description");
            p.Add("description", descProp.ValueKind == JsonValueKind.Null ? null : descProp.GetString());
        }
        if (JsonBody.TryGetProperty(body, "statusId", out var statusProp))
        {
            if (!JsonBody.TryReadLong(statusProp, out var statusId) || statusId is null)
                return ApiResults.BadRequest("statusId must be a number.");
            if (!await EntityChecks.BelongsToProject(conn, "issue_statuses", statusId.Value, projectId))
                return ApiResults.Conflict($"statusId {statusId} does not belong to project {projectId}.");
            updates.Add("status_id = @statusId");
            p.Add("statusId", statusId.Value);
        }
        if (JsonBody.TryGetProperty(body, "typeId", out var typeProp))
        {
            if (!JsonBody.TryReadLong(typeProp, out var typeId) || typeId is null)
                return ApiResults.BadRequest("typeId must be a number.");
            if (!await EntityChecks.BelongsToProject(conn, "issue_types", typeId.Value, projectId))
                return ApiResults.Conflict($"typeId {typeId} does not belong to project {projectId}.");
            updates.Add("type_id = @typeId");
            p.Add("typeId", typeId.Value);
        }
        if (JsonBody.TryGetProperty(body, "assigneeId", out var assigneeProp))
        {
            if (!JsonBody.TryReadLong(assigneeProp, out var assigneeId))
                return ApiResults.BadRequest("assigneeId must be a number or null.");
            if (assigneeId.HasValue && !await EntityChecks.UserExists(conn, assigneeId.Value))
                return ApiResults.Conflict($"assigneeId {assigneeId} does not exist.");
            updates.Add("assignee_id = @assigneeId");
            p.Add("assigneeId", assigneeId);
        }
        if (JsonBody.TryGetProperty(body, "dueDate", out var dueProp))
        {
            if (!JsonBody.TryReadDate(dueProp, out var dueDate))
                return ApiResults.BadRequest("dueDate must be a date string or null.");
            updates.Add("due_date = @dueDate");
            p.Add("dueDate", dueDate);
        }
        if (JsonBody.TryGetProperty(body, "startDate", out var startProp))
        {
            if (!JsonBody.TryReadDate(startProp, out var startDate))
                return ApiResults.BadRequest("startDate must be a date string or null.");
            updates.Add("start_date = @startDate");
            p.Add("startDate", startDate);
        }
        if (JsonBody.TryGetProperty(body, "endDate", out var endProp))
        {
            if (!JsonBody.TryReadDate(endProp, out var endDate))
                return ApiResults.BadRequest("endDate must be a date string or null.");
            updates.Add("end_date = @endDate");
            p.Add("endDate", endDate);
        }

        var hasLabelIds = JsonBody.TryGetProperty(body, "labelIds", out var labelIdsProp);
        List<long>? newLabelIds = null;
        if (hasLabelIds)
        {
            if (labelIdsProp.ValueKind != JsonValueKind.Array)
                return ApiResults.BadRequest("labelIds must be an array.");
            newLabelIds = new List<long>();
            foreach (var el in labelIdsProp.EnumerateArray())
            {
                if (!JsonBody.TryReadLong(el, out var labelId) || labelId is null)
                    return ApiResults.BadRequest("labelIds entries must be numbers.");
                if (!await EntityChecks.BelongsToProject(conn, "issue_labels", labelId.Value, projectId))
                    return ApiResults.Conflict($"labelId {labelId} does not belong to project {projectId}.");
                newLabelIds.Add(labelId.Value);
            }
        }

        var now = DateTime.UtcNow;
        using var tx = conn.BeginTransaction();

        if (updates.Count > 0)
        {
            updates.Add("updated_at = @now");
            p.Add("now", now);
            await conn.ExecuteAsync(
                $"UPDATE issues SET {string.Join(", ", updates)} WHERE id = @id",
                p, tx);
        }

        if (hasLabelIds && newLabelIds is not null)
        {
            var current = (await conn.QueryAsync<long>(
                "SELECT issue_label_id FROM issue_label_links WHERE issue_id = @id",
                new { id }, tx)).ToHashSet();
            var desired = newLabelIds.ToHashSet();

            var toAdd = desired.Except(current).ToList();
            var toRemove = current.Except(desired).ToList();

            if (toRemove.Count > 0)
            {
                await conn.ExecuteAsync(
                    "DELETE FROM issue_label_links WHERE issue_id = @id AND issue_label_id IN @ids",
                    new { id, ids = toRemove }, tx);
            }
            if (toAdd.Count > 0)
            {
                await conn.ExecuteAsync(
                    @"INSERT INTO issue_label_links (issue_id, issue_label_id, created_at, updated_at)
                      VALUES (@issueId, @labelId, @now, @now)",
                    toAdd.Select(labelId => new { issueId = id, labelId, now }),
                    tx);
            }
        }

        tx.Commit();

        var issue = await IssueRepository.LoadByIdAsync(conn, id);
        return Results.Ok(issue);
    }

    private static async Task<IResult> UpdateCustomFields(
        long id,
        JsonElement body,
        IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");

        using var conn = factory.Create();
        var rawCurrent = await conn.QuerySingleOrDefaultAsync<string?>(
            "SELECT custom_fields FROM issues WHERE id = @id",
            new { id });
        if (rawCurrent is null && !await EntityChecks.IssueExists(conn, id))
            return ApiResults.NotFound($"Issue {id} does not exist.");

        var merged = MergeCustomFields(rawCurrent, body);
        var now = DateTime.UtcNow;
        await conn.ExecuteAsync(
            "UPDATE issues SET custom_fields = @merged, updated_at = @now WHERE id = @id",
            new { id, merged, now });

        var issue = await IssueRepository.LoadByIdAsync(conn, id);
        return Results.Ok(issue);
    }

    private static async Task<IResult> FinishIssue(long id, IDbConnectionFactory factory) =>
        await SetTimestampColumn(id, factory, "finished_at", DateTime.UtcNow);

    private static async Task<IResult> UnfinishIssue(long id, IDbConnectionFactory factory) =>
        await SetTimestampColumn(id, factory, "finished_at", null);

    private static async Task<IResult> ArchiveIssue(long id, IDbConnectionFactory factory) =>
        await SetTimestampColumn(id, factory, "archived_at", DateTime.UtcNow);

    private static async Task<IResult> UnarchiveIssue(long id, IDbConnectionFactory factory) =>
        await SetTimestampColumn(id, factory, "archived_at", null);

    /// <summary>
    /// Sets a nullable timestamp column (<c>finished_at</c> / <c>archived_at</c>) on an issue and returns the hydrated issue.
    /// The column name is a fixed internal literal — never caller-supplied — so string interpolation here is safe.
    /// </summary>
    private static async Task<IResult> SetTimestampColumn(long id, IDbConnectionFactory factory, string column, DateTime? value)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.IssueExists(conn, id))
            return ApiResults.NotFound($"Issue {id} does not exist.");

        var now = DateTime.UtcNow;
        await conn.ExecuteAsync(
            $"UPDATE issues SET {column} = @value, updated_at = @now WHERE id = @id",
            new { id, value, now });

        var issue = await IssueRepository.LoadByIdAsync(conn, id);
        return Results.Ok(issue);
    }

    private static async Task<IResult> DeleteIssue(long id, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.IssueExists(conn, id))
            return ApiResults.NotFound($"Issue {id} does not exist.");

        // Run the precondition checks inside the transaction so a concurrent Rails writer can't
        // unarchive the issue, add a child, or log time between the guard and the DELETE (WAL TOCTOU).
        using var tx = conn.BeginTransaction();

        var archivedAt = await conn.ExecuteScalarAsync<DateTime?>(
            "SELECT archived_at FROM issues WHERE id = @id", new { id }, tx);
        if (archivedAt is null)
            return ApiResults.Conflict($"Issue {id} must be archived before it can be deleted.");

        var childCount = await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM issues WHERE parent_id = @id", new { id }, tx);
        if (childCount > 0)
            return ApiResults.Conflict($"Issue {id} has {childCount} child issue(s); reparent or delete them first.");

        var timeEntryCount = await conn.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM time_entries WHERE issue_id = @id", new { id }, tx);
        if (timeEntryCount > 0)
            return ApiResults.Conflict($"Issue {id} has {timeEntryCount} time entr(y/ies); clear them first.");

        await conn.ExecuteAsync("DELETE FROM issue_label_links WHERE issue_id = @id", new { id }, tx);
        await conn.ExecuteAsync("DELETE FROM grouping_issue_allocations WHERE issue_id = @id", new { id }, tx);
        await conn.ExecuteAsync("DELETE FROM issue_comments WHERE issue_id = @id", new { id }, tx);
        await conn.ExecuteAsync("DELETE FROM issues WHERE id = @id", new { id }, tx);
        tx.Commit();

        return Results.NoContent();
    }

    private static async Task<IResult> MoveIssue(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetProperty(body, "afterIssueId", out var afterProp))
            return ApiResults.BadRequest("afterIssueId is required (use null to move to the front).");
        if (!JsonBody.TryReadLong(afterProp, out var afterIssueId))
            return ApiResults.BadRequest("afterIssueId must be a number or null.");
        if (afterIssueId == id)
            return ApiResults.BadRequest("afterIssueId cannot be the issue being moved.");

        using var conn = factory.Create();
        var projectIdNullable = await conn.QuerySingleOrDefaultAsync<long?>(
            "SELECT project_id FROM issues WHERE id = @id", new { id });
        if (projectIdNullable is null)
            return ApiResults.NotFound($"Issue {id} does not exist.");
        var projectId = projectIdNullable.Value;

        if (afterIssueId.HasValue)
        {
            var afterProject = await conn.QuerySingleOrDefaultAsync<long?>(
                "SELECT project_id FROM issues WHERE id = @aid", new { aid = afterIssueId.Value });
            if (afterProject is null)
                return ApiResults.Conflict($"afterIssueId {afterIssueId} does not exist.");
            if (afterProject != projectId)
                return ApiResults.Conflict($"afterIssueId {afterIssueId} belongs to a different project.");
        }

        using var tx = conn.BeginTransaction();

        var order = (await conn.QueryAsync<long>(
            "SELECT id FROM issues WHERE project_id = @projectId ORDER BY rank",
            new { projectId }, tx)).ToList();
        order.Remove(id);

        var afterIndex = afterIssueId is null ? -1 : order.IndexOf(afterIssueId.Value);
        if (afterIssueId is not null && afterIndex < 0)
            return ApiResults.Conflict($"afterIssueId {afterIssueId} was removed before the move completed; retry.");
        var insertAt = afterIndex + 1;
        order.Insert(insertAt, id);

        // Bump every existing rank clear of the target 1..N range so the renumber can't trip the
        // UNIQUE(project_id, rank) index, then assign contiguous ranks in the new order.
        var maxRank = await conn.ExecuteScalarAsync<long>(
            "SELECT COALESCE(MAX(rank), 0) FROM issues WHERE project_id = @projectId",
            new { projectId }, tx);
        await conn.ExecuteAsync(
            "UPDATE issues SET rank = rank + @offset WHERE project_id = @projectId",
            new { offset = maxRank + 1, projectId }, tx);

        // O(N) one UPDATE per issue in the project. N is small in practice (issues per project);
        // a single CASE statement would avoid the round trips if this ever becomes a hotspot.
        for (var i = 0; i < order.Count; i++)
        {
            await conn.ExecuteAsync(
                "UPDATE issues SET rank = @rank WHERE id = @issueId",
                new { rank = (long)(i + 1), issueId = order[i] }, tx);
        }

        // Only the moved issue's updated_at is bumped: from the caller's perspective the sibling
        // issues did not change, just their relative position.
        await conn.ExecuteAsync(
            "UPDATE issues SET updated_at = @now WHERE id = @id",
            new { now = DateTime.UtcNow, id }, tx);

        tx.Commit();

        var issue = await IssueRepository.LoadByIdAsync(conn, id);
        return Results.Ok(issue);
    }

    private static async Task<IResult> AddIssueLabel(long id, JsonElement body, IDbConnectionFactory factory)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return ApiResults.BadRequest("Request body must be a JSON object.");
        if (!JsonBody.TryGetLong(body, "labelId", out var labelId) || labelId is null)
            return ApiResults.BadRequest("labelId is required.");

        using var conn = factory.Create();
        var projectIdNullable = await conn.QuerySingleOrDefaultAsync<long?>(
            "SELECT project_id FROM issues WHERE id = @id", new { id });
        if (projectIdNullable is null)
            return ApiResults.NotFound($"Issue {id} does not exist.");

        if (!await EntityChecks.BelongsToProject(conn, "issue_labels", labelId.Value, projectIdNullable.Value))
            return ApiResults.Conflict($"labelId {labelId} does not belong to project {projectIdNullable.Value}.");

        var now = DateTime.UtcNow;
        await conn.ExecuteAsync(
            @"INSERT OR IGNORE INTO issue_label_links (issue_id, issue_label_id, created_at, updated_at)
              VALUES (@id, @labelId, @now, @now)",
            new { id, labelId = labelId.Value, now });

        var issue = await IssueRepository.LoadByIdAsync(conn, id);
        return Results.Ok(issue);
    }

    private static async Task<IResult> RemoveIssueLabel(long id, long labelId, IDbConnectionFactory factory)
    {
        using var conn = factory.Create();
        if (!await EntityChecks.IssueExists(conn, id))
            return ApiResults.NotFound($"Issue {id} does not exist.");

        await conn.ExecuteAsync(
            "DELETE FROM issue_label_links WHERE issue_id = @id AND issue_label_id = @labelId",
            new { id, labelId });

        var issue = await IssueRepository.LoadByIdAsync(conn, id);
        return Results.Ok(issue);
    }

    private static string MergeCustomFields(string? current, JsonElement incoming)
    {
        var result = new Dictionary<string, JsonElement>();
        if (!string.IsNullOrWhiteSpace(current))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(current);
                if (parsed is not null)
                    foreach (var kvp in parsed) result[kvp.Key] = kvp.Value;
            }
            catch (JsonException) { }
        }
        foreach (var prop in incoming.EnumerateObject())
        {
            result[prop.Name] = prop.Value.Clone();
        }
        return JsonSerializer.Serialize(result);
    }

    private static List<long> ReadLabelIds(JsonElement body)
    {
        var list = new List<long>();
        if (!JsonBody.TryGetProperty(body, "labelIds", out var prop)) return list;
        if (prop.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in prop.EnumerateArray())
        {
            if (JsonBody.TryReadLong(el, out var labelId) && labelId.HasValue)
                list.Add(labelId.Value);
        }
        return list;
    }
}
