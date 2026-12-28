using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ParkingRealm.Data;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Tests;

internal static class BookingCustomer
{
    public static RegisterRequest NewUser() =>
        new($"{Guid.NewGuid():N}@example.com", "Passw0rd!", "Anna", "Hansen", "+4512345678");

    public static async Task<RegisterRequest> RegisterAsync(HttpClient client)
    {
        var user = NewUser();
        using var response = await client.PostAsJsonAsync("/api/auth/register", user);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return user;
    }

    public static async Task<RegisterRequest> RegisterAdministratorAsync(ApiFactory factory, HttpClient client)
    {
        var user = await RegisterAsync(client);
        using var scope = factory.Services.CreateScope();
        Assert.True((await AdministratorProvisioning.GrantAsync(scope.ServiceProvider, user.Email!)).Succeeded);
        return user;
    }

    public static async Task<HttpClient> LoginAsync(ApiFactory factory, bool administrator = false)
    {
        var client = factory.CreateClient();
        var user = administrator
            ? await RegisterAdministratorAsync(factory, client)
            : await RegisterAsync(client);
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { user.Email, user.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = await client.GetFromJsonAsync<JsonElement>("/api/antiforgery");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token.GetProperty("requestToken").GetString());
        return client;
    }

    public static async Task<int> RegisterVehicleAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/vehicles", new { registrationNumber = "AB12345", isElectric = false });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var vehicle = await response.Content.ReadFromJsonAsync<JsonElement>();
        return vehicle.GetProperty("id").GetInt32();
    }
}
