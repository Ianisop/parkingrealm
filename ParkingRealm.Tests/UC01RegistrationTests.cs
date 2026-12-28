using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ParkingRealm.Data;

namespace ParkingRealm.Tests;

[Collection(ApiCollection.Name)]
[Trait("UseCase", "UC01")]
public class UC01RegistrationTests(ApiFactory factory)
{
    // UC01: Valid details create a user with a hashed password.
    [Fact]
    public async Task Valid_details_create_a_user()
    {
        // Arrange
        using var client = factory.CreateClient();
        var request = BookingCustomer.NewUser();

        // Act
        using var response = await client.PostAsJsonAsync("/api/auth/register", request);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await manager.FindByEmailAsync(request.Email!);
        Assert.NotNull(user);
        Assert.Equal(request.FirstName, user.FirstName);
        Assert.NotEqual(request.Password, user.PasswordHash);
        Assert.True(await manager.CheckPasswordAsync(user, request.Password!));
    }

    // UC01: A missing name and invalid phone number prevent registration.
    [Fact]
    public async Task Invalid_details_do_not_create_a_user()
    {
        // Arrange
        using var client = factory.CreateClient();
        var request = BookingCustomer.NewUser() with { FirstName = "", PhoneNumber = "12345678" };

        // Act
        using var response = await client.PostAsJsonAsync("/api/auth/register", request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("firstName", out _));
        Assert.True(errors.TryGetProperty("phoneNumber", out _));
        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await manager.FindByEmailAsync(request.Email!));
    }
}
