using System.Net;
using System.Text.Json;
using Car.Api.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Car.Api.IntegrationTests;

/// <summary>
/// Gate G1 / NFR-01 / C6: no anonymous /api/* endpoint, whatever is added later. The endpoint list is discovered
/// at run time, so a new endpoint is covered automatically.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class EndpointSecurityTests(CarApiFactory f)
{
    private List<RouteEndpoint> ApiEndpoints() => f.Services.GetRequiredService<EndpointDataSource>().Endpoints
        .OfType<RouteEndpoint>()
        .Where(e => (e.RoutePattern.RawText ?? string.Empty).TrimStart('/').StartsWith("api", StringComparison.OrdinalIgnoreCase))
        .ToList();

    [Fact]
    public void There_are_api_endpoints_to_check() => Assert.True(ApiEndpoints().Count >= 12);

    [Fact]
    public void Every_api_endpoint_requires_authorization_and_none_allows_anonymous()
    {
        foreach (var endpoint in ApiEndpoints())
        {
            Assert.True(endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null, $"{endpoint.DisplayName} allows anonymous");
            Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
        }
    }

    [Fact]
    public async Task Every_api_endpoint_returns_401_auth_required_to_anonymous_callers()
    {
        var client = f.Anonymous();
        foreach (var endpoint in ApiEndpoints())
        {
            var path = "/" + System.Text.RegularExpressions.Regex.Replace(endpoint.RoutePattern.RawText!.TrimStart('/'), "{[^}]+}", Guid.NewGuid().ToString());
            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (method is "POST" or "PUT") request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
                var response = await client.SendAsync(request);
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path} returned {(int)response.StatusCode}");
                var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal("auth.required", body.RootElement.GetProperty("code").GetString());
            }
        }
    }

    [Theory]
    [InlineData("/api/cars")]
    [InlineData("/api/dashboard")]
    [InlineData("/api/users")]
    public async Task Signed_in_user_without_a_CAR_role_gets_403_auth_no_role(string path)
    {
        var client = await f.As("norole@acme.test");
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("auth.no-role", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unsafe_api_requests_without_the_anti_forgery_token_are_rejected()
    {
        var client = f.Anonymous();
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, f.Users[ApiSteps.Initiator].ToString());
        var response = await client.PostAsync("/api/cars", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("auth.csrf", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Errors_do_not_leak_stack_traces()
    {
        var client = await f.As(ApiSteps.Initiator);
        var response = await client.GetAsync($"/api/cars/{Guid.NewGuid()}");
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("car.not-found", text);
        Assert.DoesNotContain("   at ", text);
    }

    [Fact]
    public async Task Security_headers_are_set()
    {
        var response = await (await f.As(ApiSteps.Initiator)).GetAsync("/api/dashboard");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }
}
