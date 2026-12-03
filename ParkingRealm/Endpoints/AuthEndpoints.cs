using System.Security.Claims;
using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ParkingRealm.Authentication;
using ParkingRealm.Data;

namespace ParkingRealm.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/register", RegisterAsync);
        app.MapPost("/api/auth/login", LoginAsync);
        app.MapGet("/api/auth/me", GetCurrentUserAsync).RequireAuthorization();
        app.MapGet("/api/auth/login-attempts", GetLoginAttemptsAsync).RequireAuthorization();
        // Deliberately anonymous so a logout with an already expired session still succeeds.
        app.MapPost("/api/auth/logout", LogoutAsync);
    }

    private static async Task<IResult> LogoutAsync(SignInManager<ApplicationUser> signInManager)
    {
        await signInManager.SignOutAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext context,
        LoginService loginService,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var result = await loginService.LoginAsync(request, context.Connection.RemoteIpAddress, ct);
        switch (result.Outcome)
        {
            case LoginAttemptOutcome.Succeeded:
                await context.SignInAsync(IdentityConstants.ApplicationScheme, result.Principal!,
                    new AuthenticationProperties { IsPersistent = false });
                var user = result.User!;
                return Results.Ok(new
                {
                    user.Id, user.Email, user.FirstName, user.LastName,
                    IsAdministrator = result.Principal!.IsInRole(AdministratorProvisioning.RoleName),
                    LoginActivity = result.Activity
                });
            case LoginAttemptOutcome.InvalidRequest:
                return Results.ValidationProblem(result.Errors!);
            case LoginAttemptOutcome.RateLimited:
                context.Response.Headers["Retry-After"] = result.RetryAfterSeconds!.Value.ToString(CultureInfo.InvariantCulture);
                return Results.Problem(title: "Too many failed login attempts. Try again later.",
                    statusCode: StatusCodes.Status429TooManyRequests);
            case LoginAttemptOutcome.Unavailable:
                return Results.Problem(title: "Login is temporarily unavailable. Try again later.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            default:
                return InvalidCredentials();
        }
    }

    private static async Task<IResult> GetCurrentUserAsync(ClaimsPrincipal principal, UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.GetUserAsync(principal);
        return user is null || user.DeletedAt is not null
            ? Results.Unauthorized()
            : Results.Ok(ToUserResponse(user, principal.IsInRole(AdministratorProvisioning.RoleName)));
    }

    private static async Task<IResult> GetLoginAttemptsAsync(
        ClaimsPrincipal principal, UserManager<ApplicationUser> userManager, ApplicationDbContext db,
        HttpResponse response, CancellationToken ct)
    {
        response.Headers.CacheControl = "no-store";
        var user = await userManager.GetUserAsync(principal);
        if (user is null || user.DeletedAt is not null)
            return Results.Unauthorized();

        var attempts = await db.LoginAttempts.AsNoTracking()
            .Where(a => a.UserId == user.Id && (a.Outcome == LoginAttemptOutcome.Succeeded ||
                a.Outcome == LoginAttemptOutcome.Failed || a.Outcome == LoginAttemptOutcome.LockedOut))
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Take(50)
            .Select(a => new { a.OccurredAt, a.IpAddress, a.Outcome }).ToListAsync(ct);
        return Results.Ok(attempts.Select(a => new { a.OccurredAt, a.IpAddress, Outcome = a.Outcome.ToString() }));
    }

    // Unknown, deleted, locked accounts and wrong passwords all receive the same response.
    private static IResult InvalidCredentials() =>
        Results.Problem(title: "Invalid email or password.", statusCode: StatusCodes.Status401Unauthorized);

    private static object ToUserResponse(ApplicationUser user, bool isAdministrator) =>
        new { user.Id, user.Email, user.FirstName, user.LastName, IsAdministrator = isAdministrator };

    private static async Task<IResult> RegisterAsync(RegisterRequest request, UserManager<ApplicationUser> userManager)
    {
        var errors = request.Validate();
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var email = request.Email!.Trim();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = request.FirstName!.Trim(),
            LastName = request.LastName!.Trim(),
            PhoneNumber = request.PhoneNumber
        };

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, request.Password!);
        }
        catch (DbUpdateException ex) when (UserValidation.IsUniqueViolation(ex))
        {
            // Another request registered the same email between the uniqueness check and the insert.
            return UserValidation.DuplicateEmail();
        }

        if (!result.Succeeded)
            return Results.ValidationProblem(UserValidation.MapIdentityErrors(result.Errors));

        return Results.Json(
            new { user.Id, user.Email, user.FirstName, user.LastName, user.PhoneNumber },
            statusCode: StatusCodes.Status201Created);
    }
}
