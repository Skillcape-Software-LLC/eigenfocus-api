namespace EigenfocusApi.Notifications;

/// <summary>Binds the <c>Notifications</c> configuration section controlling the @mention poller.</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    public bool Enabled { get; set; }
    public int PollIntervalMinutes { get; set; } = 5;
    public string MentionPrefix { get; set; } = "@";
    public string StateFilePath { get; set; } = "/data/notification-state.json";
    public int MaxCommentsPerPoll { get; set; } = 200;
    public int MaxNotificationsPerPoll { get; set; } = 50;
    public bool NotifyCommentAuthorOnSelfMention { get; set; }
    public string IssueUrlTemplate { get; set; } = string.Empty;
    public string SendGridApiKey { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "Eigenfocus";

    /// <summary>Returns null when the options are usable, otherwise a description of what is missing.</summary>
    public string? Validate()
    {
        if (!Enabled) return null;
        if (PollIntervalMinutes < 1) return "Notifications:PollIntervalMinutes must be at least 1.";
        if (string.IsNullOrWhiteSpace(MentionPrefix)) return "Notifications:MentionPrefix must not be blank.";
        if (string.IsNullOrWhiteSpace(StateFilePath)) return "Notifications:StateFilePath must not be blank.";
        if (string.IsNullOrWhiteSpace(SendGridApiKey)) return "Notifications:SendGridApiKey is required when Notifications:Enabled is true.";
        if (string.IsNullOrWhiteSpace(FromAddress)) return "Notifications:FromAddress is required when Notifications:Enabled is true.";
        return null;
    }
}
