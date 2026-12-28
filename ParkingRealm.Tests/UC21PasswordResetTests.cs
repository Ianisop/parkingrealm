using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using ParkingRealm.Data;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC21")]
public class UC21PasswordResetTests(ApiFactory factory)
{
    // UC21: After a password reset, only the new password works.
    [Fact]
    public async Task Reset_link_replaces_the_old_password()
    {
        // Arrange
        var sender = new TestResetSender();
        using var server = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IPasswordResetSender>(sender)));
        using var client = server.CreateClient();
        var user = await BookingCustomer.RegisterAsync(client);
        using var request = await client.PostAsJsonAsync("/api/auth/forgot-password", new { user.Email });
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        Assert.NotNull(sender.Link);
        var query = QueryHelpers.ParseQuery(sender.Link.Query);
        const string newPassword = "NewPassword1!";

        // Act
        using var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            email = query["email"].ToString(), token = query["resetToken"].ToString(), newPassword
        });

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var oldLogin = await client.PostAsJsonAsync("/api/auth/login", new { user.Email, user.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        using var newLogin = await client.PostAsJsonAsync("/api/auth/login", new { user.Email, password = newPassword });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    private sealed class TestResetSender : IPasswordResetSender
    {
        public Uri? Link { get; private set; }

        public Task SendAsync(ApplicationUser user, string resetLink, CancellationToken ct)
        {
            Link = new Uri(resetLink);
            return Task.CompletedTask;
        }
    }
}
