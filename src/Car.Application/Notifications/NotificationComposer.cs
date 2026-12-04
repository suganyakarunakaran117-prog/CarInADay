using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Car.Application.Abstractions;
using Car.Domain.Cars;
using Car.Domain.Notifications;

namespace Car.Application.Notifications;

public sealed record DigestItem(string CarNumber, string Title, string Severity, string? DueDate, string Link);

/// <summary>
/// The only content a notification may carry (FR-44). There is deliberately no field for the description,
/// root cause, other long text, comments or attachments, so they cannot leak into a message.
/// </summary>
public sealed record NotificationPayload(
    string Event,
    string CarNumber,
    string Title,
    string Severity,
    string Status,
    string? DueDate,
    string WhatChanged,
    string Link,
    IReadOnlyList<DigestItem>? Items = null);

public static class NotificationComposer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(NotificationPayload payload) => JsonSerializer.Serialize(payload, Json);

    public static NotificationPayload Deserialize(string json) =>
        JsonSerializer.Deserialize<NotificationPayload>(json, Json) ?? throw new InvalidOperationException("Empty payload");

    public static string CarLink(NotificationOptions options, Guid carId) =>
        $"{options.AppBaseUrl.TrimEnd('/')}/cars/{carId}";

    public static string WhatChanged(NotificationEvent e, CorrectiveActionRequest car) => e switch
    {
        NotificationEvent.CarOpened => "CAR opened. You are named as owner or approver.",
        NotificationEvent.SentToVerification => "Corrective action sent to verification.",
        NotificationEvent.Rejected => "Verification rejected. The CAR is back in Corrective Action; open it to see why.",
        NotificationEvent.Closed => "CAR closed after verification.",
        NotificationEvent.Cancelled => "CAR cancelled by an approver.",
        NotificationEvent.OwnerReassigned => "You are now the owner of this CAR.",
        NotificationEvent.DueSoon => $"Due in {NotificationRules.DueSoonDays} days.",
        NotificationEvent.Overdue => $"Overdue: the due date {Format(car.DueDate)} has passed.",
        _ => e.ToString(),
    };

    public static NotificationPayload ForCar(NotificationEvent e, CorrectiveActionRequest car, NotificationOptions options) => new(
        e.ToString(),
        car.Number,
        car.Title,
        car.Severity?.ToString() ?? "-",
        car.Status.ToString(),
        Format(car.DueDate),
        WhatChanged(e, car),
        CarLink(options, car.Id));

    /// <summary>Builds the outbox rows for a workflow/domain event: one email per distinct recipient, plus a Teams card if the rule says so.</summary>
    public static IReadOnlyList<OutboxMessage> ForEvent(
        NotificationEvent e, Guid eventId, CorrectiveActionRequest car,
        IReadOnlyDictionary<Guid, UserInfo> users, NotificationOptions options, DateTimeOffset now)
    {
        var rule = NotificationRules.For(e);
        var payloadJson = Serialize(ForCar(e, car, options));
        var messages = new List<OutboxMessage>();

        foreach (var userId in NotificationRules.ResolveRecipients(car, rule.EmailTo))
        {
            if (!users.TryGetValue(userId, out var user) || string.IsNullOrWhiteSpace(user.Email)) continue;
            messages.Add(OutboxMessage.Create(car.Id, e, NotificationChannel.Email, user.Email, userId, payloadJson,
                NotificationRules.EventDedupKey(e, car.Id, eventId, userId.ToString("N")), now));
        }

        if (rule.TeamsChannel)
        {
            messages.Add(OutboxMessage.Create(car.Id, e, NotificationChannel.Teams, options.TeamsChannelKey, null, payloadJson,
                NotificationRules.EventDedupKey(e, car.Id, eventId, "teams"), now));
        }
        return messages;
    }

    public static string Format(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    // ------------------------------------------------------------------ rendering

    public static EmailMessage RenderEmail(string to, NotificationPayload p)
    {
        var subject = p.Items is { Count: > 0 }
            ? $"[CAR] Overdue CARs digest ({p.Items.Count})"
            : $"[{p.CarNumber}] {p.WhatChanged}";

        var e = (string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
        var html = new StringBuilder()
            .Append("<!DOCTYPE html><html><body style=\"font-family:Segoe UI,Arial,sans-serif\">")
            .Append($"<h2>{e(p.CarNumber)}: {e(p.Title)}</h2>")
            .Append($"<p>{e(p.WhatChanged)}</p>")
            .Append("<table>")
            .Append($"<tr><th align=\"left\">Severity</th><td>{e(p.Severity)}</td></tr>")
            .Append($"<tr><th align=\"left\">Status</th><td>{e(p.Status)}</td></tr>")
            .Append($"<tr><th align=\"left\">Due date</th><td>{e(p.DueDate)}</td></tr>")
            .Append("</table>")
            .Append($"<p><a href=\"{e(p.Link)}\">Open the CAR</a> (sign-in required)</p>")
            .Append("</body></html>")
            .ToString();

        var text = $"{p.CarNumber}: {p.Title}\n{p.WhatChanged}\nSeverity: {p.Severity}\nStatus: {p.Status}\nDue date: {p.DueDate}\n{p.Link}\n";
        return new EmailMessage(to, subject, html, text);
    }

    /// <summary>Adaptive Card 1.5 JSON for the Teams channel.</summary>
    public static TeamsCard RenderTeamsCard(string channelKey, NotificationPayload p)
    {
        object body;
        string title;
        if (p.Items is { Count: > 0 })
        {
            title = $"Overdue CARs ({p.Items.Count})";
            body = new object[]
            {
                new { type = "TextBlock", text = title, weight = "Bolder", size = "Medium", wrap = true },
                new
                {
                    type = "FactSet",
                    facts = p.Items.Select(i => new { title = i.CarNumber, value = $"{i.Title} · {i.Severity} · due {i.DueDate}" }).ToArray(),
                },
            };
        }
        else
        {
            title = $"{p.CarNumber}: {p.Title}";
            body = new object[]
            {
                new { type = "TextBlock", text = title, weight = "Bolder", size = "Medium", wrap = true },
                new { type = "TextBlock", text = p.WhatChanged, wrap = true },
                new
                {
                    type = "FactSet",
                    facts = new[]
                    {
                        new { title = "Severity", value = p.Severity },
                        new { title = "Status", value = p.Status },
                        new { title = "Due date", value = p.DueDate ?? string.Empty },
                    },
                },
            };
        }

        var card = new Dictionary<string, object>
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.5",
            ["body"] = body,
            ["actions"] = new[] { new { type = "Action.OpenUrl", title = "Open CAR", url = p.Link } },
        };
        return new TeamsCard(channelKey, title, JsonSerializer.Serialize(card));
    }
}
