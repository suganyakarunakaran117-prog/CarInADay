using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.History;
using Car.Domain.Notifications;
using Car.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Car.Infrastructure.Persistence;

public sealed class CarDbContext(DbContextOptions<CarDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public const string CarNumberSequence = "CarNumberSequence";

    public DbSet<CorrectiveActionRequest> Cars => Set<CorrectiveActionRequest>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<CarHistoryEntry> CarHistory => Set<CarHistoryEntry>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Friendlier Identity table names (conceptual model: Users, UserRoles).
        builder.Entity<AppUser>(b =>
        {
            b.ToTable("Users");
            b.Property(u => u.DisplayName).HasMaxLength(200).IsRequired();
        });
        builder.Entity<IdentityRole<Guid>>().ToTable("Roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");

        builder.HasSequence<long>(CarNumberSequence).StartsAt(1).IncrementsBy(1);

        builder.ApplyConfigurationsFromAssembly(typeof(CarDbContext).Assembly);
    }
}
