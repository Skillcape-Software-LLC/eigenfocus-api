using System.Text.Json;
using Microsoft.Extensions.Options;

namespace EigenfocusApi.Notifications;

/// <summary>
/// Reads and writes the @mention poll high-water-mark as JSON on disk. Deliberately outside
/// production.sqlite3 - that schema is owned by the Rails application.
/// </summary>
public sealed class NotificationStateStore
{
    private readonly NotificationOptions _options;
    private readonly ILogger<NotificationStateStore> _logger;

    public NotificationStateStore(IOptions<NotificationOptions> options, ILogger<NotificationStateStore> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>Returns the persisted state, or null when no file exists or it cannot be read.</summary>
    public async Task<NotificationState?> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(_options.StateFilePath)) return null;
        try
        {
            using var stream = File.OpenRead(_options.StateFilePath);
            return await JsonSerializer.DeserializeAsync<NotificationState>(stream, cancellationToken: ct);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogWarning(ex, "Failed to read notification state file {Path}; treating as unseeded.", _options.StateFilePath);
            return null;
        }
    }

    /// <summary>Writes the watermark via a temp file + move so a crash mid-write cannot leave a truncated file.</summary>
    public async Task SaveAsync(long lastCommentId, CancellationToken ct)
    {
        var state = new NotificationState { LastCommentId = lastCommentId, UpdatedAtUtc = DateTime.UtcNow };
        var tempPath = _options.StateFilePath + ".tmp";

        var directory = Path.GetDirectoryName(_options.StateFilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, state, cancellationToken: ct);
        }
        File.Move(tempPath, _options.StateFilePath, overwrite: true);
    }
}
