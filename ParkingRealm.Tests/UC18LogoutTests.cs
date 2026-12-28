using System.Net;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC18")]
public class UC18LogoutTests(ApiFactory factory)
{
    // UC18: Logging out removes access to a protected page for both users and administrators.
    [Theory]
    [InlineData(false, "/api/auth/me")]
    [InlineData(true, "/api/admin/users")]
    public async Task Logout_ends_access_to_protected_data(bool administrator, string path)
    {
        // Arrange
        using var client = await BookingCustomer.LoginAsync(factory, administrator);
        using var before = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        // Act
        using var logout = await client.PostAsync("/api/auth/logout", null);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var after = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }
}
