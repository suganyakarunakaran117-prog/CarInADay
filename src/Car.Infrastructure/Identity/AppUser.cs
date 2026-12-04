using Microsoft.AspNetCore.Identity;

namespace Car.Infrastructure.Identity;

/// <summary>
/// Minimal user record (NFR-04): id, username, display name, email and the Identity password hash.
/// No performance or HR data.
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;
}
