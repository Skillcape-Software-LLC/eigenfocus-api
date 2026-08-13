namespace EigenfocusApi.Models;

/// <summary>Display names for an issue's associated project, status, and type entities.</summary>
public sealed class IssueContext
{
    public string? ProjectName { get; set; }
    public string? StatusName { get; set; }
    public string? TypeName { get; set; }
}
