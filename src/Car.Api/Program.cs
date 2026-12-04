using System.Text.Json.Serialization;
using Car.Api.Endpoints;
using Car.Api.Errors;
using Car.Api.Security;
using Car.Domain.Cars;
using Car.Infrastructure;
using Car.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddCarInfrastructure(builder.Configuration, builder.Environment);
if (builder.Configuration.GetValue("BackgroundWorkers:Enabled", true))
{
    builder.Services.AddCarBackgroundWorkers();
}
else
{
    // Tests drive the dispatcher directly (DispatchOnceAsync) instead of the timer loop.
    builder.Services.AddSingleton<Car.Infrastructure.Notifications.OutboxDispatcher>();
}

// ---------------------------------------------------------------- identity & auth (local username/password)
builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 12;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.AllowedForNewUsers = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddCarIdentityStores()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "__Host-car-session";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    // APIs never redirect to a login page.
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
});

builder.Services.AddScoped<IClaimsTransformation, CarRolesClaimsTransformation>();
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()) // deny by default
    .AddPolicy(CarPolicies.CarUser, p => p.RequireAuthenticatedUser().RequireRole(CarRoleNames.All));
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemAuthorizationResultHandler>();

builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = AntiforgeryMiddleware.HeaderName;
    o.Cookie.Name = "__Host-car-af";
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
});

// ---------------------------------------------------------------- API plumbing
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict; // precise OpenAPI integer types
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddOpenApi("v1");
builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(180); o.IncludeSubDomains = true; });

var app = builder.Build();

app.UseExceptionHandler();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<AntiforgeryMiddleware>();

// OpenAPI contract: anonymous only in Development; requires sign-in elsewhere.
var openApi = app.MapOpenApi("/openapi/{documentName}.json");
if (app.Environment.IsDevelopment()) openApi.AllowAnonymous();

app.MapDefaultEndpoints();
app.MapAuthEndpoints();
app.MapCarApi();

app.Run();

/// <summary>Entry point marker for WebApplicationFactory.</summary>
public partial class Program;
