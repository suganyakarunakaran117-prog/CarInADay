using System.Security.Claims;
using Car.Api.Errors;
using Car.Api.Security;
using Car.Application.Abstractions;
using Car.Application.Cars;
using Car.Domain.Common;
using Car.Infrastructure.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;

namespace Car.Api.Endpoints;

public sealed record LoginRequest(string? Email, string? Password);

/// <summary>Local username/password sign-in (ASP.NET Core Identity). Public sign-in endpoints live outside /api.</summary>
public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/auth").WithTags("Auth");

        auth.MapGet("/csrf", (HttpContext ctx, IAntiforgery antiforgery) =>
        {
            AntiforgeryMiddleware.IssueToken(ctx, antiforgery);
            return Results.NoContent();
        }).AllowAnonymous().WithSummary("Issues the XSRF-TOKEN cookie used for anti-forgery protection.");

        auth.MapPost("/login", async (LoginRequest request, HttpContext ctx, SignInManager<AppUser> signIn,
            UserManager<AppUser> users, IUserDirectory directory, IAntiforgery antiforgery) =>
        {
            const string invalid = "The email or password is incorrect.";
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            {
                return Error.Validation("email", "Email and password are required.").ToProblem(ctx);
            }

            var user = await users.FindByEmailAsync(request.Email.Trim());
            if (user is null)
            {
                return Results.Json(Problems.Create(ctx, 401, ErrorCodes.AuthRequired, invalid), statusCode: 401, contentType: "application/problem+json");
            }

            // Lockout after repeated failures (login throttling).
            var result = await signIn.PasswordSignInAsync(user, request.Password, isPersistent: false, lockoutOnFailure: true);
            if (result.IsLockedOut)
            {
                return Results.Json(Problems.Create(ctx, 401, ErrorCodes.AuthRequired, "Too many failed attempts. Try again later."), statusCode: 401, contentType: "application/problem+json");
            }
            if (!result.Succeeded)
            {
                return Results.Json(Problems.Create(ctx, 401, ErrorCodes.AuthRequired, invalid), statusCode: 401, contentType: "application/problem+json");
            }

            // Re-issue the anti-forgery token for the new identity.
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.UserName ?? string.Empty)], "Identity.Application"));
            AntiforgeryMiddleware.IssueToken(ctx, antiforgery);

            var info = await directory.FindAsync(user.Id, ctx.RequestAborted);
            return Results.Ok(ToDto(info!));
        }).AllowAnonymous().Produces<CurrentUserDto>().ProducesProblem(401).WithSummary("Signs in with email and password; sets a secure, HttpOnly session cookie.");

        auth.MapPost("/logout", async (HttpContext ctx, SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            ctx.Response.Cookies.Delete(AntiforgeryMiddleware.CookieName);
            return Results.NoContent();
        }).RequireAuthorization().WithSummary("Signs out.");

        auth.MapGet("/me", async (HttpContext ctx, IUserDirectory directory, IAntiforgery antiforgery) =>
        {
            var actor = ctx.User.GetActor();
            var info = await directory.FindAsync(actor.UserId, ctx.RequestAborted);
            if (info is null) return Results.Unauthorized();
            AntiforgeryMiddleware.IssueToken(ctx, antiforgery);
            return Results.Ok(ToDto(info));
        }).RequireAuthorization().Produces<CurrentUserDto>().WithSummary("The signed-in user and their CAR roles (may be empty).");
    }

    private static CurrentUserDto ToDto(UserInfo u) =>
        new(u.Id, u.DisplayName, u.Email, CarService.RoleNamesPublic(u.GrantedRoles), CarService.RoleNamesPublic(u.EffectiveRoles));
}
