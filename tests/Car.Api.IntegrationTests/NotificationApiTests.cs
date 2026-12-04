using System.Net;
using Car.Api.IntegrationTests.Infrastructure;
using Car.Application.Reminders;
using Car.Domain.Cars;
using Car.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Car.Api.IntegrationTests;

/// <summary>US-08 and FR-40 to FR-46 with fake senders (no live sends) and a controllable clock.</summary>
[Collection(ApiCollection.Name)]
public sealed class NotificationApiTests(CarApiFactory f)
{
    private readonly ApiSteps _steps = new(f);

    private Task<List<OutboxMessage>> OutboxFor(Guid carId) =>
        f.WithDbAsync(db => db.OutboxMessages.AsNoTracking().Where(o => o.CarId == carId).ToListAsync());

    [Fact]
    public async Task US08_Opening_queues_one_email_each_for_owner_and_approver_and_one_Teams_card()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        var outbox = await OutboxFor(car.Id);

        var opened = outbox.Where(o => o.EventType == nameof(NotificationEvent.CarOpened)).ToList();
        Assert.Equal(["approver-a@acme.test", "owner-a@acme.test"], opened.Where(o => o.Channel == NotificationChannel.Email).Select(o => o.Recipient).Order());
        Assert.Single(opened, o => o.Channel == NotificationChannel.Teams);
        Assert.Equal(outbox.Count, outbox.Select(o => o.DedupKey).Distinct().Count());
        Assert.All(outbox, o => Assert.DoesNotContain("Synthetic: porosity", o.PayloadJson)); // FR-44
    }

    [Fact]
    public async Task FR40_Each_event_notifies_the_right_people()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Verification);
        car = await _steps.TransitionOkAsync(await f.As(ApiSteps.Approver), car, CarStatus.CorrectiveAction, "SYNTHETIC-REJECT-REASON");
        var outbox = await OutboxFor(car.Id);

        Assert.Equal(["approver-a@acme.test"], outbox.Where(o => o.EventType == "SentToVerification").Select(o => o.Recipient));
        Assert.Equal(["owner-a@acme.test"], outbox.Where(o => o.EventType == "Rejected").Select(o => o.Recipient));
        Assert.All(outbox, o => Assert.DoesNotContain("SYNTHETIC-REJECT-REASON", o.PayloadJson));
        Assert.DoesNotContain(outbox, o => o.EventType is "Containment" or "RootCauseAnalysis");
    }

    [Fact]
    public async Task FR46_Dispatched_email_goes_only_to_the_test_mailbox()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Open);
        await f.DispatchOutboxAsync();

        var mine = f.Email.Sent.Where(m => m.Subject.Contains(car.Number)).ToList();
        Assert.Equal(2, mine.Count);
        Assert.All(mine, m => Assert.Equal(CarApiFactory.TestMailbox, m.To));
        Assert.Contains(f.Teams.Posted, c => c.AdaptiveCardJson.Contains(car.Number));
    }

    [Fact]
    public async Task US08_FR45_Email_outage_never_blocks_the_action_and_the_message_is_retried()
    {
        var owner = await f.As(ApiSteps.Owner);
        var car = await _steps.NewCarInAsync(CarStatus.CorrectiveAction);
        await f.DispatchOutboxAsync();

        f.Email.Fail = true;
        try
        {
            car = await _steps.UpdateOkAsync(owner, car, new { correctiveActionPlan = "Plan" });
            var response = await _steps.TransitionAsync(owner, car, CarStatus.Verification);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); // user action succeeds
            await f.DispatchOutboxAsync();

            var pending = Assert.Single(await OutboxFor(car.Id), o => o.EventType == "SentToVerification");
            Assert.Equal(OutboxStatus.Pending, pending.Status);
            Assert.Equal(1, pending.Attempts);
            Assert.Null(pending.SentAt);
            Assert.True(pending.NextAttemptAt > f.Time.GetUtcNow());
        }
        finally
        {
            f.Email.Fail = false;
        }

        // Service recovers; after the back-off the message is delivered.
        f.Time.Advance(TimeSpan.FromMinutes(5));
        await f.DispatchOutboxAsync();
        var sent = Assert.Single(await OutboxFor(car.Id), o => o.EventType == "SentToVerification");
        Assert.Equal(OutboxStatus.Sent, sent.Status);
        Assert.NotNull(sent.SentAt);
    }

    [Fact]
    public async Task FR42_FR43_Reminders_due_soon_overdue_digest_and_no_duplicates_on_rerun()
    {
        var today = DateOnly.FromDateTime(f.Time.GetUtcNow().UtcDateTime);
        var dueSoon = await _steps.NewCarInAsync(CarStatus.Open, severity: "Low", due: today.AddDays(3));
        var overdueHigh = await _steps.NewCarInAsync(CarStatus.Open, severity: "High", due: today);
        var overdueLow = await _steps.NewCarInAsync(CarStatus.Open, severity: "Low", due: today);

        // Move the fake clock two days ahead: both "today" CARs are now overdue; dueSoon is 1 day away.
        f.Time.Advance(TimeSpan.FromDays(2));
        var later = today.AddDays(2);

        using var scope = f.Services.CreateScope();
        var reminders = scope.ServiceProvider.GetRequiredService<ReminderService>();

        var first = await reminders.RunAsync(later, CancellationToken.None);
        Assert.True(first.OverdueCars >= 2);
        Assert.Equal(["owner-a@acme.test"], (await OutboxFor(overdueLow.Id)).Where(o => o.EventType == "Overdue").Select(o => o.Recipient));
        Assert.Equal(["approver-a@acme.test", "owner-a@acme.test"],
            (await OutboxFor(overdueHigh.Id)).Where(o => o.EventType == "Overdue").Select(o => o.Recipient).Order());
        var digest = await f.WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(o => o.DedupKey == NotificationRules.OverdueDigestDedupKey(later)));
        Assert.Contains(overdueHigh.Number, digest.PayloadJson);

        var second = await reminders.RunAsync(later, CancellationToken.None);
        Assert.Equal(0, second.MessagesQueued); // same day: no duplicate logical notifications

        // Due-soon: exactly 3 days before the due date (run "as of" the original day).
        await reminders.RunAsync(today, CancellationToken.None);
        Assert.Equal(["owner-a@acme.test"], (await OutboxFor(dueSoon.Id)).Where(o => o.EventType == "DueSoon").Select(o => o.Recipient));

        // Next day: a new overdue reminder is allowed.
        Assert.True((await reminders.RunAsync(later.AddDays(1), CancellationToken.None)).MessagesQueued > 0);
    }

    [Fact]
    public async Task Owner_reassignment_notifies_the_new_owner()
    {
        var car = await _steps.NewCarInAsync(CarStatus.Containment);
        var approver = await f.As(ApiSteps.Approver);
        var response = await approver.PostAsync($"/api/cars/{car.Id}/reassign",
            System.Net.Http.Json.JsonContent.Create(new { newOwnerId = f.Users["owner-c@acme.test"], rowVersion = car.RowVersion }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["owner-c@acme.test"], (await OutboxFor(car.Id)).Where(o => o.EventType == "OwnerReassigned").Select(o => o.Recipient));
    }
}
