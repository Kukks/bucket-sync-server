using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BucketSync.Api.Tests;

/// <summary>
/// CORS is opt-in via Cors:AllowedOrigins so an unconfigured deployment behaves exactly as it did
/// before the setting existed. Credentials are deliberately never enabled: clients send an explicit
/// Authorization header rather than cookies, so a wildcard origin stays legal.
/// </summary>
public class CorsTests
{
    private const string Origin = "https://wallet.example";

    private static WebApplicationFactory<Program> Factory(string? allowedOrigins) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            if (allowedOrigins is not null) b.UseSetting("Cors:AllowedOrigins", allowedOrigins);
        });

    private static async Task<HttpResponseMessage> GetWithOriginAsync(HttpClient client, string origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/health");
        req.Headers.Add("Origin", origin);
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task Sends_no_cors_headers_when_unconfigured()
    {
        await using var f = Factory(null);
        var resp = await GetWithOriginAsync(f.CreateClient(), Origin);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Allows_a_configured_origin()
    {
        await using var f = Factory(Origin);
        var resp = await GetWithOriginAsync(f.CreateClient(), Origin);

        Assert.Equal(new[] { Origin }, resp.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Does_not_allow_an_origin_outside_the_list()
    {
        await using var f = Factory(Origin);
        var resp = await GetWithOriginAsync(f.CreateClient(), "https://attacker.example");

        Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Wildcard_allows_any_origin()
    {
        await using var f = Factory("*");
        var resp = await GetWithOriginAsync(f.CreateClient(), "https://anything.example");

        Assert.Equal(new[] { "*" }, resp.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Comma_separated_origins_are_all_allowed()
    {
        await using var f = Factory($"https://a.example, {Origin}");
        var client = f.CreateClient();

        foreach (var origin in new[] { "https://a.example", Origin })
            Assert.Equal(new[] { origin }, (await GetWithOriginAsync(client, origin)).Headers
                .GetValues("Access-Control-Allow-Origin"));
    }

    /// <summary>
    /// The case that actually matters for a browser client: preflight has to clear Authorization
    /// (every bucket call carries a bearer) and Last-Event-ID (SSE resume).
    /// </summary>
    [Fact]
    public async Task Preflight_allows_authorization_and_last_event_id_headers()
    {
        await using var f = Factory("*");
        var req = new HttpRequestMessage(HttpMethod.Options, "/v1/bucket/commit");
        req.Headers.Add("Origin", Origin);
        req.Headers.Add("Access-Control-Request-Method", "POST");
        req.Headers.Add("Access-Control-Request-Headers", "authorization,last-event-id");

        var resp = await f.CreateClient().SendAsync(req);

        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);
        var allowed = string.Join(',', resp.Headers.GetValues("Access-Control-Allow-Headers"));
        Assert.Contains("authorization", allowed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("last-event-id", allowed, StringComparison.OrdinalIgnoreCase);
    }
}
