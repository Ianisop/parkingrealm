using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ParkingRealm.Data;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Tests;

internal sealed class ReservationTestData(ApiFactory factory, HttpClient client, string ownerId, int vehicleId, int spaceId) : IAsyncDisposable
{
    private readonly List<int> additionalSpaceIds = [];
    public HttpClient Client { get; } = client;
    public string OwnerId { get; } = ownerId;
    public int VehicleId { get; } = vehicleId;
    public int SpaceId { get; } = spaceId;
    public DateTimeOffset Start { get; } = new(DateTime.UtcNow.Date.AddDays(1).AddHours(10));
    public DateTimeOffset End => Start.AddHours(1);
    public ReservationRequest Request => new(VehicleId, Start.ToString("O"), End.ToString("O"), "manual", SpaceId);
    public string IntervalQuery => $"start={Start.UtcDateTime:O}&end={End.UtcDateTime:O}";
    public string AvailabilityUrl => $"/api/parking-spaces?{IntervalQuery}";

    public async Task<int> BookAsync(ReservationRequest? request = null)
    {
        using var response = await Client.PostAsJsonAsync("/api/reservations", request ?? Request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reservation = await response.Content.ReadFromJsonAsync<JsonElement>();
        return reservation.GetProperty("id").GetInt32();
    }

    public static async Task<ReservationTestData> CreateAsync(ApiFactory factory)
    {
        var client = await BookingCustomer.LoginAsync(factory);
        var user = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var vehicleId = await BookingCustomer.RegisterVehicleAsync(client);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var space = new ParkingSpace { Row = 1, Column = 1 };
        db.ParkingSpaces.Add(space);
        await db.SaveChangesAsync();
        return new(factory, client, user.GetProperty("id").GetString()!, vehicleId, space.Id);
    }

    public async Task<int> AddSpaceAsync(int column)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var space = new ParkingSpace { Row = 1, Column = column };
        db.ParkingSpaces.Add(space);
        await db.SaveChangesAsync();
        additionalSpaceIds.Add(space.Id);
        return space.Id;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var spaceIds = additionalSpaceIds.Append(SpaceId).ToArray();
        await db.Reservations.Where(r => spaceIds.Contains(r.ParkingSpaceId) || r.OwnerId == OwnerId).ExecuteDeleteAsync();
        await db.ParkingSpaces.Where(s => spaceIds.Contains(s.Id)).ExecuteDeleteAsync();
        await db.Vehicles.Where(v => v.OwnerId == OwnerId).ExecuteDeleteAsync();
        await db.Users.Where(u => u.Id == OwnerId).ExecuteDeleteAsync();
    }
}
