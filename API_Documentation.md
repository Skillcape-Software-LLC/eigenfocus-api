# Project Management API — Design Documentation

## Overview

A .NET Core Minimal API providing focused read/write access to an Eigenfocus SQLite database. Covers project lifecycle, project groups, the issue taxonomy (statuses/types/labels), full issue management, comments, and custom fields.

> **Scope note.** This API targets the **paid** Eigenfocus schema. Boards/visualizations (groupings, allocations, per-type configs) and time-entries are intentionally **not** covered. User-account surfaces (`accounts`, users, `user_preferences`, `notifications`) are excluded — `users` is read-only.

---

## Stack

| Concern | Choice |
|---|---|
| Framework | .NET 8 Minimal API |
| Data access | Dapper + `Microsoft.Data.Sqlite` |
| Auth | Static API key middleware (`X-API-Key` header) |
| Config | `appsettings.json` + environment variables via `compose.yml` |
| Serialization | `System.Text.Json` (camelCase) |

---

## Authentication

Every request must include:

```
X-API-Key: <your-key>
```

```yaml
# compose.yml
environment:
  - ApiKey=your-secret-key-here
  - ConnectionStrings__DefaultConnection=Data Source=/data/database/production.sqlite3;Mode=ReadWrite;Cache=Shared
```

Middleware rejects missing or invalid keys with `401 Unauthorized`.

---

## Project Structure

```
/src
  Program.cs
  Auth/
    ApiKeyMiddleware.cs
  Endpoints/
    ApiResults.cs           # Error-envelope helpers
    JsonBody.cs             # Shared request-body (JsonElement) parsing helpers
    EntityChecks.cs         # Shared existence / project-scope checks
    ReadEndpoints.cs        # All GET operations
    ProjectEndpoints.cs     # Project create/update/archive/unarchive
    ProjectGroupEndpoints.cs
    IssueStatusEndpoints.cs
    IssueTypeEndpoints.cs
    IssueLabelEndpoints.cs
    IssueEndpoints.cs       # Issue create/update/finish/archive/delete/move/labels
    CommentEndpoints.cs     # Comment create/update/delete
    CustomFieldEndpoints.cs # Definitions + project links
  Models/
    Issue.cs
    IssueComment.cs
    IssueLabel.cs
    IssueStatus.cs
    IssueType.cs
    Project.cs
    ProjectGroup.cs
    CustomFieldDefinition.cs
    ProjectCustomFieldLink.cs
    User.cs
  Data/
    DbConnectionFactory.cs
    IssueRepository.cs
    CustomFieldRepository.cs
```

---

## Endpoints

### Health

| Method | Path | Description |
|---|---|---|
| `GET` | `/health` | Returns 200 — no auth required |

---

### Read Operations

#### Projects

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/projects` | List all active (non-archived) projects |
| `GET` | `/api/projects/{id}` | Get project by ID |
| `GET` | `/api/projects/{id}/statuses` | List issue statuses for a project |
| `GET` | `/api/projects/{id}/types` | List issue types for a project |
| `GET` | `/api/projects/{id}/labels` | List issue labels for a project |

**Project model:**
```json
{
  "id": 1,
  "name": "string",
  "archivedAt": null,
  "timeTrackingEnabled": true,
  "openToAllUsers": true,
  "groupId": null,
  "createdAt": "2024-01-01T00:00:00Z",
  "updatedAt": "2024-01-01T00:00:00Z"
}
```

**Status model:**
```json
{
  "id": 1,
  "name": "In Progress",
  "projectId": 1,
  "initial": false,
  "final": false
}
```

**Type model:**
```json
{
  "id": 1,
  "name": "Bug",
  "projectId": 1,
  "default": false,
  "hexColor": "#FF0000"
}
```

**Label model:**
```json
{
  "id": 1,
  "title": "string",
  "projectId": 1,
  "hexColor": "#FF0000"
}
```

---

#### Users

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/users` | List all users |
| `GET` | `/api/users/{id}` | Get user by ID |

**User model:**
```json
{
  "id": 1,
  "alias": "string",
  "locale": "en",
  "timezone": "America/Chicago",
  "role": "admin",
  "createdAt": "2024-01-01T00:00:00Z"
}
```

> Never expose `accounts` or any field from that table, especially `encrypted_password`.

---

