using System.Text.Json;

namespace EigenfocusApi.Models;

public sealed class CustomFieldDefinition
{
    public long Id { get; set; }
    public string? Type { get; set; }
    public string? Name { get; set; }
    public Dictionary<string, JsonElement> Settings { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
