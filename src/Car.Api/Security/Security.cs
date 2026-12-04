using System.Security.Claims;
using Car.Api.Errors;
using Car.Application.Abstractions;
using Car.Application.Cars;
using Car.Domain.Cars;
using Car.Domain.Common;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Car.Api.Security;

public static class CarPolicies
{
    /// <summary>Signed in AND holding at least one CAR role. Applied to the whole /api group.</summary>
    public const string CarUser = "CarUser";
}

public static class ActorExtensions
{
    /// <summary>The actor always comes from the validated principal, never from the request body.</summary>
    public static Actor GetActor(this ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(id, out var userId)) throw new InvalidOperationException("Authenticated principal has no user id.");
        var roles = CarRoleNames.FromNames(user.FindAll(ClaimTypes.Role).Select(c => c.Value));
        return new Actor(userId, roles);
    }
}

/// <summary>
/// Loads CAR roles from the database on every request, so a revoked role takes effect immediately
/// and roles can't be supplied by the client.
/// </summary>
public sealed class CarRolesClaimsTransformation(IUserDirectory users) : IClaimsTransformation
{
    private const string Marker = "car:roles-loaded";

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true || principal.HasClaim(c => c.Type == Marker)) return principal;
        if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return principal;

        var user = await users.FindAsync(userId, CancellationToken.None);
        var identity = new ClaimsIdentity(
            principal.Claims.Where(c => c.Type != ClaimTypes.Role),
            principal.Identity.AuthenticationType, ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim(Marker, "1"));
        if (user is not null)
        {
            foreach (var role in CarService.RoleNamesPublic(user.GrantedRoles)) identity.AddClaim(new Claim(ClaimTypes.Role, role));
        }
        return new ClaimsPrincipal(identity);
    }
}

/// <summary>Writes catalogue ProblemDetails for 401 (auth.required) and 403 (auth.no-role) regardless of auth scheme.</summary>
public sealed class ProblemAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext ctx, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        if (result.Challenged)
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await Problems.WriteAsync(ctx, 401, ErrorCodes.AuthRequired, "Sign-in is required.");
            return;
        }
        if (result.Forbidden)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await Problems.WriteAsync(ctx, 403, ErrorCodes.AuthNoRole, "You have no CAR role. Ask an administrator for access.");
            return;
        }
        await _default.HandleAsync(next, ctx, policy, result);
    }
}

/// <summary>
/// CSRF protection for cookie auth: unsafe /api/* and /auth/logout requests must echo the XSRF token
/// (Angular sends the XSRF-TOKEN cookie back as the X-XSRF-TOKEN header automatically).
/// </summary>
public sealed class AntiforgeryMiddleware(RequestDelegate next, IAntiforgery antiforgery)
{
    public const string HeaderName = "X-XSRF-TOKEN";
    public const string CookieName = "XSRF-TOKEN";

    public async Task InvokeAsync(HttpContext ctx)
    {
        var unsafeMethod = !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method) || HttpMethods.IsOptions(ctx.Request.Method));
        var protectedPath = ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/auth/logout");

        // Only enforce for authenticated requests; anonymous ones get 401 from authorization first.
        if (unsafeMethod && protectedPath && ctx.User.Identity?.IsAuthenticated == true)
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (AntiforgeryValidationException)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await Problems.WriteAsync(ctx, 400, "auth.csrf", "The request is missing a valid anti-forgery token. Reload the page.");
                return;
            }
        }
        await next(ctx);
    }

    public static void IssueToken(HttpContext ctx, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(ctx);
        ctx.Response.Cookies.Append(CookieName, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false, // must be readable by Angular to echo it in the header
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
        });
    }
}

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext ctx)
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        if (!ctx.Request.Path.StartsWithSegments("/openapi"))
        {
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        }
        return next(ctx);
    }
}