#### Project Groups

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/project-groups` | List all project groups (ordered by name) |
| `GET` | `/api/project-groups/{id}` | Get a project group by ID |

**ProjectGroup model:**
```json
{ "id": 1, "name": "string", "createdAt": "2024-01-01T00:00:00Z", "updatedAt": "2024-01-01T00:00:00Z" }
```

---

#### Custom Field Definitions

Definitions are **global** (not project-scoped); projects opt into them via links (see *Custom Fields* under Write Operations).

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/custom-field-definitions` | List all definitions (ordered by name) |
| `GET` | `/api/custom-field-definitions/{id}` | Get a definition by ID |
| `GET` | `/api/projects/{projectId}/custom-fields` | List a project's field links (ordered by `position`) |

**CustomFieldDefinition model:**
```json
{
  "id": 1,
  "type": "single_select",
  "name": "Priority",
  "settings": { "mode": "predefined", "possible_values": [] },
  "createdAt": "2024-01-01T00:00:00Z",
  "updatedAt": "2024-01-01T00:00:00Z"
}
```

**ProjectCustomFieldLink model:**
```json
{
  "id": 1,
  "projectId": 1,
  "customFieldDefinitionId": 1,
  "position": 1,
  "colSpanSize": 1,
  "createdAt": "2024-01-01T00:00:00Z",
  "updatedAt": "2024-01-01T00:00:00Z"
}
```

---

#### Issues

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/projects/{projectId}/issues` | List issues for a project |
| `GET` | `/api/issues/{id}` | Get issue by ID (includes labels, custom fields) |

**Query params — GET /api/projects/{projectId}/issues:**
- `statusId=1`
- `typeId=2`
- `assigneeId=3`
- `archivingStatus=active` — one of `active` (default), `archived`, `finished`, `all`
- `parentId=0` — pass `0` to filter top-level issues only; omit for all

**Issue model:**
```json
{
  "id": 1,
  "title": "string",
  "description": "string",
  "projectId": 1,
  "statusId": 1,
  "typeId": 1,
  "assigneeId": null,
  "parentId": null,
  "rank": 100,
  "dueDate": null,
  "startDate": null,
  "endDate": null,
  "archivedAt": null,
  "finishedAt": null,
  "commentsCount": 0,
  "customFields": {},
  "labels": [],
  "createdAt": "2024-01-01T00:00:00Z",
  "updatedAt": "2024-01-01T00:00:00Z"
}
```

---

#### Comments

| Method | Path | Description |
|---|---|---|
| `GET` | `/api/issues/{issueId}/comments` | List comments on an issue |

**Comment model:**
```json
{
  "id": 1,
  "content": "string",
  "issueId": 1,
  "authorId": 1,
  "createdAt": "2024-01-01T00:00:00Z",
  "updatedAt": "2024-01-01T00:00:00Z"
}
```

---

### Write Operations

#### Create Issue

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/projects/{projectId}/issues` | Create a new issue |

**Request body:**
```json
{
  "title": "string",
  "description": "string",
  "statusId": 1,
  "typeId": 1,
  "assigneeId": null,
  "parentId": null,
  "dueDate": null,
  "startDate": null,
  "endDate": null,
  "labelIds": []
}
```

**Validation:**
- `title` — required; return `400` if blank
- `statusId` — required; must belong to the project
- `typeId` — required; must belong to the project
- `assigneeId` — optional; must be a valid user ID if provided
- `labelIds` — optional; each must belong to the project

**Implementation notes:**
- Assign `rank` as `SELECT MAX(rank) FROM issues WHERE project_id = @projectId` + 1. Default to 1 if no issues exist yet.
- Insert label links into `issue_label_links` after issue insert, within the same transaction.
- Returns the created issue model with `201 Created`.

---

#### Update Issue

| Method | Path | Description |
|---|---|---|
| `PUT` | `/api/issues/{id}` | Update issue fields |

Supports partial update — only fields present in the request body are applied.

**Request body (all fields optional):**
```json
{
  "title": "string",
  "description": "string",
  "statusId": 1,
  "typeId": 1,
  "assigneeId": 1,
  "dueDate": null,
  "startDate": null,
  "endDate": null,
  "labelIds": []
}
```

**Validation:**
- `statusId` — if provided, must belong to the same project as the issue
- `typeId` — if provided, must belong to the same project as the issue
- `assigneeId` — if provided, must be a valid user ID; pass `null` explicitly to unassign
- `labelIds` — if provided, replaces the full label set. Each ID must belong to the project. Diff against current `issue_label_links` and insert/delete accordingly within the same transaction.

---

#### Update Custom Fields

| Method | Path | Description |
|---|---|---|
| `PATCH` | `/api/issues/{id}/custom-fields` | Merge-update the `custom_fields` JSON blob |

**Request body:**
```json
{
  "fieldKey": "value",
  "anotherKey": 42
}
```

