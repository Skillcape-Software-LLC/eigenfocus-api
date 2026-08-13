namespace EigenfocusApi.Notifications;

/// <summary>The persisted @mention poll watermark.</summary>
public sealed class NotificationState
{
    public long LastCommentId { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
