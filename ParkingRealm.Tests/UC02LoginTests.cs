using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC02")]
public class UC02LoginTests(ApiFactory factory)
{
    // UC02: Correct credentials establish a session even when email casing differs.
    [Fact]
    public async Task Valid_login_restores_the_registered_user()
    {
        // Arrange
        using var client = factory.CreateClient();
        var user = await BookingCustomer.RegisterAsync(client);

        // Act
        using var response = await client.PostAsJsonAsync("/api/auth/login",
            new { email = user.Email!.ToUpperInvariant(), user.Password });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var current = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(user.Email, current.GetProperty("email").GetString());
        Assert.False(current.GetProperty("isAdministrator").GetBoolean());
    }

    // UC02: A wrong password does not start a session.
    [Fact]
    public async Task Wrong_password_denies_access()
    {
        // Arrange
        using var client = factory.CreateClient();
        var user = await BookingCustomer.RegisterAsync(client);

        // Act
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { user.Email, password = "Wrong-password1!" });

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
}
