using System.Net;
using System.Net.Http.Json;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC09")]
public class UC09CancellationTests(ApiFactory factory)
{
    // UC09: Cancellation keeps the original reservation in history and releases the interval.
    [Fact]
    public async Task Owner_can_cancel_and_rebook()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        var id = await data.BookAsync();

        // Act
        using var response = await data.Client.PostAsync($"/api/reservations/{id}/cancel", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = Assert.Single((await data.Client.GetFromJsonAsync<ReservationResponse[]>("/api/reservations"))!);
        Assert.Equal(id, saved.Id);
        Assert.Equal("Cancelled", saved.Status);
        Assert.NotNull(saved.CancelledAt);
        Assert.NotEqual(id, await data.BookAsync());
    }
}
