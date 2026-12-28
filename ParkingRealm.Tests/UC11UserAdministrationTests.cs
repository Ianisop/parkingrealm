using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC11")]
public class UC11UserAdministrationTests(ApiFactory factory)
{
    // UC11: An administrator creates a user, changes the first name and deletes the account.
    [Fact]
    public async Task Administrator_can_manage_a_user()
    {
        // Arrange
        using var admin = await BookingCustomer.LoginAsync(factory, administrator: true);
        var user = BookingCustomer.NewUser();
        var update = new UpdateUserRequest(user.Email, "Bo", user.LastName, user.PhoneNumber);
        var search = $"/api/admin/users?search={user.Email}";

        // Act
        using var created = await admin.PostAsJsonAsync("/api/admin/users", user);
        created.EnsureSuccessStatusCode();
        var profile = await created.Content.ReadFromJsonAsync<JsonElement>();
        var path = $"/api/admin/users/{profile.GetProperty("id").GetString()}";
        using var edited = await admin.PutAsJsonAsync(path, update);
        var beforeDeletion = await admin.GetFromJsonAsync<JsonElement[]>(search);
        using var deleted = await admin.DeleteAsync(path);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal("Bo", Assert.Single(beforeDeletion!).GetProperty("firstName").GetString());
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement[]>(search))!);
    }

    // UC11: An ordinary user cannot create accounts through the administrator API.
    [Fact]
    public async Task Ordinary_user_cannot_create_accounts()
    {
        // Arrange
        using var customer = await BookingCustomer.LoginAsync(factory);
        var user = BookingCustomer.NewUser();

        // Act
        using var response = await customer.PostAsJsonAsync("/api/admin/users", user);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
