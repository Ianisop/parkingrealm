using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC04")]
public class UC04VehicleDeletionTests(ApiFactory factory)
{
    // UC04: The owner can delete a vehicle that has never been booked.
    [Fact]
    public async Task Owner_can_remove_an_unused_vehicle()
    {
        // Arrange
        using var client = await BookingCustomer.LoginAsync(factory);
        var id = await BookingCustomer.RegisterVehicleAsync(client);

        // Act
        using var response = await client.DeleteAsync($"/api/vehicles/{id}");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>("/api/vehicles"))!);
    }
}
