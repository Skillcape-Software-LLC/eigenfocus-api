using System.Data;
using System.Text.Json;
using Dapper;
using EigenfocusApi.Models;

namespace EigenfocusApi.Data;

/// <summary>
/// Loads <see cref="CustomFieldDefinition"/> rows with the JSON <c>settings</c> column parsed into a
/// dictionary. Centralized so every endpoint returning a definition produces an identical shape.
/// </summary>
public static class CustomFieldRepository
{
    private const string DefinitionColumns =
        @"id, ""type"", name, settings, created_at, updated_at";

    /// <summary>Loads a single custom-field definition by id, or <c>null</c> if no row matches.</summary>
    public static async Task<CustomFieldDefinition?> LoadDefinitionByIdAsync(IDbConnection conn, long id, IDbTransaction? tx = null)
    {
        var row = await conn.QuerySingleOrDefaultAsync<DefinitionRow>(
            $"SELECT {DefinitionColumns} FROM custom_field_definitions WHERE id = @id",
            new { id }, tx);
        return row is null ? null : Hydrate(row);
    }

    /// <summary>Loads every custom-field definition ordered by name.</summary>
    public static async Task<IReadOnlyList<CustomFieldDefinition>> LoadAllDefinitionsAsync(IDbConnection conn)
    {
        var rows = await conn.QueryAsync<DefinitionRow>(
            $"SELECT {DefinitionColumns} FROM custom_field_definitions ORDER BY name");
        return rows.Select(Hydrate).ToList();
    }

    private static CustomFieldDefinition Hydrate(DefinitionRow row) => new()
    {
        Id = row.Id,
        Type = row.Type,
        Name = row.Name,
        Settings = ParseSettings(row.Settings),
        CreatedAt = row.CreatedAt,
        UpdatedAt = row.UpdatedAt,
    };

    private static Dictionary<string, JsonElement> ParseSettings(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Dictionary<string, JsonElement>();
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(raw);
            return parsed ?? new Dictionary<string, JsonElement>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, JsonElement>();
        }
    }

    private sealed class DefinitionRow
    {
        public long Id { get; set; }
        public string? Type { get; set; }
        public string? Name { get; set; }
        public string? Settings { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
