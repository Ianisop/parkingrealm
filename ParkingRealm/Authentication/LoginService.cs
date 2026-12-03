using System.Data.Common;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ParkingRealm.Data;
using ParkingRealm.Endpoints;

namespace ParkingRealm.Authentication;

public record LoginActivity(
    DateTimeOffset? PreviousSuccessfulLoginAt,
    int FailedAttemptsSinceLastLogin,
    DateTimeOffset? LastFailedAttemptAt);

public record LoginAttemptResult(
    LoginAttemptOutcome Outcome,
    ApplicationUser? User = null,
    ClaimsPrincipal? Principal = null,
    int? RetryAfterSeconds = null,
    Dictionary<string, string[]>? Errors = null,
    LoginActivity? Activity = null);

public class LoginService(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IOptions<LoginSecurityOptions> options,
    TimeProvider timeProvider,
    ILogger<LoginService> logger)
{
    public async Task<LoginAttemptResult> LoginAsync(LoginRequest request, IPAddress? remoteIp, CancellationToken ct)
    {
        var ip = remoteIp?.MapToIPv6().ToString() ?? "unknown";
        var settings = options.Value;
        var errors = request.Validate();

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // Transaction-owned locks serialize failure checks across application instances too.
            await AcquireLockAsync($"LoginIp:{ip}", ct);
            var now = timeProvider.GetUtcNow();
            var windowStart = now.AddMinutes(-settings.IpFailureWindowMinutes);
            var thresholdFailure = await db.LoginAttempts
                .Where(a => a.IpAddress == ip && a.OccurredAt > windowStart &&
                    (a.Outcome == LoginAttemptOutcome.Failed || a.Outcome == LoginAttemptOutcome.LockedOut ||
                     a.Outcome == LoginAttemptOutcome.InvalidRequest))
                .OrderByDescending(a => a.OccurredAt)
                .Skip(settings.IpMaxFailedAttempts - 1)
                .Select(a => (DateTimeOffset?)a.OccurredAt)
                .FirstOrDefaultAsync(ct);

            var attempt = new LoginAttempt { IpAddress = ip, OccurredAt = now };
            db.LoginAttempts.Add(attempt);
            // Verify audit storage before checking credentials or changing lockout state.
            await db.SaveChangesAsync(ct);

            LoginAttemptResult result;
            if (thresholdFailure.HasValue)
            {
                var retryAfter = Math.Max(1, (int)Math.Ceiling(
                    (thresholdFailure.Value.AddMinutes(settings.IpFailureWindowMinutes) - now).TotalSeconds));
                result = new(LoginAttemptOutcome.RateLimited, RetryAfterSeconds: retryAfter);
            }
            else if (errors.Count > 0)
            {
                result = new(LoginAttemptOutcome.InvalidRequest, Errors: errors);
            }
            else
            {
                var email = request.Email!.Trim();
                var accountKey = Convert.ToHexString(SHA256.HashData(
                    Encoding.UTF8.GetBytes(userManager.NormalizeEmail(email)!)));
                await AcquireLockAsync($"LoginAccount:{accountKey}", ct);
                var user = await userManager.FindByEmailAsync(email);
                if (user is null || user.DeletedAt is not null)
                {
                    result = new(LoginAttemptOutcome.Failed);
                }
                else
                {
                    attempt.UserId = user.Id;
                    var check = await signInManager.CheckPasswordSignInAsync(user, request.Password!, lockoutOnFailure: true);
                    if (check.Succeeded)
                    {
                        // Load all claims before committing; the endpoint issues a cookie only afterward.
                        var principal = await signInManager.CreateUserPrincipalAsync(user);
                        var activity = await GetActivityAsync(user.Id, ct);
                        result = new(LoginAttemptOutcome.Succeeded, user, principal, Activity: activity);
                    }
                    else
                    {
                        result = new(check.IsLockedOut ? LoginAttemptOutcome.LockedOut : LoginAttemptOutcome.Failed);
                    }
                }
            }

            attempt.Outcome = result.Outcome;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException)
        {
            // Do not include submitted credentials or database exception details in application logs.
            logger.LogError("Login auditing failed ({ErrorType}); no session was issued.", ex.GetType().Name);
            return new(LoginAttemptOutcome.Unavailable);
        }
    }

    private async Task<LoginActivity> GetActivityAsync(string userId, CancellationToken ct)
    {
        var previousSuccess = await db.LoginAttempts
            .Where(a => a.UserId == userId && a.Outcome == LoginAttemptOutcome.Succeeded)
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Select(a => (DateTimeOffset?)a.OccurredAt).FirstOrDefaultAsync(ct);
        var failures = db.LoginAttempts.Where(a => a.UserId == userId &&
            (a.Outcome == LoginAttemptOutcome.Failed || a.Outcome == LoginAttemptOutcome.LockedOut));
        if (previousSuccess.HasValue)
            failures = failures.Where(a => a.OccurredAt > previousSuccess.Value);
        var summary = await failures.GroupBy(a => a.UserId)
            .Select(group => new { Count = group.Count(), Last = group.Max(a => (DateTimeOffset?)a.OccurredAt) })
            .SingleOrDefaultAsync(ct);
        return new(previousSuccess, summary?.Count ?? 0, summary?.Last);
    }

    private async Task AcquireLockAsync(string resource, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 5000;
            IF @result < 0 THROW 51000, 'Unable to acquire the login security lock.', 1;
            """, ct);
    }
}
