using Car.Application.Abstractions;
using Car.Application.Attachments;
using Car.Application.Cars;
using Car.Application.Dashboard;
using Car.Application.Notifications;
using Car.Application.Reminders;
using Car.Infrastructure.Files;
using Car.Infrastructure.Health;
using Car.Infrastructure.Identity;
using Car.Infrastructure.Notifications;
using Car.Infrastructure.Persistence;
using Car.Infrastructure.Seed;
using Car.Infrastructure.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Car.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "CarDb";

    /// <summary>Registers persistence, application services, storage and notification adapters.</summary>
    public static IServiceCollection AddCarInfrastructure(this IServiceCollection services, IConfiguration config, IHostEnvironment environment)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddOptions<NotificationOptions>().Bind(config.GetSection(NotificationOptions.SectionName));
        services.AddOptions<PlantOptions>().Bind(config.GetSection(PlantOptions.SectionName));
        services.AddOptions<AttachmentStorageOptions>().Bind(config.GetSection(AttachmentStorageOptions.SectionName));

        services.AddSingleton<DomainEventsInterceptor>();
        services.AddDbContext<CarDbContext>((sp, options) =>
        {
            var cs = config.GetConnectionString(ConnectionStringName)
                     ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");
            options.UseSqlServer(cs);
            options.AddInterceptors(sp.GetRequiredService<DomainEventsInterceptor>());
        });

        // Repository + Unit of Work
        services.AddScoped<ICarRepository, EfCarRepository>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IUserDirectory, EfUserDirectory>();
        services.AddScoped<SqlCarNumberAllocator>();
        services.AddScoped<ICarNumberAllocator>(sp => sp.GetRequiredService<SqlCarNumberAllocator>());
        services.AddScoped<IIdempotencyStore, EfIdempotencyStore>();
        services.AddScoped<INotificationOutbox, EfNotificationOutbox>();
        services.AddSingleton<IPlantClock, PlantClock>();

        // Application services (service layer)
        services.AddScoped<CarService>();
        services.AddScoped<AttachmentService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ReminderService>();

        // Attachments (adapter/strategy: local files now, blob possible later)
        services.AddSingleton<IAttachmentStore>(sp =>
            new LocalFileAttachmentStore(sp.GetRequiredService<IOptions<AttachmentStorageOptions>>(), environment.ContentRootPath));
        services.AddSingleton<IFileTypeInspector, FileTypeInspector>();

        // Notification senders: provider chosen by configuration, always wrapped by the redirect decorator.
        var notificationConfig = config.GetSection(NotificationOptions.SectionName).Get<NotificationOptions>() ?? new NotificationOptions();
        services.AddScoped<IEmailSender>(sp =>
        {
            IEmailSender inner = string.Equals(notificationConfig.EmailProvider, "Acs", StringComparison.OrdinalIgnoreCase)
                ? ActivatorUtilities.CreateInstance<AcsEmailSender>(sp)
                : ActivatorUtilities.CreateInstance<FileDropEmailSender>(sp);
            return new RedirectingEmailSender(inner, sp.GetRequiredService<IOptions<NotificationOptions>>(), environment);
        });
        services.AddScoped<ITeamsSender, FileDropTeamsSender>();

        // Seed/bootstrap tooling
        services.AddScoped<SeedImporter>();
        services.AddScoped<UserProvisioner>();

        services.AddHealthChecks()
            .AddDbContextCheck<CarDbContext>("database", tags: ["ready"])
            .AddCheck<AttachmentStoreHealthCheck>("attachment-store", tags: ["ready"])
            .AddCheck<OutboxHealthCheck>("notifications-outbox", tags: ["ready"]);

        return services;
    }

    public static IdentityBuilder AddCarIdentityStores(this IdentityBuilder builder) =>
        builder.AddEntityFrameworkStores<CarDbContext>();

    /// <summary>Background workers (single instance in the local app).</summary>
    public static IServiceCollection AddCarBackgroundWorkers(this IServiceCollection services)
    {
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<OutboxDispatcher>());
        services.AddHostedService<ReminderJob>();
        return services;
    }
}
