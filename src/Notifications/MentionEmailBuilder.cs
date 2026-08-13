using System.Net;
using System.Text;

namespace EigenfocusApi.Notifications;

/// <summary>
/// Renders the @mention notification email. Inline styles only (mail clients strip head styles).
/// Every interpolated value is HTML-encoded.
/// </summary>
public static class MentionEmailBuilder
{
    /// <summary>Renders the email subject line.</summary>
    public static string BuildSubject(MentionNotification n) =>
        $"[Eigenfocus] {n.CommentAuthorAlias ?? "Someone"} mentioned you on #{n.Issue.Id} {n.Issue.Title}";

    /// <summary>Renders the HTML email body with issue context and the comment text.</summary>
    public static string BuildHtml(MentionNotification n)
    {
        var sb = new StringBuilder();
        var author = HtmlEncode(n.CommentAuthorAlias ?? "Someone");
        var title = HtmlEncode(n.Issue.Title);
        var titleHtml = string.IsNullOrWhiteSpace(n.IssueUrl)
            ? title
            : $"<a href=\"{HtmlEncode(n.IssueUrl!)}\" style=\"color:#2563eb;text-decoration:none;\">{title}</a>";

        sb.Append("<table role=\"presentation\" width=\"600\" style=\"margin:0 auto;font-family:Arial,Helvetica,sans-serif;color:#111827;\">");
        sb.Append("<tr><td style=\"padding:24px 8px 8px 8px;font-size:18px;\">");
        sb.Append(author).Append(" mentioned you on <strong>").Append(titleHtml).Append("</strong>");
        sb.Append("</td></tr>");

        sb.Append("<tr><td style=\"padding:8px;\"><table role=\"presentation\" width=\"100%\" style=\"border-collapse:collapse;font-size:14px;\">");
        AppendRow(sb, "Status", HtmlEncode(n.Context.StatusName ?? "-"));
        AppendRow(sb, "Type", HtmlEncode(n.Context.TypeName ?? "-"));
        var labels = n.Issue.Labels.Count == 0
            ? "-"
            : HtmlEncode(string.Join(", ", n.Issue.Labels.Select(l => l.Title)));
        AppendRow(sb, "Labels", labels);
        foreach (var (label, value) in n.CustomFields)
            AppendRow(sb, HtmlEncode(label), HtmlEncode(value));
        sb.Append("</table></td></tr>");

        sb.Append("<tr><td style=\"padding:16px 8px;\">");
        sb.Append("<div style=\"border-left:3px solid #d1d5db;padding:8px 12px;color:#374151;font-size:14px;white-space:pre-wrap;\">");
        sb.Append(HtmlEncode(n.Comment.Content));
        sb.Append("</div></td></tr>");

        sb.Append("<tr><td style=\"padding:16px 8px 24px 8px;color:#9ca3af;font-size:12px;\">Sent by Eigenfocus API.</td></tr>");
        sb.Append("</table>");
        return sb.ToString();
    }

    /// <summary>Renders the plain-text email body.</summary>
    public static string BuildPlainText(MentionNotification n)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{n.CommentAuthorAlias ?? "Someone"} mentioned you on #{n.Issue.Id} {n.Issue.Title}");
        sb.AppendLine();
        sb.AppendLine($"Status: {n.Context.StatusName ?? "-"}");
        sb.AppendLine($"Type: {n.Context.TypeName ?? "-"}");
        sb.AppendLine($"Labels: {(n.Issue.Labels.Count == 0 ? "-" : string.Join(", ", n.Issue.Labels.Select(l => l.Title)))}");
        foreach (var (label, value) in n.CustomFields)
            sb.AppendLine($"{label}: {value}");
        sb.AppendLine();
        sb.AppendLine(n.Comment.Content);
        if (!string.IsNullOrWhiteSpace(n.IssueUrl))
        {
            sb.AppendLine();
            sb.AppendLine(n.IssueUrl);
        }
        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, string label, string value)
    {
        sb.Append("<tr><td style=\"padding:4px 8px;color:#6b7280;width:120px;\">").Append(label).Append("</td>");
        sb.Append("<td style=\"padding:4px 8px;\">").Append(value).Append("</td></tr>");
    }

    private static string HtmlEncode(string value) => WebUtility.HtmlEncode(value);
}
