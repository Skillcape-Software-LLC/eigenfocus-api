using System.Text.RegularExpressions;
using EigenfocusApi.Models;

namespace EigenfocusApi.Notifications;

/// <summary>
/// Extracts "@alias" tokens from raw comment text and resolves them against the users table.
/// Pure: no I/O, no configuration reads beyond the prefix argument.
/// </summary>
public static class MentionScanner
{
    private static readonly char[] TrailingPunctuation = { '.', ',', ';', ':', '!', '?', '-' };

    /// <summary>
    /// Every alias token following <paramref name="mentionPrefix"/>, in order, duplicates included.
    /// The prefix must be preceded by start-of-string or a non-word character so an email address
    /// (e.g. "someone@example.com") does not register as a mention.
    /// </summary>
    public static IReadOnlyList<string> ExtractAliasTokens(string content, string mentionPrefix)
    {
        var pattern = $@"(?<![A-Za-z0-9_]){Regex.Escape(mentionPrefix)}([A-Za-z0-9._-]{{1,64}})";
        return Regex.Matches(content, pattern)
            .Select(m => m.Groups[1].Value)
            .ToList();
    }

    /// <summary>
    /// Resolves tokens to users, matching <see cref="User.Alias"/> case-insensitively, retrying
    /// after trimming trailing punctuation. Returns distinct users in order of first appearance.
    /// Tokens that resolve to no user are returned via <paramref name="unresolved"/>.
    /// </summary>
    public static IReadOnlyList<User> ResolveMentions(
        string content,
        string mentionPrefix,
        IReadOnlyCollection<User> users,
        out IReadOnlyList<string> unresolved)
    {
        var byAlias = users.ToDictionary(u => u.Alias, u => u, StringComparer.OrdinalIgnoreCase);
        var resolved = new List<User>();
        var resolvedIds = new HashSet<long>();
        var missed = new List<string>();

        foreach (var token in ExtractAliasTokens(content, mentionPrefix))
        {
            var candidate = token;
            if (!byAlias.TryGetValue(candidate, out var user))
            {
                candidate = token.TrimEnd(TrailingPunctuation);
                byAlias.TryGetValue(candidate, out user);
            }

            if (user is null)
            {
                missed.Add(token);
            }
            else if (resolvedIds.Add(user.Id))
            {
                resolved.Add(user);
            }
        }

        unresolved = missed;
        return resolved;
    }
}
