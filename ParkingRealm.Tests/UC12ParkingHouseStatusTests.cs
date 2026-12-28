using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ParkingRealm.Data;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC12")]
public class UC12ParkingHouseStatusTests(ApiFactory factory)
{
    // UC12: Current capacity includes all spaces, but only an ongoing reservation blocks a space now.
    [Fact]
    public async Task Current_status_distinguishes_ongoing_and_future_reservations()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        var futureSpace = await data.AddSpaceAsync(2);
        var unusedSpace = await data.AddSpaceAsync(3);
        await data.BookAsync(data.Request with { ParkingSpaceId = futureSpace });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = DateTimeOffset.UtcNow;
        db.Reservations.Add(new Reservation
        {
            OwnerId = data.OwnerId, VehicleId = data.VehicleId, ParkingSpaceId = data.SpaceId,
            Start = now.AddHours(-1), End = now.AddHours(1), CreatedAt = now.AddDays(-1)
        });
        await db.SaveChangesAsync();
        using var admin = await BookingCustomer.LoginAsync(factory, administrator: true);

        // Act
        var spaces = await admin.GetFromJsonAsync<JsonElement[]>("/api/parking-spaces");

        // Assert
        Assert.NotNull(spaces);
        Assert.Equal(3, spaces.Length);
        var availability = spaces.ToDictionary(s => s.GetProperty("id").GetInt32(), s => s.GetProperty("isAvailable").GetBoolean());
        Assert.False(availability[data.SpaceId]);
        Assert.True(availability[futureSpace]);
        Assert.True(availability[unusedSpace]);
    }
}
