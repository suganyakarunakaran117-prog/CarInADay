using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Car.Application.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Car.Api.IntegrationTests.Infrastructure;

/// <summary>Fake email sender: records messages, never sends. Can be switched to fail (simulating ACS down).</summary>
public sealed class RecordingEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();
    public bool Fail { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (Fail) throw new HttpRequestException("Simulated email service outage");
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

public sealed class RecordingTeamsSender : ITeamsSender
{
    public ConcurrentQueue<TeamsCard> Posted { get; } = new();

    public Task PostAsync(TeamsCard card, CancellationToken ct)
    {
        Posted.Enqueue(card);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Test-only authentication (isolated tests, never registered by the app): the X-Test-User header carries a user id.
/// Without the header it falls back to the real Identity cookie, so real sign-in is tested too.
/// </summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string Header = "X-Test-User";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers.TryGetValue(Header, out var value) && Guid.TryParse(value, out var id))
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], SchemeName);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
        }
        return await Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
    }
}
