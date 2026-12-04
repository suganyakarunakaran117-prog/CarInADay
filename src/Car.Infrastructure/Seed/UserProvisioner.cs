using Car.Domain.Cars;
using Car.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Car.Infrastructure.Seed;

/// <summary>
/// Protected bootstrap for synthetic users and role grants (administrator/dev tool, never an API).
/// Passwords are supplied at run time (environment variable or prompt) and never stored in the repository.
/// </summary>
public sealed class UserProvisioner(UserManager<AppUser> users, RoleManager<IdentityRole<Guid>> roles)
{
    /// <summary>Synthetic aliases used by car-seed.csv, plus one signed-in user with no CAR role.</summary>
    public static IReadOnlyList<(string Email, string DisplayName, string? Role)> SyntheticUsers { get; } =
    [
        ("initiator-a@acme.test", "Initiator A (synthetic)", CarRoleNames.Initiator),
        ("initiator-b@acme.test", "Initiator B (synthetic)", CarRoleNames.Initiator),
        ("owner-a@acme.test", "Owner A (synthetic)", CarRoleNames.Owner),
        ("owner-b@acme.test", "Owner B (synthetic)", CarRoleNames.Owner),
        ("owner-c@acme.test", "Owner C (synthetic)", CarRoleNames.Owner),
        ("approver-a@acme.test", "Approver A (synthetic)", CarRoleNames.Approver),
        ("approver-b@acme.test", "Approver B (synthetic)", CarRoleNames.Approver),
        ("norole@acme.test", "No-role user (synthetic)", null),
    ];

    public async Task EnsureRolesAsync()
    {
        foreach (var name in CarRoleNames.All)
        {
            if (!await roles.RoleExistsAsync(name)) await roles.CreateAsync(new IdentityRole<Guid>(name));
        }
    }

    public async Task<IReadOnlyList<string>> ProvisionSyntheticAsync(string password)
    {
        await EnsureRolesAsync();
        var log = new List<string>();
        foreach (var (email, display, role) in SyntheticUsers)
        {
            var user = await users.FindByEmailAsync(email);
            if (user is null)
            {
                user = new AppUser { Id = Guid.NewGuid(), UserName = email, Email = email, EmailConfirmed = true, DisplayName = display };
                var created = await users.CreateAsync(user, password);
                if (!created.Succeeded)
                {
                    log.Add($"{email}: FAILED - {string.Join("; ", created.Errors.Select(e => e.Description))}");
                    continue;
                }
                log.Add($"{email}: created");
            }
            else
            {
                log.Add($"{email}: already exists (password unchanged)");
            }

            if (role is not null && !await users.IsInRoleAsync(user, role))
            {
                await users.AddToRoleAsync(user, role);
                log.Add($"{email}: granted {role}");
            }
        }
        return log;
    }

    public async Task<string> GrantAsync(string email, string role)
    {
        if (!CarRoleNames.All.Contains(role)) return $"Unknown role '{role}'. Use one of: {string.Join(", ", CarRoleNames.All)}";
        await EnsureRolesAsync();
        var user = await users.FindByEmailAsync(email);
        if (user is null) return $"No user {email}.";
        if (await users.IsInRoleAsync(user, role)) return $"{email} already has {role}.";
        var result = await users.AddToRoleAsync(user, role);
        return result.Succeeded ? $"Granted {role} to {email}." : string.Join("; ", result.Errors.Select(e => e.Description));
    }

    public async Task<string> RevokeAsync(string email, string role)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is null) return $"No user {email}.";
        var result = await users.RemoveFromRoleAsync(user, role);
        return result.Succeeded ? $"Revoked {role} from {email}." : string.Join("; ", result.Errors.Select(e => e.Description));
    }

    public Task<List<AppUser>> ListAsync() => users.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync();
}
