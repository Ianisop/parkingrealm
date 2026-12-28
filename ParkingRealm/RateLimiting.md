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

Run `dotnet test .\ParkingRealm.Tests --filter "UseCase=UC19"` from the repository root.
The two tests set the login failure limit and the shared API request limit to one on separate test servers.
Both check that the next request returns HTTP 429 with a positive `Retry-After` delay.

Setting either configuration value to zero or a negative integer should prevent startup with a configuration error.

## Deployment considerations

- Budgets are in memory, per application instance. Restarts reset them; multiple instances do not share counters. Use gateway-level or distributed enforcement if one deployment-wide quota is needed.
- Client identity is the connection's remote IP, normalized to IPv6 representation. Clients behind a shared NAT also share a budget. A connection without an IP uses a shared fallback budget.
- Behind a reverse proxy, configure forwarded headers with explicitly trusted proxies/networks **before** the rate limiter; otherwise clients may all share the proxy's budget. Do not trust arbitrary client-supplied `X-Forwarded-For` values.
- Fixed windows permit bursts around window boundaries. Login additionally uses persisted failure-based IP throttling and Identity account lockout; see [UC20 login security](LoginSecurity.md) for the independent policy and audit behavior.
