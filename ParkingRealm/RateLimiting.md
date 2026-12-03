# API rate limiting

Every mapped API route uses a shared fixed-window budget per remote IP address, including anonymous login/registration, protected routes, and administrator routes. The root route is also limited. No endpoint opt-in is required. Requests rejected by authorization still consume permits because the limiter runs before authentication and authorization.

## Configuration

`appsettings.json` defaults:

```json
"RateLimiting": {
  "PermitLimit": 100,
  "WindowSeconds": 60
}
```

Both values must be positive integers. Configuration can also be supplied through environment variables `RateLimiting__PermitLimit` and `RateLimiting__WindowSeconds`, or standard ASP.NET Core command-line configuration. Restart the application after changing these settings.

The limit is shared across routes, not multiplied by the number of endpoints. No requests are queued. Exhausted clients receive HTTP **429**, an integer `Retry-After` delay in seconds, and this JSON body:

```json
{ "error": "Too many requests. Please try again later." }
```

The development CORS policy exposes `Retry-After` to the React client. CORS preflight requests are handled before rate limiting so browsers can read actual API responses.

## Validation

Build from the repository root:

```powershell
dotnet build ParkingRealm/ParkingRealm.csproj
```

For a database-independent smoke test, start an isolated local instance with a small limit in one terminal:

```powershell
dotnet run --project ParkingRealm/ParkingRealm.csproj --no-launch-profile -- --environment Production --urls http://127.0.0.1:5088 --RateLimiting:PermitLimit=3 --RateLimiting:WindowSeconds=30
```

Using Production here skips development database migrations and seeding. The test only allows root requests and one unauthorized request to execute; all other routes are checked after the budget is exhausted. It sends no credentials and performs no database writes. Do not use this command to expose a production service.

After the server starts, run in another terminal with Windows PowerShell 5.1 or PowerShell 7 or later:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ParkingRealm/scripts/Test-ApiRateLimiting.ps1
```

The execution-policy option applies only to that child process; it does not change the machine or user policy.

The script targets loopback only and checks:

- Exactly three successful requests in a fresh window.
- HTTP 429 across every currently mapped API route and HTTP method.
- The JSON rejection body and positive `Retry-After` value.
- Permit replenishment after the window resets.
- HTTP 401 on a protected route after replenishment, confirming authorization still applies.

Allow approximately two rate-limit windows for completion. Do not run browsers or other clients against that instance during the test. The script's `-PermitLimit` must match the server and be at least two; its default base URI is `http://127.0.0.1:5088` and can be changed with `-BaseUri`.

Setting either configuration value to zero or a negative integer should prevent startup with a configuration error.

## Deployment considerations

- Budgets are in memory, per application instance. Restarts reset them; multiple instances do not share counters. Use gateway-level or distributed enforcement if one deployment-wide quota is needed.
- Client identity is the connection's remote IP, normalized to IPv6 representation. Clients behind a shared NAT also share a budget. A connection without an IP uses a shared fallback budget.
- Behind a reverse proxy, configure forwarded headers with explicitly trusted proxies/networks **before** the rate limiter; otherwise clients may all share the proxy's budget. Do not trust arbitrary client-supplied `X-Forwarded-For` values.
- Fixed windows permit bursts around window boundaries. Login additionally uses persisted failure-based IP throttling and Identity account lockout; see [UC20 login security](LoginSecurity.md) for the independent policy and audit behavior.
