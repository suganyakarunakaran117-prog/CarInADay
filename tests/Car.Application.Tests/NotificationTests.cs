using Car.Application.Abstractions;
using Car.Application.Notifications;
using Car.Domain.Cars;
using Car.Domain.Notifications;
using Car.Infrastructure.Notifications;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Car.Application.Tests;

/// <summary>FR-44 (content), FR-45 (dedup / retry), FR-46 (non-production redirect).</summary>
public class NotificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Initiator = Guid.NewGuid(), Owner = Guid.NewGuid(), Approver = Guid.NewGuid();
    private const string SecretDescription = "SYNTHETIC-DESCRIPTION-MUST-NOT-LEAK";
    private const string SecretRootCause = "SYNTHETIC-ROOT-CAUSE-MUST-NOT-LEAK";
    private const string SecretComment = "SYNTHETIC-COMMENT-MUST-NOT-LEAK";

    private static readonly NotificationOptions Options = new() { AppBaseUrl = "https://localhost:4200", TeamsChannelKey = "test-channel" };

    private static readonly Dictionary<Guid, UserInfo> Users = new()
    {
        [Initiator] = new(Initiator, "Initiator A", "initiator-a@acme.test", CarRole.Initiator),
        [Owner] = new(Owner, "Owner A", "owner-a@acme.test", CarRole.Owner),
        [Approver] = new(Approver, "Approver A", "approver-a@acme.test", CarRole.Approver),
    };

    /// <summary>A CAR whose long-text fields contain marker strings, rejected once with a marker comment.</summary>
    private static CorrectiveActionRequest RejectedCar()
    {
        var initiator = new Actor(Initiator, CarRole.Initiator);
        var owner = new Actor(Owner, CarRole.Owner);
        var approver = new Actor(Approver, CarRole.Approver);
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        var car = CorrectiveActionRequest.Create(Guid.NewGuid(), "CAR-2026-0100", new CarFieldUpdate
        {
            Title = "Weld porosity", Description = SecretDescription, Source = CarSource.InternalAudit, Severity = Severity.High,
            Plant = "Acme Rockets - Plant 1", OwnerId = Owner, ApproverId = Approver, DueDate = today.AddDays(5),
        }, initiator, Now).Value;
        car.Transition(CarStatus.Open, null, initiator, Now, today);
        car.Transition(CarStatus.Containment, null, owner, Now, today);
        car.UpdateFields(new CarFieldUpdate { ContainmentAction = "c" }, owner, Now);
        car.Transition(CarStatus.RootCauseAnalysis, null, owner, Now, today);
        car.UpdateFields(new CarFieldUpdate { RootCause = SecretRootCause }, owner, Now);
        car.Transition(CarStatus.CorrectiveAction, null, owner, Now, today);
        car.UpdateFields(new CarFieldUpdate { CorrectiveActionPlan = "p" }, owner, Now);
        car.Transition(CarStatus.Verification, null, owner, Now, today);
        car.Transition(CarStatus.CorrectiveAction, SecretComment, approver, Now, today);
        return car;
    }

    [Fact]
    public void FR40_Car_opened_queues_owner_and_approver_emails_plus_one_Teams_card()
    {
        var car = RejectedCar();
        var messages = NotificationComposer.ForEvent(NotificationEvent.CarOpened, Guid.NewGuid(), car, Users, Options, Now);

        Assert.Equal(["approver-a@acme.test", "owner-a@acme.test"],
            messages.Where(m => m.Channel == NotificationChannel.Email).Select(m => m.Recipient).Order());
        Assert.Single(messages, m => m.Channel == NotificationChannel.Teams && m.Recipient == "test-channel");
        Assert.Equal(messages.Count, messages.Select(m => m.DedupKey).Distinct().Count());
    }

    [Fact]
    public void FR45_Same_event_produces_the_same_dedup_keys_different_occurrences_do_not()
    {
        var car = RejectedCar();
        var eventId = Guid.NewGuid();
        var a = NotificationComposer.ForEvent(NotificationEvent.Rejected, eventId, car, Users, Options, Now).Select(m => m.DedupKey);
        var b = NotificationComposer.ForEvent(NotificationEvent.Rejected, eventId, car, Users, Options, Now).Select(m => m.DedupKey);
        var c = NotificationComposer.ForEvent(NotificationEvent.Rejected, Guid.NewGuid(), car, Users, Options, Now).Select(m => m.DedupKey);
        Assert.Equal(a, b);
        Assert.Empty(a.Intersect(c));
    }

    [Theory]
    [InlineData(NotificationEvent.CarOpened)]
    [InlineData(NotificationEvent.Rejected)]
    [InlineData(NotificationEvent.Closed)]
    [InlineData(NotificationEvent.Overdue)]
    public void FR44_Messages_never_contain_description_root_cause_or_comments(NotificationEvent e)
    {
        var car = RejectedCar();
        var payload = NotificationComposer.ForCar(e, car, Options);
        var email = NotificationComposer.RenderEmail("x@acme.test", payload);
        var card = NotificationComposer.RenderTeamsCard("c", payload);
        foreach (var text in new[] { NotificationComposer.Serialize(payload), email.HtmlBody, email.PlainTextBody, email.Subject, card.AdaptiveCardJson })
        {
            Assert.DoesNotContain(SecretDescription, text);
            Assert.DoesNotContain(SecretRootCause, text);
            Assert.DoesNotContain(SecretComment, text);
        }
        Assert.Contains("CAR-2026-0100", email.HtmlBody);
        Assert.Contains($"/cars/{car.Id}", email.HtmlBody);
    }

    [Fact]
    public void Email_html_is_encoded()
    {
        var payload = new NotificationPayload("CarOpened", "CAR-1", "<script>alert(1)</script>", "High", "Open", null, "x", "https://localhost/cars/1");
        Assert.DoesNotContain("<script>", NotificationComposer.RenderEmail("a@acme.test", payload).HtmlBody);
    }

    // ---------------------------------------------------------------- redirect decorator (FR-46)

    private sealed class Recording : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct) { Sent.Add(message); return Task.CompletedTask; }
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Car.Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static readonly EmailMessage Msg = new("owner-a@acme.test", "Subject", "<p/>", "text");

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    [InlineData("Staging")]
    public async Task FR46_Outside_production_every_email_goes_to_the_test_mailbox(string environment)
    {
        var inner = new Recording();
        var sender = new RedirectingEmailSender(inner, Microsoft.Extensions.Options.Options.Create(new NotificationOptions { RedirectAllEmailTo = "car-test-mailbox@acme.test" }), new Env(environment));
        await sender.SendAsync(Msg, CancellationToken.None);
        Assert.Equal("car-test-mailbox@acme.test", Assert.Single(inner.Sent).To);
    }

    [Fact]
    public async Task FR46_Missing_redirect_outside_production_fails_closed()
    {
        var inner = new Recording();
        var sender = new RedirectingEmailSender(inner, Microsoft.Extensions.Options.Options.Create(new NotificationOptions()), new Env("Development"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(Msg, CancellationToken.None));
        Assert.Empty(inner.Sent);
    }

    // ---------------------------------------------------------------- retry/back-off (FR-45)

    [Fact]
    public void FR45_Failed_sends_back_off_exponentially_and_stop_after_max_attempts()
    {
        var m = OutboxMessage.Create(null, NotificationEvent.CarOpened, NotificationChannel.Email, "a@acme.test", null, "{}", "k", Now);
        m.MarkFailed("down", Now, maxAttempts: 3, baseDelay: TimeSpan.FromSeconds(30));
        Assert.Equal(Now.AddSeconds(30), m.NextAttemptAt);
        m.MarkFailed("down", Now, 3, TimeSpan.FromSeconds(30));
        Assert.Equal(Now.AddSeconds(60), m.NextAttemptAt);
        Assert.Equal(OutboxStatus.Pending, m.Status);
        m.MarkFailed("down", Now, 3, TimeSpan.FromSeconds(30));
        Assert.Equal(OutboxStatus.Failed, m.Status);
    }
}
