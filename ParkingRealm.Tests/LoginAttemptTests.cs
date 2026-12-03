using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ParkingRealm.Data;

namespace ParkingRealm.Tests;

public class LoginAttemptTests(LoginApiFactory factory) : IClassFixture<LoginApiFactory>, IAsyncLifetime
{
    private const string Password = "Passw0rd!";

    public async Task InitializeAsync()
    {
        factory.AuditFailure.FailOnSave(0);
        factory.Clock.Reset();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().LoginAttempts.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<ApplicationUser> CreateUserAsync(bool administrator = false)
    {
        using var scope = factory.Services.CreateScope();
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "Test", LastName = "User" };
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True((await manager.CreateAsync(user, Password)).Succeeded);
        if (administrator)
            Assert.True((await AdministratorProvisioning.GrantAsync(scope.ServiceProvider, email)).Succeeded);
        return user;
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private async Task<LoginAttempt[]> AttemptsAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().LoginAttempts
            .AsNoTracking().OrderBy(a => a.Id).ToArrayAsync();
    }

    private async Task<ApplicationUser> ReloadUserAsync(string id)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }

    private static void AssertNoSession(HttpResponseMessage response) =>
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies) &&
            cookies.Any(c => c.Contains(".AspNetCore.Identity.Application", StringComparison.Ordinal)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Successful_login_is_recorded_and_preserves_role_access(bool administrator)
    {
        var user = await CreateUserAsync(administrator);
        using var client = factory.CreateLoginClient();
        using var response = await LoginAsync(client, $"  {user.Email}  ");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var attempt = Assert.Single(await AttemptsAsync());
        Assert.Equal(LoginAttemptOutcome.Succeeded, attempt.Outcome);
        Assert.Equal(user.Id, attempt.UserId);
        Assert.Equal(IPAddress.Parse("192.0.2.1").MapToIPv6().ToString(), attempt.IpAddress);
        Assert.InRange(attempt.OccurredAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(administrator, body.GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    public async Task Unknown_deleted_locked_and_wrong_password_responses_do_not_reveal_accounts()
    {
        var user = await CreateUserAsync();
        var deleted = await CreateUserAsync();
        var locked = await CreateUserAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.Users.SingleAsync(u => u.Id == deleted.Id)).DeletedAt = DateTimeOffset.UtcNow;
            (await db.Users.SingleAsync(u => u.Id == locked.Id)).LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(15);
            await db.SaveChangesAsync();
        }
        using var client = factory.CreateLoginClient();
        foreach (var credentials in new[]
        {
            (user.Email!, "WrongPassword!"), ($"{Guid.NewGuid():N}@example.com", Password),
            (deleted.Email!, Password), (locked.Email!, Password)
        })
        {
            using var response = await LoginAsync(client, credentials.Item1, credentials.Item2);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Invalid email or password.", body.GetProperty("title").GetString());
            Assert.False(body.TryGetProperty("loginActivity", out _));
            var json = body.GetRawText();
            Assert.DoesNotContain(credentials.Item1, json);
            Assert.DoesNotContain(credentials.Item2, json);
            Assert.DoesNotContain(user.Id, json);
            AssertNoSession(response);
        }
        var attempts = await AttemptsAsync();
        Assert.Equal(4, attempts.Length);
        Assert.All(attempts, a => Assert.NotEqual(LoginAttemptOutcome.Succeeded, a.Outcome));
        Assert.Null(attempts[1].UserId);
        Assert.Null(attempts[2].UserId);
        Assert.Equal(LoginAttemptOutcome.LockedOut, attempts[3].Outcome);
    }

    [Fact]
    public async Task Five_account_failures_lock_the_account_until_lockout_expires()
    {
        var user = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        for (var i = 0; i < 5; i++)
        {
            using var failed = await LoginAsync(client, user.Email!, "WrongPassword!");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }
        var lockedUser = await ReloadUserAsync(user.Id);
        Assert.True(lockedUser.LockoutEnd > DateTimeOffset.UtcNow.AddMinutes(14));
        using var denied = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        AssertNoSession(denied);
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await manager.SetLockoutEndDateAsync((await manager.FindByIdAsync(user.Id))!, DateTimeOffset.UtcNow.AddSeconds(-1))).Succeeded);
        }
        using var allowed = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(LoginAttemptOutcome.Succeeded, (await AttemptsAsync())[^1].Outcome);
    }

    [Fact]
    public async Task Successful_login_resets_the_account_failure_counter()
    {
        var user = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        using var failed = await LoginAsync(client, user.Email!, "WrongPassword!");
        Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        Assert.Equal(1, (await ReloadUserAsync(user.Id)).AccessFailedCount);
        using var success = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        Assert.Equal(0, (await ReloadUserAsync(user.Id)).AccessFailedCount);
    }

    [Fact]
    public async Task Recorded_ip_failures_limit_login_and_expire_without_affecting_other_ips()
    {
        var user = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        for (var i = 0; i < 10; i++)
        {
            using var failed = await LoginAsync(client, $"unknown{i}@example.com");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }
        using var blocked = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.InRange(blocked.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 900);
        AssertNoSession(blocked);
        Assert.Equal(LoginAttemptOutcome.RateLimited, (await AttemptsAsync())[^1].Outcome);
        using var otherIp = factory.CreateLoginClient("192.0.2.2");
        using var otherLogin = await LoginAsync(otherIp, user.Email!);
        Assert.Equal(HttpStatusCode.OK, otherLogin.StatusCode);
        factory.Clock.Advance(TimeSpan.FromMinutes(16));
        using var recovered = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Audit_storage_failure_before_or_after_verification_never_issues_a_cookie(int failureNumber)
    {
        var user = await CreateUserAsync();
        factory.AuditFailure.FailOnSave(failureNumber);
        using var client = factory.CreateLoginClient();
        using var response = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertNoSession(response);
        Assert.DoesNotContain(user.Email!, await response.Content.ReadAsStringAsync());
        Assert.Empty(await AttemptsAsync());
        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Audit_commit_failure_rolls_back_identity_failure_changes()
    {
        var user = await CreateUserAsync();
        factory.AuditFailure.FailOnSave(3);
        using var client = factory.CreateLoginClient();
        using var response = await LoginAsync(client, user.Email!, "WrongPassword!");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, (await ReloadUserAsync(user.Id)).AccessFailedCount);
        Assert.Empty(await AttemptsAsync());
        AssertNoSession(response);
    }

    [Fact]
    public async Task Concurrent_requests_cannot_bypass_the_ip_failure_limit()
    {
        using var client = factory.CreateLoginClient();
        var responses = await Task.WhenAll(Enumerable.Range(0, 15)
            .Select(i => LoginAsync(client, $"parallel{i}@example.com")));
        try
        {
            Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
            Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
            var attempts = await AttemptsAsync();
            Assert.Equal(15, attempts.Length);
            Assert.DoesNotContain(attempts, a => a.Outcome == LoginAttemptOutcome.InProgress);
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task Concurrent_failures_from_different_ips_still_lock_the_account()
    {
        var user = await CreateUserAsync();
        var clients = Enumerable.Range(1, 8).Select(i => factory.CreateLoginClient($"192.0.2.{i}")).ToArray();
        try
        {
            var responses = await Task.WhenAll(clients.Select(c => LoginAsync(c, user.Email!, "WrongPassword!")));
            foreach (var response in responses)
            {
                using (response) Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
            Assert.True((await ReloadUserAsync(user.Id)).LockoutEnd > DateTimeOffset.UtcNow);
            Assert.Equal(8, (await AttemptsAsync()).Length);
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
        }
    }

    [Fact]
    public async Task Invalid_payload_is_recorded_without_credentials_and_has_no_public_audit_endpoint()
    {
        using var client = factory.CreateLoginClient();
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var attempt = Assert.Single(await AttemptsAsync());
        Assert.Equal(LoginAttemptOutcome.InvalidRequest, attempt.Outcome);
        Assert.Null(attempt.UserId);
        AssertNoSession(response);
        Assert.Equal(new[] { "Id", "IpAddress", "OccurredAt", "Outcome", "UserId" },
            typeof(LoginAttempt).GetProperties().Select(p => p.Name).OrderBy(n => n).ToArray());
        using var audit = await client.GetAsync("/api/login-attempts");
        Assert.Equal(HttpStatusCode.NotFound, audit.StatusCode);
    }

    [Fact]
    public async Task Deleting_a_user_preserves_the_audit_without_the_user_reference()
    {
        var user = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        using var login = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await manager.DeleteAsync((await manager.FindByIdAsync(user.Id))!)).Succeeded);
        }
        Assert.Null(Assert.Single(await AttemptsAsync()).UserId);
        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Configured_thresholds_and_durations_override_the_defaults()
    {
        using var configured = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LoginSecurity:AccountMaxFailedAttempts", "2");
            builder.UseSetting("LoginSecurity:AccountLockoutMinutes", "1");
            builder.UseSetting("LoginSecurity:IpMaxFailedAttempts", "3");
            builder.UseSetting("LoginSecurity:IpFailureWindowMinutes", "1");
        });
        var user = await CreateUserAsync();
        using var client = configured.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        for (var i = 0; i < 2; i++)
        {
            using var failed = await LoginAsync(client, user.Email!, "WrongPassword!");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }
        var locked = await ReloadUserAsync(user.Id);
        Assert.InRange(locked.LockoutEnd!.Value, DateTimeOffset.UtcNow.AddSeconds(30), DateTimeOffset.UtcNow.AddSeconds(61));
        using var third = await LoginAsync(client, "unknown@example.com");
        Assert.Equal(HttpStatusCode.Unauthorized, third.StatusCode);
        using var blocked = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.InRange(blocked.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
    }

    [Theory]
    [InlineData("LoginSecurity:AccountMaxFailedAttempts")]
    [InlineData("LoginSecurity:AccountLockoutMinutes")]
    [InlineData("LoginSecurity:IpMaxFailedAttempts")]
    [InlineData("LoginSecurity:IpFailureWindowMinutes")]
    public void Invalid_security_configuration_prevents_startup(string key)
    {
        using var invalid = factory.WithWebHostBuilder(builder => builder.UseSetting(key, "0"));
        Assert.Throws<OptionsValidationException>(() => invalid.CreateClient());
    }

    [Fact]
    public async Task Login_history_requires_authentication()
    {
        using var client = factory.CreateLoginClient();
        using var response = await client.GetAsync("/api/auth/login-attempts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertNoSession(response);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task History_is_account_scoped_even_for_administrators_and_cannot_select_another_user(bool administrator)
    {
        var owner = await CreateUserAsync(administrator);
        var other = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        using var ownerFailure = await LoginAsync(client, owner.Email!, "WrongPassword!");
        Assert.Equal(HttpStatusCode.Unauthorized, ownerFailure.StatusCode);
        using var ownerLogin = await LoginAsync(client, owner.Email!);
        Assert.Equal(HttpStatusCode.OK, ownerLogin.StatusCode);
        using var otherClient = factory.CreateLoginClient("192.0.2.2");
        using var otherLogin = await LoginAsync(otherClient, other.Email!);
        Assert.Equal(HttpStatusCode.OK, otherLogin.StatusCode);

        using var history = await client.GetAsync($"/api/auth/login-attempts?userId={other.Id}");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        Assert.True(history.Headers.CacheControl!.NoStore);
        var body = await history.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetArrayLength());
        Assert.Equal("Succeeded", body[0].GetProperty("outcome").GetString());
        Assert.Equal("Failed", body[1].GetProperty("outcome").GetString());
        foreach (var attempt in body.EnumerateArray())
        {
            Assert.Equal(new[] { "ipAddress", "occurredAt", "outcome" },
                attempt.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());
            Assert.Equal(IPAddress.Parse("192.0.2.1").MapToIPv6().ToString(), attempt.GetProperty("ipAddress").GetString());
        }
        Assert.DoesNotContain(other.Id, body.GetRawText());
        Assert.DoesNotContain(other.Email!, body.GetRawText());
    }

    [Fact]
    public async Task Successful_login_warns_only_about_own_failures_since_the_previous_success()
    {
        var user = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        using var unrelated = await LoginAsync(client, "unknown@example.com");
        for (var i = 0; i < 2; i++)
        {
            using var failed = await LoginAsync(client, user.Email!, "WrongPassword!");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }
        using var first = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        var activity = firstBody.GetProperty("loginActivity");
        Assert.Equal(2, activity.GetProperty("failedAttemptsSinceLastLogin").GetInt32());
        Assert.Equal(JsonValueKind.Null, activity.GetProperty("previousSuccessfulLoginAt").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, activity.GetProperty("lastFailedAttemptAt").ValueKind);
        var previousSuccess = (await AttemptsAsync()).Single(a => a.Outcome == LoginAttemptOutcome.Succeeded).OccurredAt;

        using var second = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondBody = await second.Content.ReadFromJsonAsync<JsonElement>();
        var nextActivity = secondBody.GetProperty("loginActivity");
        Assert.Equal(0, nextActivity.GetProperty("failedAttemptsSinceLastLogin").GetInt32());
        Assert.Equal(previousSuccess, nextActivity.GetProperty("previousSuccessfulLoginAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, nextActivity.GetProperty("lastFailedAttemptAt").ValueKind);
    }

    [Fact]
    public async Task History_is_limited_to_the_latest_50_completed_own_attempts()
    {
        var user = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        using var login = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.LoginAttempts.AddRange(Enumerable.Range(0, 60).Select(i => new LoginAttempt
            {
                UserId = user.Id, IpAddress = "192.0.2.3", OccurredAt = now.AddMinutes(i - 60),
                Outcome = i % 2 == 0 ? LoginAttemptOutcome.Failed : LoginAttemptOutcome.Succeeded
            }));
            db.LoginAttempts.Add(new LoginAttempt
            {
                IpAddress = "192.0.2.4", OccurredAt = now, Outcome = LoginAttemptOutcome.Failed
            });
            await db.SaveChangesAsync();
        }
        using var response = await client.GetAsync("/api/auth/login-attempts?limit=10000");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(50, body.GetArrayLength());
        var times = body.EnumerateArray().Select(a => a.GetProperty("occurredAt").GetDateTimeOffset()).ToArray();
        Assert.Equal(times.OrderByDescending(t => t).ToArray(), times);
        Assert.DoesNotContain("192.0.2.4", body.GetRawText());
    }

    [Fact]
    public async Task A_deleted_account_cannot_read_history_with_an_existing_cookie()
    {
        var user = await CreateUserAsync();
        using var client = factory.CreateLoginClient();
        using var login = await LoginAsync(client, user.Email!);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.Users.SingleAsync(u => u.Id == user.Id)).DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        using var history = await client.GetAsync("/api/auth/login-attempts");
        Assert.Equal(HttpStatusCode.Unauthorized, history.StatusCode);
    }

    [Fact]
    public async Task Unreachable_database_returns_service_unavailable_without_a_session()
    {
        using var unavailable = new ApiFactory(ApiFactory.UnreachableConnectionString);
        using var client = unavailable.CreateClient();
        using var response = await LoginAsync(client, "unknown@example.com");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertNoSession(response);
    }
}
