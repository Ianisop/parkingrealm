using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ParkingRealm.Booking;
using ParkingRealm.Data;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
public class UseCaseTests(ApiFactory factory)
{
    private const string Password = "Passw0rd!";

    [Fact]
    [Trait("UseCase", "UC1")]
    public async Task Registration_stores_user_details_and_a_password_hash()
    {
        // Arrange
        using var client = factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/register", RegistrationRequest(email));

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Password, body);
        Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
        using var scope = factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.Equal("Anna", user.FirstName);
        Assert.Equal("Hansen", user.LastName);
        Assert.Equal("+4512345678", user.PhoneNumber);
        Assert.NotNull(user.PasswordHash);
        Assert.NotEqual(Password, user.PasswordHash);
    }

    [Fact]
    [Trait("UseCase", "UC2")]
    public async Task Login_returns_the_user_and_restores_the_session()
    {
        // Arrange
        using var client = factory.CreateClient();
        var email = await RegisterAsync(client);

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        var cookie = Assert.Single(cookies, c => c.StartsWith(".AspNetCore.Identity.Application="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        var current = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        var user = await current.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, user.GetProperty("email").GetString());
        Assert.Equal("Anna", user.GetProperty("firstName").GetString());
        Assert.Equal("Hansen", user.GetProperty("lastName").GetString());
    }

    [Fact]
    [Trait("UseCase", "UC3")]
    public async Task Registered_vehicle_is_listed_only_for_its_owner()
    {
        // Arrange
        using var owner = await BookingCustomer.LoginAsync(factory);
        using var other = await BookingCustomer.LoginAsync(factory);

        // Act
        var response = await owner.PostAsJsonAsync("/api/vehicles", new { registrationNumber = "AB12345", isElectric = false });

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Single((await owner.GetFromJsonAsync<JsonElement[]>("/api/vehicles"))!);
        Assert.Empty((await other.GetFromJsonAsync<JsonElement[]>("/api/vehicles"))!);
    }

    [Fact]
    [Trait("UseCase", "UC4")]
    public async Task Owner_can_delete_an_unreferenced_vehicle()
    {
        // Arrange
        using var client = await BookingCustomer.LoginAsync(factory);
        var response = await client.PostAsJsonAsync("/api/vehicles", new { registrationNumber = "AB12345", isElectric = false });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var vehicle = await response.Content.ReadFromJsonAsync<JsonElement>();

        // Act
        var deletion = await client.DeleteAsync($"/api/vehicles/{vehicle.GetProperty("id").GetInt32()}");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>("/api/vehicles"))!);
    }

    [Fact]
    [Trait("UseCase", "UC5")]
    public async Task Parking_overview_returns_available_spaces_and_map_positions()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        var path = $"/api/parking-spaces?start={Uri.EscapeDataString(data.Start.ToString("O"))}&end={Uri.EscapeDataString(data.Start.AddHours(1).ToString("O"))}";
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync(path);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var space = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement[]>())!);
        Assert.Equal(data.SpaceId, space.GetProperty("id").GetInt32());
        Assert.True(space.GetProperty("isAvailable").GetBoolean());
        Assert.True(space.TryGetProperty("row", out _));
        Assert.True(space.TryGetProperty("column", out _));
    }

    [Fact]
    [Trait("UseCase", "UC6")]
    public Task Manual_booking_is_persisted_and_visible_only_to_its_owner() => AssertBookingAsync("manual");

    [Fact]
    [Trait("UseCase", "UC7")]
    public Task Automatic_booking_is_persisted_and_visible_only_to_its_owner() => AssertBookingAsync("automatic");

    [Fact]
    [Trait("UseCase", "UC8")]
    public void Booking_criteria_normalize_offsets_and_accept_adjacent_intervals()
    {
        // Arrange
        var now = DateTimeOffset.Parse("2026-01-01T10:00:00Z");

        // Act
        var firstErrors = BookingInterval.Validate("2026-01-01T13:00:00+01:00", "2026-01-01T14:00:00+01:00", now, true, out var first);
        var secondErrors = BookingInterval.Validate("2026-01-01T13:00:00Z", "2026-01-01T14:00:00Z", now, true, out var second);

        // Assert
        Assert.Empty(firstErrors);
        Assert.Empty(secondErrors);
        Assert.Equal(TimeSpan.Zero, first.Start.Offset);
        Assert.Equal(first.End, second.Start);
    }

    [Fact]
    [Trait("UseCase", "UC9")]
    public async Task Cancellation_preserves_history_and_allows_rebooking()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        var response = await data.Client.PostAsJsonAsync("/api/reservations", ReservationRequest(data));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reservation = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = reservation.GetProperty("id").GetInt32();

        // Act
        var cancellation = await data.Client.PostAsync($"/api/reservations/{id}/cancel", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, cancellation.StatusCode);
        var history = await data.Client.GetFromJsonAsync<JsonElement[]>("/api/reservations");
        Assert.Equal("Cancelled", Assert.Single(history!).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Created, (await data.Client.PostAsJsonAsync("/api/reservations", ReservationRequest(data))).StatusCode);
    }

    [Fact]
    [Trait("UseCase", "UC10")]
    public async Task Provisioned_administrator_role_is_reflected_after_login()
    {
        // Arrange
        using var client = await LoginAdministratorAsync();

        // Act
        var user = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");

        // Assert
        Assert.True(user.GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    [Trait("UseCase", "UC11")]
    public async Task Administrator_creates_and_searches_users_without_exposing_security_data()
    {
        // Arrange
        using var admin = await LoginAdministratorAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        var response = await admin.PostAsJsonAsync("/api/admin/users", new
        {
            email, password = Password, firstName = "Bo", lastName = "Jensen", phoneNumber = "+4511223344"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();

        // Act
        var listing = await admin.GetAsync($"/api/admin/users?search={Uri.EscapeDataString(email[..12])}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
        Assert.True(listing.Headers.CacheControl!.NoStore);
        var body = await listing.Content.ReadAsStringAsync();
        Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stamp", body, StringComparison.OrdinalIgnoreCase);
        var user = Assert.Single(JsonSerializer.Deserialize<JsonElement[]>(body)!);
        Assert.Equal(created.GetProperty("id").GetString(), user.GetProperty("id").GetString());
        Assert.Equal(email, user.GetProperty("email").GetString());
        Assert.Equal("Bo", user.GetProperty("firstName").GetString());
        Assert.Equal("Jensen", user.GetProperty("lastName").GetString());
        Assert.Equal("+4511223344", user.GetProperty("phoneNumber").GetString());
        Assert.False(user.GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    [Trait("UseCase", "UC13")]
    public async Task Administrator_sees_booking_totals_and_cancellation_counts()
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);
        var response = await data.Client.PostAsJsonAsync("/api/reservations", ReservationRequest(data));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var first = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, (await data.Client.PostAsync($"/api/reservations/{first.GetProperty("id").GetInt32()}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await data.Client.PostAsJsonAsync("/api/reservations", ReservationRequest(data))).StatusCode);
        using var admin = await LoginAdministratorAsync();
        var path = $"/api/admin/booking-statistics?start={Uri.EscapeDataString(data.Start.ToString("O"))}&end={Uri.EscapeDataString(data.Start.AddHours(2).ToString("O"))}";

        // Act
        var result = await admin.GetFromJsonAsync<JsonElement>(path);

        // Assert
        Assert.Equal(2, result.GetProperty("total").GetInt32());
        Assert.Equal(1, result.GetProperty("active").GetInt32());
        Assert.Equal(1, result.GetProperty("cancelled").GetInt32());
        Assert.True(result.GetProperty("hasData").GetBoolean());
        Assert.Single(result.GetProperty("days").EnumerateArray());
    }

    [Fact]
    [Trait("UseCase", "UC18")]
    public async Task Logout_ends_the_user_session()
    {
        // Arrange
        using var client = await BookingCustomer.LoginAsync(factory);

        // Act
        var response = await client.PostAsync("/api/auth/logout", null);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    [Trait("UseCase", "UC21")]
    public async Task Password_reset_stores_a_hash_and_replaces_the_old_password()
    {
        // Arrange
        const string newPassword = "N3w-Passw0rd!";
        using var client = factory.CreateClient();
        var email = await RegisterAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email })).StatusCode);
        var link = factory.ResetSender.LastLinkFor(email);

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/reset-password", new { email = link.Email, token = link.Token, newPassword });

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", new { email, password = newPassword })).StatusCode);
        using var other = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.PostAsJsonAsync("/api/auth/login", new { email, password = Password })).StatusCode);
        using var scope = factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.NotNull(user.PasswordHash);
        Assert.NotEqual(newPassword, user.PasswordHash);
        Assert.DoesNotContain(newPassword, await response.Content.ReadAsStringAsync());
    }

    private static object RegistrationRequest(string email) => new
    {
        email, password = Password, firstName = "Anna", lastName = "Hansen", phoneNumber = "+4512345678"
    };

    private static async Task<string> RegisterAsync(HttpClient client)
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", RegistrationRequest(email))).StatusCode);
        return email;
    }

    private static object ReservationRequest(ReservationTestData data, string mode = "manual") => new
    {
        vehicleId = data.VehicleId, start = data.Start.ToString("O"), end = data.Start.AddHours(1).ToString("O"),
        mode, parkingSpaceId = mode == "manual" ? (int?)data.SpaceId : null
    };

    private async Task AssertBookingAsync(string mode)
    {
        // Arrange
        await using var data = await ReservationTestData.CreateAsync(factory);

        // Act
        var response = await data.Client.PostAsJsonAsync("/api/reservations", ReservationRequest(data, mode));

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(data.SpaceId, created.GetProperty("parkingSpaceId").GetInt32());
        Assert.Equal("Active", created.GetProperty("status").GetString());
        Assert.Single((await data.Client.GetFromJsonAsync<JsonElement[]>("/api/reservations"))!);
        using var other = await BookingCustomer.LoginAsync(factory);
        Assert.Empty((await other.GetFromJsonAsync<JsonElement[]>("/api/reservations"))!);
    }

    private async Task<HttpClient> LoginAdministratorAsync()
    {
        var client = await BookingCustomer.LoginAsync(factory);
        var current = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var email = current.GetProperty("email").GetString()!;
        using var scope = factory.Services.CreateScope();
        Assert.True((await AdministratorProvisioning.GrantAsync(scope.ServiceProvider, email)).Succeeded);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password })).StatusCode);
        var token = await client.GetFromJsonAsync<JsonElement>("/api/antiforgery");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token.GetProperty("requestToken").GetString());
        return client;
    }
}
