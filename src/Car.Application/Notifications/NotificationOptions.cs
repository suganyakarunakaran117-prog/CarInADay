namespace Car.Application.Notifications;

/// <summary>Options pattern. Bound from configuration section "Notifications".</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Base URL used for deep links in messages (the Angular app).</summary>
    public string AppBaseUrl { get; set; } = "https://localhost:4200";

    /// <summary>
    /// Non-production redirect (FR-46): every email goes to this test mailbox. Required outside Production;
    /// sending fails closed when it is missing.
    /// </summary>
    public string? RedirectAllEmailTo { get; set; }

    /// <summary>Logical key of the Teams channel that receives CAR cards (a test channel outside production).</summary>
    public string TeamsChannelKey { get; set; } = "car-test-channel";

    public int MaxAttempts { get; set; } = 8;
    public int BaseRetryDelaySeconds { get; set; } = 30;
    public int PollIntervalSeconds { get; set; } = 10;
    public int BatchSize { get; set; } = 20;

    /// <summary>"File" (writes messages to a local folder) or "Acs" (Azure Communication Services).</summary>
    public string EmailProvider { get; set; } = "File";

    /// <summary>"File" (writes Adaptive Card JSON to a local folder) until the Agents SDK bot is provisioned.</summary>
    public string TeamsProvider { get; set; } = "File";

    /// <summary>Folder for the File providers (outside the repo by default).</summary>
    public string FileDropFolder { get; set; } = ".car-data/notifications";

    public AcsEmailOptions Acs { get; set; } = new();
}

public sealed class AcsEmailOptions
{
    /// <summary>ACS endpoint, e.g. https://&lt;resource&gt;.communication.azure.com. Not a secret; auth uses DefaultAzureCredential.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Azure-managed sender, e.g. DoNotReply@&lt;guid&gt;.azurecomm.net.</summary>
    public string? SenderAddress { get; set; }
}

public sealed class PlantOptions
{
    public const string SectionName = "Plant";

    /// <summary>IANA or Windows time zone id for the plant; due dates and reminders use it.</summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>Local time of the daily reminder run (HH:mm).</summary>
    public string ReminderTime { get; set; } = "07:00";
}
