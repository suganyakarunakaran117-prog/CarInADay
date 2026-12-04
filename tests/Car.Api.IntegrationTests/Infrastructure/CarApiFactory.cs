using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Car.Application.Abstractions;
using Car.Application.Notifications;
using Car.Infrastructure.Identity;
using Car.Infrastructure.Notifications;
using Car.Infrastructure.Persistence;
using Car.Infrastructure.Seed;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Car.Api.IntegrationTests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<CarApiFactory>
{
    public const string Name = "api";
}

/// <summary>
/// Real app + real SQL Server (LocalDB) database created per test run from the migrations, with a controllable
/// clock and recording (never live) email/Teams senders. Environment "Testing" = non-production, so the redirect applies.
/// </summary>
public sealed class CarApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestMailbox = "redirect-mailbox@acme.test";
    public static readonly DateTimeOffset StartTime = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly string _dbName = $"CarInADay_Tests_{Guid.NewGuid():N}";
    public string AttachmentRoot { get; } = Path.Combine(Path.GetTempPath(), "car-it", Guid.NewGuid().ToString("N"));
    public FakeTimeProvider Time { get; } = new(StartTime);
    public RecordingEmailSender Email { get; } = new();
    public RecordingTeamsSender Teams { get; } = new();
    public Dictionary<string, Guid> Users { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Generated per run, never stored anywhere.</summary>
    public string Password { get; } = "It-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

    private string ConnectionString =>
        $@"Server={Environment.GetEnvironmentVariable("CARDB_TEST_SERVER") ?? @"(localdb)\MSSQLLocalDB"};Database={_dbName};Trusted_Connection=True;MultipleActiveResultSets=False";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CarDb", ConnectionString);
        builder.UseSetting("BackgroundWorkers:Enabled", "false");
        builder.UseSetting("Notifications:RedirectAllEmailTo", TestMailbox);
        builder.UseSetting("Notifications:EmailProvider", "File");
        builder.UseSetting("AttachmentStorage:RootPath", AttachmentRoot);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);

            // Fakes only: no live sends in tests. The real redirect decorator still wraps the fake.
            services.RemoveAll<IEmailSender>();
            services.AddScoped<IEmailSender>(sp => new RedirectingEmailSender(Email,
                sp.GetRequiredService<IOptions<NotificationOptions>>(), sp.GetRequiredService<IHostEnvironment>()));
            services.RemoveAll<ITeamsSender>();
            services.AddSingleton<ITeamsSender>(Teams);

            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.Configure<AuthenticationOptions>(o =>
            {
                o.DefaultScheme = TestAuthHandler.SchemeName;
                o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                o.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                o.DefaultForbidScheme = TestAuthHandler.SchemeName;
            });
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CarDbContext>();
        await db.Database.MigrateAsync();

        await scope.ServiceProvider.GetRequiredService<UserProvisioner>().ProvisionSyntheticAsync(Password);
        // Extra synthetic accounts for edge cases.
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        foreach (var (email, role) in new[] { ("owner-d@acme.test", "Car.Owner"), ("initiator-c@acme.test", "Car.Initiator") })
        {
            var u = new AppUser { Id = Guid.NewGuid(), Email = email, UserName = email, DisplayName = email, EmailConfirmed = true };
            await users.CreateAsync(u, Password);
            await users.AddToRoleAsync(u, role);
        }
        foreach (var u in await db.Users.AsNoTracking().ToListAsync()) Users[u.Email!] = u.Id;

        var csv = await File.ReadAllTextAsync(FindRepoFile("data", "car-seed.csv"));
        var report = await scope.ServiceProvider.GetRequiredService<SeedImporter>().ImportAsync(csv, CancellationToken.None);
        if (report.HasErrors) throw new InvalidOperationException(string.Join("; ", report.Errors));
    }

    public new async Task DisposeAsync()
    {
        try
        {
            using var scope = Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<CarDbContext>().Database.EnsureDeletedAsync();
        }
        finally
        {
            if (Directory.Exists(AttachmentRoot)) Directory.Delete(AttachmentRoot, recursive: true);
            await base.DisposeAsync();
        }
    }

    public static string FindRepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(Path.Combine(parts));
    }

    /// <summary>An anonymous client (no identity).</summary>
    public HttpClient Anonymous() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    /// <summary>A client acting as a synthetic user, with a valid anti-forgery token.</summary>
    public async Task<HttpClient> As(string email)
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, Users[email].ToString());
        await AddCsrfAsync(client);
        return client;
    }

    public static async Task AddCsrfAsync(HttpClient client)
    {
        var response = await client.GetAsync("/auth/csrf");
        response.EnsureSuccessStatusCode();
        var cookie = response.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
        var token = Uri.UnescapeDataString(cookie.Split(';')[0]["XSRF-TOKEN=".Length..]);
        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", token);
    }

    public async Task<int> DispatchOutboxAsync()
    {
        var total = 0;
        int processed;
        do
        {
            processed = await Services.GetRequiredService<OutboxDispatcher>().DispatchOnceAsync(CancellationToken.None);
            total += processed;
        } while (processed > 0 && total < 1000);
        return total;
    }

    public async Task<T> WithDbAsync<T>(Func<CarDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<CarDbContext>());
    }

    public async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json))!;
}
