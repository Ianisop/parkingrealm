using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC07")]
public class UC07SpaceSelectionTests(ApiFactory factory)
{
    // UC07: A space taken by another customer after display is rechecked at confirmation.
    [Fact]
    public async Task A_stale_selection_cannot_double_book_a_space()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        using var other = await BookingCustomer.LoginAsync(factory);
        var otherVehicle = await BookingCustomer.RegisterVehicleAsync(other);
        var space = Assert.Single((await data.Client.GetFromJsonAsync<JsonElement[]>(data.AvailabilityUrl))!);
        Assert.True(space.GetProperty("isAvailable").GetBoolean());
        var selected = data.Request with { ParkingSpaceId = space.GetProperty("id").GetInt32() };
        using var taken = await other.PostAsJsonAsync("/api/reservations", selected with { VehicleId = otherVehicle });
        Assert.Equal(HttpStatusCode.Created, taken.StatusCode);

        // Act
        using var response = await data.Client.PostAsJsonAsync("/api/reservations", selected);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty((await data.Client.GetFromJsonAsync<ReservationResponse[]>("/api/reservations"))!);
        Assert.Single((await other.GetFromJsonAsync<ReservationResponse[]>("/api/reservations"))!);
    }
}
