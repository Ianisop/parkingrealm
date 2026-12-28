using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC10")]
public class UC10AdministratorLoginTests(ApiFactory factory)
{
    // UC10: An administrator can log in and access the user list.
    [Fact]
    public async Task Administrator_login_grants_access_to_users()
    {
        // Arrange
        using var client = factory.CreateClient();
        var admin = await BookingCustomer.RegisterAdministratorAsync(factory, client);

        // Act
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { admin.Email, admin.Password });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(login.GetProperty("isAdministrator").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/users")).StatusCode);
    }
}
