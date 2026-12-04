using Car.Infrastructure;
using Car.Infrastructure.Identity;
using Car.Infrastructure.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Dev-only protected bootstrap: provisions synthetic users/roles and imports the synthetic seed CSV.
// Not an API; refuses to run outside the Development environment.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

if (!builder.Environment.IsDevelopment())
{
    Console.Error.WriteLine("Refusing to run: the seed/bootstrap tool only runs with DOTNET_ENVIRONMENT=Development.");
    return 2;
}

builder.Services.AddCarInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 12;
        o.Password.RequireNonAlphanumeric = false;
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddCarIdentityStores();

using var host = builder.Build();
using var scope = host.Services.CreateScope();
var sp = scope.ServiceProvider;

var command = string.Join(' ', args.TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).Take(2)).ToLowerInvariant();
string? Option(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

switch (command)
{
    case "users provision":
    {
        var password = Environment.GetEnvironmentVariable("CAR_SEED_PASSWORD") ?? ReadSecret("Password for the synthetic users (min 12 chars): ");
        foreach (var line in await sp.GetRequiredService<UserProvisioner>().ProvisionSyntheticAsync(password)) Console.WriteLine(line);
        return 0;
    }
    case "users grant":
        Console.WriteLine(await sp.GetRequiredService<UserProvisioner>().GrantAsync(Require(args, 2, "email"), Require(args, 3, "role")));
        return 0;
    case "users revoke":
        Console.WriteLine(await sp.GetRequiredService<UserProvisioner>().RevokeAsync(Require(args, 2, "email"), Require(args, 3, "role")));
        return 0;
    case "users list":
        foreach (var u in await sp.GetRequiredService<UserProvisioner>().ListAsync()) Console.WriteLine($"{u.Email,-28} {u.DisplayName}");
        return 0;
    case "import":
    case "import seed":
    {
        var path = Option("--csv") ?? FindSeedCsv();
        if (path is null || !File.Exists(path))
        {
            Console.Error.WriteLine("Seed CSV not found. Pass --csv <path> (default: data/car-seed.csv in the repo).");
            return 1;
        }
        Console.WriteLine($"Importing {Path.GetFullPath(path)} ...");
        var report = await sp.GetRequiredService<SeedImporter>().ImportAsync(await File.ReadAllTextAsync(path), CancellationToken.None);
        Console.WriteLine($"Imported: {report.Imported}");
        foreach (var s in report.Skipped) Console.WriteLine($"Skipped (conflict): {s}");
        foreach (var e in report.Errors) Console.Error.WriteLine($"Error: {e}");
        Console.WriteLine($"CAR number sequence reconciled: next number is at least {report.SequenceAtLeast:D4}.");
        return report.HasErrors ? 1 : 0;
    }
    default:
        Console.WriteLine("""
            Car.SeedImport (Development only)
              users provision                 create synthetic @acme.test users + roles (password from CAR_SEED_PASSWORD or prompt)
              users grant <email> <role>      grant Car.Initiator | Car.Owner | Car.Approver
              users revoke <email> <role>
              users list
              import [--csv <path>]           import data/car-seed.csv (repeatable; never overwrites; no notifications)
            """);
        return command.Length == 0 ? 0 : 1;
}

static string Require(string[] args, int index, string name) =>
    args.Length > index ? args[index] : throw new ArgumentException($"Missing <{name}>.");

static string? FindSeedCsv()
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
    {
        var candidate = Path.Combine(dir.FullName, "data", "car-seed.csv");
        if (File.Exists(candidate)) return candidate;
    }
    return null;
}

static string ReadSecret(string prompt)
{
    Console.Write(prompt);
    var chars = new List<char>();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace) { if (chars.Count > 0) chars.RemoveAt(chars.Count - 1); continue; }
        chars.Add(key.KeyChar);
    }
    Console.WriteLine();
    return new string(chars.ToArray());
}
