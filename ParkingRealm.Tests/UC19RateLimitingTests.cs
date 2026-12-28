using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace ParkingRealm.Tests;

[Trait("UseCase", "UC19")]
public class UC19RateLimitingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // UC19: After one failed login, the test IP must wait before trying again.
    [Fact]
    public async Task Failed_login_reaches_the_login_limit()
    {
        // Arrange
        using var server = factory.WithWebHostBuilder(builder => builder.UseSetting("LoginSecurity:IpMaxFailedAttempts", "1"));
        using var client = server.CreateClient();
        var user = await BookingCustomer.RegisterAsync(client);
        using var failed = await client.PostAsJsonAsync("/api/auth/login", new { user.Email, password = "Wrong1!" });
        Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);

        // Act
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { user.Email, user.Password });

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }

    // UC19: Different API routes share the same request limit for one IP.
    [Fact]
    public async Task Api_limit_is_shared_across_routes()
    {
        // Arrange
        using var server = factory.WithWebHostBuilder(builder => builder.UseSetting("RateLimiting:PermitLimit", "1"));
        using var client = server.CreateClient();
        using var first = await client.GetAsync("/api/parking-spaces");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Act
        using var response = await client.GetAsync("/api/auth/me");

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }
}
