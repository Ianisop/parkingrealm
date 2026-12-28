using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC05")]
public class UC05ParkingAvailabilityTests(ApiFactory factory)
{
    // UC05: The overview distinguishes a booked space from a free space in the same interval.
    [Fact]
    public async Task Overview_shows_reserved_and_free_spaces()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        var freeSpace = await data.AddSpaceAsync(2);
        await data.BookAsync();

        // Act
        var spaces = await data.Client.GetFromJsonAsync<JsonElement[]>(data.AvailabilityUrl);

        // Assert
        Assert.NotNull(spaces);
        var booked = spaces.Single(s => s.GetProperty("id").GetInt32() == data.SpaceId);
        var free = spaces.Single(s => s.GetProperty("id").GetInt32() == freeSpace);
        Assert.False(booked.GetProperty("isAvailable").GetBoolean());
        Assert.True(free.GetProperty("isAvailable").GetBoolean());
    }

    // UC05: The overview rejects an invalid start and a missing end time.
    [Fact]
    public async Task Invalid_interval_returns_validation_errors()
    {
        // Arrange
        using var client = factory.CreateClient();

        // Act
        using var response = await client.GetAsync("/api/parking-spaces?start=invalid");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("start", out _));
        Assert.True(errors.TryGetProperty("end", out _));
    }
}
