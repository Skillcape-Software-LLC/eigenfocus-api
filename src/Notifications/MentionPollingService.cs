using EigenfocusApi.Data;
using EigenfocusApi.Models;
using Microsoft.Extensions.Options;

namespace EigenfocusApi.Notifications;

/// <summary>
/// Polls issue_comments for new @mentions and emails the mentioned users.
/// Reads only - this service never writes to production.sqlite3.
/// </summary>
public sealed class MentionPollingService : BackgroundService
{
    private readonly NotificationOptions _options;
    private readonly IDbConnectionFactory _factory;
    private readonly NotificationStateStore _stateStore;
    private readonly SendGridEmailSender _sender;
    private readonly ILogger<MentionPollingService> _logger;

    public MentionPollingService(
        IOptions<NotificationOptions> options,
        IDbConnectionFactory factory,
        NotificationStateStore stateStore,
        SendGridEmailSender sender,
        ILogger<MentionPollingService> logger)
    {
        _options = options.Value;
        _factory = factory;
        _stateStore = stateStore;
        _sender = sender;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Mention notifications are disabled.");
            return;
        }

        var validationError = _options.Validate();
        if (validationError is not null)
        {
            _logger.LogError("Mention notifications misconfigured, will not run: {Error}", validationError);
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_options.PollIntervalMinutes));
        do
        {
            try
            {
                await RunPollAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Mention poll cycle failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Runs a single poll cycle. Returns the number of notifications successfully sent.</summary>
    internal async Task<int> RunPollAsync(CancellationToken ct)
    {
        using var conn = _factory.Create();

        var state = await _stateStore.LoadAsync(ct);
        if (state is null)
        {
            var maxId = await NotificationRepository.MaxCommentIdAsync(conn);
            await _stateStore.SaveAsync(maxId, ct);
            _logger.LogInformation(
                "Seeded mention watermark at comment id {Id}; no notifications sent for existing comments.", maxId);
            return 0;
        }

        var comments = await NotificationRepository.LoadCommentsAfterIdAsync(conn, state.LastCommentId, _options.MaxCommentsPerPoll);
        if (comments.Count == 0) return 0;

        var users = await NotificationRepository.LoadAllUsersAsync(conn);
        var definitions = await CustomFieldRepository.LoadAllDefinitionsAsync(conn);
        var definitionNames = definitions.ToDictionary(d => d.Id.ToString(), d => d.Name ?? d.Id.ToString());

        var sent = 0;
        foreach (var comment in comments)
        {
            var mentioned = MentionScanner.ResolveMentions(comment.Content, _options.MentionPrefix, users, out var unresolved);
            foreach (var token in unresolved)
                _logger.LogDebug("Mention token '{Token}' in comment {CommentId} did not match a user alias.", token, comment.Id);

            if (!_options.NotifyCommentAuthorOnSelfMention)
                mentioned = mentioned.Where(u => u.Id != comment.AuthorId).ToList();

            if (mentioned.Count > 0)
                sent += await NotifyMentionedUsersAsync(conn, comment, mentioned, users, definitionNames, sent, ct);

            await _stateStore.SaveAsync(comment.Id, ct);
        }

        _logger.LogInformation("Mention poll processed {Count} comments, sent {Sent} notifications.", comments.Count, sent);
        return sent;
    }

    private async Task<int> NotifyMentionedUsersAsync(
        System.Data.IDbConnection conn,
        IssueComment comment,
        IReadOnlyList<User> mentioned,
        IReadOnlyList<User> allUsers,
        Dictionary<string, string> definitionNames,
        int sentSoFar,
        CancellationToken ct)
    {
        Issue? issue = null;
        IssueContext? context = null;
        var sent = 0;

        foreach (var user in mentioned)
        {
            if (sentSoFar + sent >= _options.MaxNotificationsPerPoll)
            {
                _logger.LogWarning("Mention poll hit MaxNotificationsPerPoll ({Max}); remaining mentions resume next tick.", _options.MaxNotificationsPerPoll);
                break;
            }

            var toAddress = await NotificationRepository.LoadRecipientEmailAsync(conn, user.Id);
            if (string.IsNullOrWhiteSpace(toAddress))
            {
                _logger.LogWarning("No email address found for user {Alias} (id {UserId}); skipping mention notification.", user.Alias, user.Id);
                continue;
            }

            issue ??= await IssueRepository.LoadByIdAsync(conn, comment.IssueId);
            if (issue is null)
            {
                _logger.LogWarning("Issue {IssueId} for comment {CommentId} no longer exists; skipping mention notification.", comment.IssueId, comment.Id);
                return sent;
            }
            context ??= await NotificationRepository.LoadIssueContextAsync(conn, comment.IssueId);

            var authorAlias = allUsers.FirstOrDefault(u => u.Id == comment.AuthorId)?.Alias;
            var customFields = issue.CustomFields
                .Select(kv => (Label: definitionNames.GetValueOrDefault(kv.Key, kv.Key), Value: FormatCustomFieldValue(kv.Value)))
                .ToList();
            var issueUrl = string.IsNullOrWhiteSpace(_options.IssueUrlTemplate)
                ? null
                : _options.IssueUrlTemplate.Replace("{issueId}", issue.Id.ToString());

            var notification = new MentionNotification
            {
                MentionedUser = user,
                ToAddress = toAddress,
                Comment = comment,
                CommentAuthorAlias = authorAlias,
                Issue = issue,
                Context = context ?? new IssueContext(),
                CustomFields = customFields,
                IssueUrl = issueUrl,
            };

            var subject = MentionEmailBuilder.BuildSubject(notification);
            var html = MentionEmailBuilder.BuildHtml(notification);
            var plainText = MentionEmailBuilder.BuildPlainText(notification);

            if (await _sender.SendAsync(toAddress, subject, html, plainText, ct))
                sent++;
        }

        return sent;
    }

    private static string FormatCustomFieldValue(System.Text.Json.JsonElement value) => value.ValueKind switch
    {
        System.Text.Json.JsonValueKind.String => value.GetString() ?? string.Empty,
        System.Text.Json.JsonValueKind.Null => string.Empty,
        System.Text.Json.JsonValueKind.Object or System.Text.Json.JsonValueKind.Array => value.GetRawText(),
        _ => value.ToString(),
    };
}
