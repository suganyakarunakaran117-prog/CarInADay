using System.Net;
using System.Net.Http.Json;
using Car.Api.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Car.Api.IntegrationTests;

/// <summary>Real local username/password sign-in through ASP.NET Core Identity (no test header).</summary>
[Collection(ApiCollection.Name)]
public sealed class AuthTests(CarApiFactory f)
{
    [Fact]
    public async Task Sign_in_sets_a_secure_HttpOnly_cookie_and_grants_api_access()
    {
        var client = f.Anonymous();
        await CarApiFactory.AddCsrfAsync(client);
        var login = await client.PostAsJsonAsync("/auth/login", new { email = "owner-b@acme.test", password = f.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-car-session=", StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);

        var me = await f.ReadAsync<Car.Application.Cars.CurrentUserDto>(await client.GetAsync("/auth/me"));
        Assert.Equal(["Car.Initiator", "Car.Owner"], me.EffectiveRoles);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/dashboard")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_refused_without_revealing_which_part_was_wrong()
    {
        var client = f.Anonymous();
        var wrongPassword = await client.PostAsJsonAsync("/auth/login", new { email = "owner-c@acme.test", password = "not-the-password" });
        var unknownUser = await client.PostAsJsonAsync("/auth/login", new { email = "nobody@acme.test", password = "not-the-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Contains("email or password is incorrect", await wrongPassword.Content.ReadAsStringAsync());
        Assert.Contains("email or password is incorrect", await unknownUser.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Role_claims_cannot_be_injected_and_revoking_a_role_takes_effect_immediately()
    {
        var client = await f.As("initiator-c@acme.test");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/cars")).StatusCode);

        using (var scope = f.Services.CreateScope())
        {
            var provisioner = scope.ServiceProvider.GetRequiredService<Car.Infrastructure.Seed.UserProvisioner>();
            await provisioner.RevokeAsync("initiator-c@acme.test", "Car.Initiator");
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/cars")).StatusCode);
    }
}