**Implementation notes:**
- `custom_fields` is a `jsonb` column stored as a JSON string in SQLite.
- Merge the incoming object into the existing blob — do not replace the entire object. Read current value, merge at the key level, write back.
- No server-side type validation against `custom_field_definitions` — pass values through as-is.
- Returns the full updated issue model.

---

#### Mark Issue Finished / Unfinished

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/issues/{id}/finish` | Set `finished_at` to current UTC timestamp |
| `POST` | `/api/issues/{id}/unfinish` | Clear `finished_at` to null |

> Finished and archived are independent states. An issue can be finished without being archived.

---

#### Leave a Comment

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/issues/{issueId}/comments` | Add a comment to an issue |

**Request body:**
```json
{
  "content": "string",
  "authorId": 1
}
```

**Validation:**
- `content` — required; return `400` if blank or null
- `authorId` — required; must be a valid user ID

**Implementation notes:**
- Insert into `issue_comments`.
- In the same transaction, execute `UPDATE issues SET comments_count = comments_count + 1 WHERE id = @issueId`.
- Returns the created comment model with `201 Created`.

---

#### Update / Delete Comment

| Method | Path | Description |
|---|---|---|
| `PUT` | `/api/issues/{issueId}/comments/{id}` | Edit a comment's content |
| `DELETE` | `/api/issues/{issueId}/comments/{id}` | Delete a comment |

- `PUT` body: `{ "content": "string" }` — required, non-blank (`400` otherwise). Sets `updated_at`. Returns the updated comment with `200`.
- The comment must belong to the route `issueId` (`404` otherwise).
- `DELETE` decrements `issues.comments_count` (floored at 0) in the same transaction and returns `204 No Content`.

---

## Write Operations — Management

### Projects

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/projects` | Create a project |
| `PUT` | `/api/projects/{id}` | Partial-update a project |
| `POST` | `/api/projects/{id}/archive` | Set `archived_at` to now |
| `POST` | `/api/projects/{id}/unarchive` | Clear `archived_at` |

**Create body:**
```json
{ "name": "string", "timeTrackingEnabled": true, "openToAllUsers": true, "groupId": null }
```
- `name` — required (`400` if blank).
- `timeTrackingEnabled` / `openToAllUsers` — optional, default `true`.
- `groupId` — optional; must reference an existing project group (`409` if not).
- Returns the created project with `201 Created`.

**Update** is partial (only present fields change). `name` must be non-blank if present; `groupId` is nullable (pass `null` to clear; `409` if a non-null value is missing). Archive/unarchive return the updated project with `200`.

> **Projects are soft-delete only.** There is no `DELETE /projects/{id}` — `archive` is the terminal state, matching how the app hides projects.
>
> A project created via this API has no board/visualization (that layer is out of scope) and no statuses/types until you add them. Create at least one status and one type before creating issues — issues require both.

---

### Project Groups

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/project-groups` | Create a group (`{ "name": "string" }`, required) → `201` |
| `PUT` | `/api/project-groups/{id}` | Rename a group (`{ "name": "string" }`, required) → `200` |
| `DELETE` | `/api/project-groups/{id}` | Delete a group → `204` |

- `DELETE` is **guarded**: returns `409` if any project still references the group (reassign those projects first).

---

### Issue Statuses

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/projects/{projectId}/statuses` | Create a status |
| `PUT` | `/api/statuses/{id}` | Partial-update a status |
| `DELETE` | `/api/statuses/{id}` | Delete a status |

- Create body: `{ "name": "string", "initial": false, "final": false }`. `name` required; `initial`/`final` optional (default `false`). → `201`.
- `DELETE` is **guarded**: `409` if any issue uses the status (`status_id` is required on issues).

---

### Issue Types

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/projects/{projectId}/types` | Create a type |
| `PUT` | `/api/types/{id}` | Partial-update a type |
| `DELETE` | `/api/types/{id}` | Delete a type |

- Create body: `{ "name": "string", "default": false, "hexColor": "#RRGGBB" }`. `name` required; `hexColor` optional — defaults to `#464555` (the column is `NOT NULL`). → `201`.
- This API does **not** auto-unset other `default` types — that's an app concern.
- `DELETE` is **guarded**: `409` if any issue uses the type (`type_id` is required on issues).

---

