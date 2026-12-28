using System.Net;
using System.Net.Http.Json;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC06")]
public class UC06BookingTests(ApiFactory factory)
{
    // UC06: Booking an available space saves an active reservation for the selected vehicle and time.
    [Fact]
    public async Task Booking_creates_an_active_reservation()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);

        // Act
        using var response = await data.Client.PostAsJsonAsync("/api/reservations", data.Request);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = Assert.Single((await data.Client.GetFromJsonAsync<ReservationResponse[]>("/api/reservations"))!);
        Assert.Equal(data.SpaceId, saved.ParkingSpaceId);
        Assert.Equal(data.VehicleId, saved.VehicleId);
        Assert.Equal(data.Start, saved.Start);
        Assert.Equal(data.End, saved.End);
        Assert.Equal("Active", saved.Status);
    }
}
