using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ParkingRealm.Data;

namespace ParkingRealm.Tests;

public sealed class LoginApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string connectionString =
        $"Server=(localdb)\\MSSQLLocalDB;Database=ParkingRealm_LoginTests_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True";

    public LoginAuditFailure AuditFailure { get; } = new();
    public LoginTestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
        builder.UseSetting("RateLimiting:PermitLimit", "10000");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.ConfigureDbContext<ApplicationDbContext>(options => options.AddInterceptors(AuditFailure));
            services.AddSingleton<IStartupFilter, LoginTestIpFilter>();
        });
    }

    public HttpClient CreateLoginClient(string ip = "192.0.2.1")
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-Test-IP", ip);
        return client;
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
            AuditFailure.FailOnSave(0);
            using var scope = Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync();
        }
        finally
        {
            await DisposeAsync();
        }
    }
}

public sealed class LoginTestClock : TimeProvider
{
    private long offsetTicks;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref offsetTicks));
    public void Advance(TimeSpan value) => Interlocked.Add(ref offsetTicks, value.Ticks);
    public void Reset() => Interlocked.Exchange(ref offsetTicks, 0);
}

public sealed class LoginAuditFailure : SaveChangesInterceptor
{
    private int failureNumber;
    private int saveCount;

    public void FailOnSave(int number)
    {
        failureNumber = number;
        saveCount = 0;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (failureNumber > 0 && eventData.Context!.ChangeTracker.Entries<LoginAttempt>()
            .Any(e => e.State is EntityState.Added or EntityState.Modified) &&
            Interlocked.Increment(ref saveCount) == failureNumber)
            throw new DbUpdateException("Simulated audit storage failure.");

        return ValueTask.FromResult(result);
    }
}

// Only the test server trusts this header; application code always uses the connection IP.
public sealed class LoginTestIpFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers["X-Test-IP"].FirstOrDefault() ?? "192.0.2.1");
            await nextMiddleware(context);
        });
        next(app);
    };
}
