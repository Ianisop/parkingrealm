using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC03")]
public class UC03VehicleRegistrationTests(ApiFactory factory)
{
    // UC03: A verified vehicle is saved with its trimmed plate and listed only for its owner.
    [Fact]
    public async Task Registered_vehicle_belongs_to_the_current_user()
    {
        // Arrange
        using var owner = await BookingCustomer.LoginAsync(factory);
        using var other = await BookingCustomer.LoginAsync(factory);
        var request = new { registrationNumber = " AB12345 ", isElectric = true };

        // Act
        using var response = await owner.PostAsJsonAsync("/api/vehicles", request);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var vehicle = Assert.Single((await owner.GetFromJsonAsync<JsonElement[]>("/api/vehicles"))!);
        Assert.Equal("AB12345", vehicle.GetProperty("registrationNumber").GetString());
        Assert.True(vehicle.GetProperty("isElectric").GetBoolean());
        Assert.Empty((await other.GetFromJsonAsync<JsonElement[]>("/api/vehicles"))!);
    }

    // UC03: Invalid plates and failed registry lookups never create a vehicle.
    [Theory]
    [InlineData(" ", HttpStatusCode.BadRequest)]
    [InlineData(FakeVehicleRegistry.UnavailablePlate, HttpStatusCode.ServiceUnavailable)]
    public async Task Failed_registration_leaves_the_vehicle_list_empty(string registrationNumber, HttpStatusCode expected)
    {
        // Arrange
        using var client = await BookingCustomer.LoginAsync(factory);

        // Act
        using var response = await client.PostAsJsonAsync("/api/vehicles", new { registrationNumber, isElectric = false });

        // Assert
        Assert.Equal(expected, response.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>("/api/vehicles"))!);
    }
}
