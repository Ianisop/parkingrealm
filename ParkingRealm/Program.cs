using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Threading.RateLimiting;
using ParkingRealm.Booking;
using ParkingRealm.Authentication;
using ParkingRealm.Data;
using ParkingRealm.Endpoints;
using ParkingRealm.Registry;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
    options.SwaggerDoc("v1", new()
    {
        Title = "ParkingRealm API",
        Version = "v1",
        Description = "Sign in using POST /api/auth/login to test authenticated endpoints. " +
            "Swagger UI uses the session cookie and automatically supplies CSRF tokens for write requests."
    }));

var rateLimitPermitLimit = builder.Configuration.GetValue("RateLimiting:PermitLimit", 100);
var rateLimitWindowSeconds = builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60);
if (rateLimitPermitLimit <= 0 || rateLimitWindowSeconds <= 0)
    throw new InvalidOperationException("RateLimiting:PermitLimit and RateLimiting:WindowSeconds must be positive integers.");

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitPermitLimit,
                Window = TimeSpan.FromSeconds(rateLimitWindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers["Retry-After"] =
                Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);

        await context.HttpContext.Response.WriteAsJsonAsync(
            new { error = "Too many requests. Please try again later." }, cancellationToken);
    };
});

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<ReservationService>();
builder.Services.AddScoped<LoginService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<LoginSecurityOptions>()
    .BindConfiguration(LoginSecurityOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddHttpClient<IVehicleRegistry, HttpVehicleRegistry>(client =>
{
    var baseUrl = builder.Configuration["VehicleRegistry:BaseUrl"];
    if (!string.IsNullOrWhiteSpace(baseUrl))
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("VehicleRegistry:TimeoutSeconds", 5));
});

builder.Services
    .AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies();

builder.Services.AddAuthorization(options =>
    options.AddPolicy("Administrator", policy => policy.RequireRole(AdministratorProvisioning.RoleName)));

builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
    })
    .AddRoles<IdentityRole>()
    .AddSignInManager()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// Password reset links are valid for 30 minutes unless configured otherwise.
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromMinutes(builder.Configuration.GetValue("PasswordReset:TokenLifespanMinutes", 30.0)));
builder.Services.AddSingleton<IPasswordResetSender, LoggingPasswordResetSender>();
builder.Services.AddScoped<PasswordResetService>();

builder.Services.AddOptions<IdentityOptions>()
    .Configure<IOptions<LoginSecurityOptions>>((identity, security) =>
    {
        identity.Lockout.AllowedForNewUsers = true;
        identity.Lockout.MaxFailedAccessAttempts = security.Value.AccountMaxFailedAttempts;
        identity.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(security.Value.AccountLockoutMinutes);
    });

builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    // Check the stamp on every request so a deleted user's session ends immediately.
    options.ValidationInterval = TimeSpan.Zero);

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;

    // This is an API: answer 401/403 instead of redirecting to a login page.
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

builder.Services.AddProblemDetails();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(options =>
        options.AddPolicy("ReactDev", policy =>
            policy.WithOrigins("http://localhost:3000")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
                .WithExposedHeaders("Retry-After")));
}

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Initialize the configured development database before Identity queries it.
    // Production migrations remain a deployment responsibility.
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync();

    // Populate an empty development parking lot without duplicating existing spots.
    if (!await db.ParkingSpaces.AnyAsync())
    {
        for (var row = 1; row <= 4; row++)
        {
            for (var column = 1; column <= 5; column++)
            {
                var position = (row - 1) * 5 + column;
                db.ParkingSpaces.Add(new ParkingSpace
                {
                    Row = row,
                    Column = column,
                    IsAccessible = position <= 2,
                    HasCharger = position > 16
                });
            }
        }

        await db.SaveChangesAsync();
    }
}

if (args is ["--grant-admin", var email])
{
    using var scope = app.Services.CreateScope();
    var result = await AdministratorProvisioning.GrantAsync(scope.ServiceProvider, email);
    if (!result.Succeeded)
    {
        foreach (var error in result.Errors)
            Console.Error.WriteLine($"{error.Code}: {error.Description}");
        Environment.ExitCode = 1;
    }
    else Console.WriteLine("Administrator role provisioned. Sign in again to refresh the session.");
    return;
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseCors("ReactDev");
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("v1/swagger.json", "ParkingRealm API v1");
        options.UseRequestInterceptor("""
            async (request) => {
                const url = new URL(request.url, window.location.href);
                if (["POST", "PUT", "PATCH", "DELETE"].includes(request.method.toUpperCase()) &&
                    !url.pathname.includes("/api/auth/")) {
                    const response = await fetch("../api/antiforgery", { credentials: "same-origin" });
                    if (response.ok) {
                        const token = await response.json();
                        request.headers["X-CSRF-TOKEN"] = token.requestToken;
                    }
                }
                return request;
            }
            """);
    });
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => "Hello World!");
app.MapAuthEndpoints();
app.MapPasswordResetEndpoints();
app.MapVehicleEndpoints();
app.MapParkingEndpoints();
app.MapReservationEndpoints();
app.MapBookingSecurityEndpoints();
app.MapBookingStatisticsEndpoints();
app.MapUserAdministrationEndpoints();

app.Run();

public partial class Program;
