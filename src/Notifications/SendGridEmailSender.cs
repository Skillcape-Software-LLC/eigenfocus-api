using Microsoft.Extensions.Options;
using SendGrid;
using SendGrid.Helpers.Mail;

namespace EigenfocusApi.Notifications;

/// <summary>
/// Sends mail through SendGrid. Never throws: transport and non-2xx failures are logged and
/// reported as a false return so the poll loop keeps running.
/// </summary>
public sealed class SendGridEmailSender
{
    private readonly NotificationOptions _options;
    private readonly ISendGridClient _client;
    private readonly ILogger<SendGridEmailSender> _logger;

    public SendGridEmailSender(IOptions<NotificationOptions> options, ILogger<SendGridEmailSender> logger)
    {
        _options = options.Value;
        _client = new SendGridClient(_options.SendGridApiKey);
        _logger = logger;
    }

    /// <summary>Sends an email via SendGrid. Returns false on any transport or non-2xx error; never throws.</summary>
    public async Task<bool> SendAsync(string toAddress, string subject, string html, string plainText, CancellationToken ct)
    {
        try
        {
            var from = new EmailAddress(_options.FromAddress, _options.FromName);
            var to = new EmailAddress(toAddress);
            var message = MailHelper.CreateSingleEmail(from, to, subject, plainText, html);

            var response = await _client.SendEmailAsync(message, ct);
            if ((int)response.StatusCode is >= 200 and < 300)
                return true;

            var body = await response.Body.ReadAsStringAsync();
            _logger.LogError(
                "SendGrid rejected notification to {ToAddress}: {StatusCode} {Body}",
                toAddress, response.StatusCode, body);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send notification email to {ToAddress}.", toAddress);
            return false;
        }
    }
}