### Issue Labels

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/projects/{projectId}/labels` | Create a label |
| `PUT` | `/api/labels/{id}` | Partial-update a label |
| `DELETE` | `/api/labels/{id}` | Delete a label |

- Create body: `{ "title": "string", "hexColor": "#RRGGBB" }`. `title` required and **unique per project** (case-insensitive; `409` on duplicate). → `201`.
- `DELETE` removes the label and any `issue_label_links` referencing it in one transaction → `204`.

---

### Issue Lifecycle & Labels

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/issues/{id}/archive` | Set `archived_at` to now → returns hydrated issue |
| `POST` | `/api/issues/{id}/unarchive` | Clear `archived_at` → returns hydrated issue |
| `DELETE` | `/api/issues/{id}` | Delete an issue |
| `POST` | `/api/issues/{id}/move` | Reorder an issue within its project |
| `POST` | `/api/issues/{id}/labels` | Attach a label (`{ "labelId": 1 }`) |
| `DELETE` | `/api/issues/{id}/labels/{labelId}` | Detach a label |

- **Delete** is **guarded**: `409` unless the issue is already archived; `409` if it has child issues or referencing time entries. Otherwise its label links, board allocations, and comments are removed in one transaction, then the issue → `204`.
- **Move** body: `{ "afterIssueId": <id|null> }` — places the issue immediately after `afterIssueId`, or at the front when `null`. `afterIssueId` must belong to the same project (`409`). Ranks are renumbered in a single transaction (respecting the `UNIQUE(project_id, rank)` index). Returns the hydrated issue.
- **Attach label**: the label must belong to the issue's project (`409`); idempotent. Both label endpoints return the hydrated issue with `200`.

---

### Custom Fields

**Definitions (global):**

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/custom-field-definitions` | Create a definition |
| `PUT` | `/api/custom-field-definitions/{id}` | Partial-update a definition |
| `DELETE` | `/api/custom-field-definitions/{id}` | Delete a definition |

- Create body: `{ "type": "string", "name": "string", "settings": { } }`. `type` and `name` required; `settings` optional JSON object (stored as-is, defaults `{}`). → `201`.
- `DELETE` is **guarded**: `409` if the definition is attached to any project (detach first).

**Project links (attach / layout / detach):**

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/projects/{projectId}/custom-fields` | Attach a definition to a project |
| `PUT` | `/api/projects/{projectId}/custom-fields/{linkId}` | Update a link's layout |
| `DELETE` | `/api/projects/{projectId}/custom-fields/{linkId}` | Detach a definition |

- Attach body: `{ "customFieldDefinitionId": 1, "colSpanSize": 1 }`. The definition must exist (`409`) and not already be linked to the project (`409`). `position` is assigned `MAX(position)+1`. → `201`.
- Update is partial over `colSpanSize` (positive integer) and `position`. The link must belong to the route `projectId` (`404`). Detach returns `204`.

> Custom-field **values** on issues are written via the existing `PATCH /api/issues/{id}/custom-fields` (read-merge-write). Definitions/links describe *which* fields a project offers and how they're laid out.

---

## Error Responses

All errors return a consistent envelope:

```json
{
  "error": "Validation failed",
  "detail": "title is required."
}
```

| Status | When |
|---|---|
| `400` | Validation failure / malformed body |
| `401` | Missing or invalid `X-API-Key` |
| `404` | Resource not found |
| `409` | Constraint violation (e.g. `statusId` doesn't belong to this project) |
| `500` | Unhandled server error |

---

## Implementation Notes

- **WAL mode:** Required to avoid `SQLITE_BUSY` lock contention with Eigenfocus writing concurrently. Issued as `PRAGMA journal_mode=WAL;` on every opened connection in `DbConnectionFactory` — **not** in the connection string (`Microsoft.Data.Sqlite` rejects the `Journal Mode` keyword).
- **`comments_count`:** Rails counter cache — no DB trigger. Maintained manually: increment on comment insert, decrement on comment delete (floored at 0), in the same transaction.
- **`custom_fields`:** Read-merge-write pattern. Never overwrite the full blob from a partial update request.
- **`rank`:** Assigned `MAX(rank) + 1` on issue create. Reordering is exposed via `POST /api/issues/{id}/move` (`afterIssueId`), which renumbers the project's issues to a contiguous `1..N` sequence inside a transaction so the `UNIQUE(project_id, rank)` index never collides mid-update.
- **Concurrency-safe guards:** Delete/reorder precondition checks run **inside** the same transaction as the write so a concurrent Eigenfocus writer cannot invalidate them between check and commit.
- **camelCase:** Configure `JsonSerializerOptions` with `PropertyNamingPolicy = JsonNamingPolicy.CamelCase`.
- **Scoped validation:** `statusId`, `typeId`, and `labelIds` must all be validated against the issue's `project_id` — not just existence, but project membership.
- **Soft delete:** Projects have no hard `DELETE`; `archive`/`unarchive` is the lifecycle. Deletes for groups, statuses, types, and custom-field definitions are **guarded** — they return `409` while dependent rows still reference them.
