using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using EmailMessage = Car.Application.Abstractions.EmailMessage;
using Car.Application.Abstractions;
using Car.Application.Notifications;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Car.Infrastructure.Notifications;

/// <summary>
/// Decorator (FR-46, C12): outside Production every email is redirected to the configured test mailbox.
/// If no test mailbox is configured outside Production, sending fails closed and the message stays queued.
/// </summary>
public sealed class RedirectingEmailSender(IEmailSender inner, IOptions<NotificationOptions> options, IHostEnvironment environment) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (environment.IsProduction()) return inner.SendAsync(message, ct);

        var redirect = options.Value.RedirectAllEmailTo;
        if (string.IsNullOrWhiteSpace(redirect))
        {
            throw new InvalidOperationException(
                "Notifications:RedirectAllEmailTo must be set outside Production. Refusing to send to the real recipient.");
        }

        return inner.SendAsync(message with
        {
            To = redirect,
            Subject = $"[TEST for {message.To}] {message.Subject}",
        }, ct);
    }
}

/// <summary>Local "test mailbox": writes each email as an .html file. Used for the local demo and offline work.</summary>
public sealed class FileDropEmailSender(IOptions<NotificationOptions> options, IHostEnvironment environment, ILogger<FileDropEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var folder = Path.Combine(Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.FileDropFolder)), "email");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.html");
        var header = $"<!-- To: {System.Net.WebUtility.HtmlEncode(message.To)} | Subject: {System.Net.WebUtility.HtmlEncode(message.Subject)} -->\n";
        await File.WriteAllTextAsync(path, header + message.HtmlBody, ct);
        logger.LogInformation("Email written to local test mailbox folder ({Subject})", message.Subject);
    }
}

/// <summary>
/// Azure Communication Services Email (Azure-managed sender domain) using DefaultAzureCredential:
/// no connection string or key in config. Dependency calls appear in Application Insights via the Azure SDK.
/// </summary>
public sealed class AcsEmailSender : IEmailSender
{
    private readonly EmailClient _client;
    private readonly string _sender;

    public AcsEmailSender(IOptions<NotificationOptions> options)
    {
        var acs = options.Value.Acs;
        if (string.IsNullOrWhiteSpace(acs.Endpoint) || string.IsNullOrWhiteSpace(acs.SenderAddress))
        {
            throw new InvalidOperationException("Notifications:Acs:Endpoint and SenderAddress are required for the Acs email provider.");
        }
        _client = new EmailClient(new Uri(acs.Endpoint), new DefaultAzureCredential());
        _sender = acs.SenderAddress;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        // WaitUntil.Started: accepted by ACS. A lost acknowledgement may cause a duplicate on retry (at-least-once).
        await _client.SendAsync(WaitUntil.Started, _sender, message.To, message.Subject, message.HtmlBody, message.PlainTextBody, ct);
    }
}

/// <summary>
/// Local stand-in for the Teams test channel: writes the Adaptive Card JSON to a folder.
/// The Microsoft 365 Agents SDK sender is pending bot provisioning (decision 0006).
/// </summary>
public sealed class FileDropTeamsSender(IOptions<NotificationOptions> options, IHostEnvironment environment, ILogger<FileDropTeamsSender> logger) : ITeamsSender
{
    public async Task PostAsync(TeamsCard card, CancellationToken ct)
    {
        var folder = Path.Combine(Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.FileDropFolder)), "teams");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, card.AdaptiveCardJson, ct);
        logger.LogInformation("Teams card written to local test channel folder ({Title})", card.Title);
    }
}
