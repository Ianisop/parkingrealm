using System.Net.Http.Json;
using System.Text.Json;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC13")]
public class UC13BookingStatisticsTests(ApiFactory factory)
{
    // UC13: One cancelled booking and one active booking count as two bookings in total.
    [Fact]
    public async Task Statistics_count_active_and_cancelled_bookings()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        using var admin = await BookingCustomer.LoginAsync(factory, administrator: true);
        var id = await data.BookAsync();
        using var cancellation = await data.Client.PostAsync($"/api/reservations/{id}/cancel", null);
        cancellation.EnsureSuccessStatusCode();
        await data.BookAsync();

        // Act
        var result = await admin.GetFromJsonAsync<JsonElement>($"/api/admin/booking-statistics?{data.IntervalQuery}");

        // Assert
        Assert.Equal(2, result.GetProperty("total").GetInt32());
        Assert.Equal(1, result.GetProperty("active").GetInt32());
        Assert.Equal(1, result.GetProperty("cancelled").GetInt32());
    }
}
