using EigenfocusApi.Models;

namespace EigenfocusApi.Notifications;

/// <summary>One mention of one user in one comment - everything the notification email needs.</summary>
public sealed class MentionNotification
{
    public required User MentionedUser { get; init; }
    public required string ToAddress { get; init; }
    public required IssueComment Comment { get; init; }
    public required string? CommentAuthorAlias { get; init; }
    public required Issue Issue { get; init; }
    public required IssueContext Context { get; init; }
    public required IReadOnlyList<(string Label, string Value)> CustomFields { get; init; }
    public required string? IssueUrl { get; init; }
}
