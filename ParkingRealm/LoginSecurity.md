# UC20 — Login-attempt recording and security

`POST /api/auth/login` records credential-check outcomes for both ordinary users and administrators. Its success response includes the existing user fields and a private account-activity summary; callers cannot select roles or retrieve another account's records.

## Policy

```json
"LoginSecurity": {
  "AccountMaxFailedAttempts": 5,
  "AccountLockoutMinutes": 15,
  "IpMaxFailedAttempts": 10,
  "IpFailureWindowMinutes": 15
}
```

- ASP.NET Core Identity locks an account for 15 minutes after five failed password checks. Successful authentication resets its failure counter. Existing accounts must have Identity's `LockoutEnabled` flag set to participate; Identity enables it for newly created accounts.
- Ten recorded failures from one connection IP in the preceding 15 minutes block further login checks from that IP with HTTP 429. Failures for unknown/deleted accounts, locked accounts, and invalid login payloads all contribute. Successful logins do not erase an IP's failures.
- IP-throttled attempts are recorded but do not extend the failure window. `Retry-After` indicates when enough failures expire to allow another check; it does not disclose account lockout status.
- The existing global API rate limit remains active and independent. Requests rejected there never reach login auditing. Likewise, malformed JSON rejected by ASP.NET Core before the handler runs is not recorded here.
- Settings accept standard environment-variable overrides such as `LoginSecurity__AccountMaxFailedAttempts`; restart after changes. Account thresholds must be 1–100, IP thresholds 1–1000, and durations 1–1440 minutes. Invalid values fail startup.

## Responses

| Condition | Status | Behavior |
| --- | --- | --- |
| Correct credentials and committed audit | 200 | Issue the normal nonpersistent Identity session cookie |
| Wrong password, unknown/deleted account, or account lockout | 401 | Identical generic title: `Invalid email or password.`; no new session |
| Missing email/password in a bound login payload | 400 | Existing validation errors, with an `InvalidRequest` audit outcome |
| Persisted IP-failure budget exhausted | 429 | Generic problem response and integer `Retry-After`; no credential check or new session |
| Database/audit persistence unavailable | 503 | Generic temporary-unavailability problem; no new session |

Login responses use `Cache-Control: no-store`. Failure responses contain no email, internal user ID, role, lockout details, or password. A failed login does not revoke a session that was already present.

## User awareness

- The login page explains that attempts are recorded and repeated failures can temporarily block login. Anonymous credential errors remain generic; the UI does not disclose account existence or remaining account attempts.
- After successful authentication, `loginActivity` contains `previousSuccessfulLoginAt`, `failedAttemptsSinceLastLogin`, and `lastFailedAttemptAt`. The application shows a dismissible confirmation or failed-attempt warning and links to the account's history. Prior failures are counted only for that account since its previous recorded success; the current success is not mistaken for the previous one.
- Both ordinary users and administrators have a **Loginforsøg** navigation item. `GET /api/auth/login-attempts` requires authentication and derives ownership exclusively from the session. A supplied `userId` or larger `limit` cannot change the account or the fixed 50-record cap.
- History returns only timestamp, outcome, and IP address for the account's latest completed successful/failed/locked-out attempts, newest first. It returns no internal audit IDs, user IDs, submitted emails, credentials, or other users' history. Responses use `Cache-Control: no-store`; deleted accounts cannot use old sessions to retrieve history.
- Attempts for unknown accounts, malformed requests, and IP-throttled attempts have no user reference and are not attributed to an account merely because an IP matches. Consequently, the history is not a list of every rejected request from that IP.
- The history page provides loading/error/empty states, refresh, local-time timestamps, and advice to contact the system administrator for unrecognized attempts. It remains available after reloading the application; the post-login notice is shown for the current sign-in only. No emails are sent.
- A login HTTP 429 displays a retry countdown based on `Retry-After`, and temporarily disables resubmission. HTTP 503 displays a temporary-unavailability message instead of implying that the password was wrong.

## Persistence and concurrency

`LoginAttempts` stores only an identity key, UTC timestamp, normalized connection IP, optional internal user ID, and outcome. No submitted email, password, password hash, request body, or cookie is stored. Outcomes distinguish `Succeeded`, `Failed`, `LockedOut`, `RateLimited`, and `InvalidRequest`. `InProgress` exists only inside an uncommitted transaction; storage failures return `Unavailable` internally without falsely claiming a durable audit record.

The initial audit insert, Identity counter changes, final outcome, and principal creation are coordinated in one SQL transaction. A cookie is issued only after commit. If persistence fails, the transaction rolls back and the endpoint fails closed. Application error logging does not include credentials or database exception details.

Transaction-owned SQL Server application locks serialize checks for each IP and normalized account across application instances using the same database. The IP failure query uses the indexed `(IpAddress, OccurredAt)` history, so failures survive restarts. A five-second lock-acquisition timeout also fails closed with 503. SQL Server permissions must allow transaction-owned `sys.sp_getapplock` calls.

Hard-deleting a user sets audit `UserId` references to null, preserving deletion behavior. Deleted/anonymized accounts remain unable to authenticate. History is private to the account owner, even for administrators; there is no unrestricted audit-query endpoint.

IP addresses and internal user references are security-sensitive personal data. Restrict database/log access and define a retention/deletion policy appropriate to the deployment. Retention must cover at least the configured IP-failure window; no automatic deletion policy is assumed here. Behind a reverse proxy, configure only explicitly trusted forwarded headers before rate limiting/authentication. Do not trust arbitrary client-provided IP headers.

## Schema deployment

The additive `20261125105448_AddLoginAttempts` migration creates only `LoginAttempts`, its indexes, and its nullable foreign key. Apply it to a migration-managed database before deploying this login flow. Production migrations remain a deployment responsibility; development startup retains its existing automatic migration behavior.

Use the EF CLI matching the project's EF version and the intended production connection configuration:

```powershell
dotnet ef database update --project ParkingRealm/ParkingRealm.csproj -- --environment Production
```

Back up the intended database and verify its migration history first. Do not reset a database or mark legacy tables as migrated merely because Identity tables already exist. If the new audit table is missing or inaccessible, login intentionally returns 503 rather than silently skipping recording.

## Backend acceptance tests

```powershell
dotnet test ParkingRealm.Tests/ParkingRealm.Tests.csproj --filter FullyQualifiedName~LoginAttemptTests
```

These tests require SQL Server LocalDB. They create and delete only a unique `ParkingRealm_LoginTests_<guid>` database; they do not migrate or reset the application's development database. They cover successful ordinary/admin login, generic credential errors, lockout and counter reset, IP throttling/recovery, parallel requests, rollback on audit failures, no-cookie failure behavior, deletion compatibility, unavailable storage, private bounded history, and post-login notices scoped to the verified account.
