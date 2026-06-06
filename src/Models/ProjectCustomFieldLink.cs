namespace EigenfocusApi.Models;

public sealed class ProjectCustomFieldLink
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public long CustomFieldDefinitionId { get; set; }
    public long? Position { get; set; }
    public long ColSpanSize { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
