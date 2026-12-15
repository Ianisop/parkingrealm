using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ParkingRealm.Data;

namespace ParkingRealm.Tests;

public class LoginSecurityUseCaseTests(LoginApiFactory factory) : IClassFixture<LoginApiFactory>
{
    [Fact]
    [Trait("UseCase", "UC20")]
    public async Task Successful_login_is_recorded_and_preserves_administrator_access()
    {
        // Arrange
        const string password = "Passw0rd!";
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "Test", LastName = "User" };
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await manager.CreateAsync(user, password)).Succeeded);
            Assert.True((await AdministratorProvisioning.GrantAsync(scope.ServiceProvider, email)).Succeeded);
        }

        using var client = factory.CreateLoginClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email = $"  {email}  ", password });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using (var scope = factory.Services.CreateScope())
        {
            var attempts = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().LoginAttempts.AsNoTracking().ToArrayAsync();
            var attempt = Assert.Single(attempts);
            Assert.Equal(LoginAttemptOutcome.Succeeded, attempt.Outcome);
            Assert.Equal(user.Id, attempt.UserId);
            Assert.Equal(IPAddress.Parse("192.0.2.1").MapToIPv6().ToString(), attempt.IpAddress);
            Assert.InRange(attempt.OccurredAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        }

        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("isAdministrator").GetBoolean());
    }
}
