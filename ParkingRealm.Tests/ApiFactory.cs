using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ParkingRealm.Data;
using ParkingRealm.Registry;

namespace ParkingRealm.Tests;

public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string connectionString =
        $"Server=(localdb)\\MSSQLLocalDB;Database=ParkingRealm_Tests_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True";

    public ApiFactory()
    {
        ClientOptions.BaseAddress = new Uri("https://localhost");
        ClientOptions.AllowAutoRedirect = false;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
        builder.UseSetting("RateLimiting:PermitLimit", "10000");
        builder.UseSetting("LoginSecurity:IpMaxFailedAttempts", "1000");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IVehicleRegistry>();
            services.AddSingleton<IVehicleRegistry, FakeVehicleRegistry>();
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        try
        {
            using var scope = Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync();
        }
        finally
        {
            await DisposeAsync();
        }
    }
}

internal sealed class FakeVehicleRegistry : IVehicleRegistry
{
    public const string UnavailablePlate = "DOWN0001";

    public Task<RegistryOutcome> LookupAsync(string registrationNumber, CancellationToken ct) =>
        Task.FromResult(registrationNumber == UnavailablePlate ? RegistryOutcome.Unavailable : RegistryOutcome.Found);
}
