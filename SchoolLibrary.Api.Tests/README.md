# API integration tests

See the [backend development guide](../README.md) for setup, configuration and CI.

Run from the repository root using the .NET 10 SDK:

```sh
dotnet restore
dotnet build
dotnet test
```

WebApplicationFactory starts the real Program, controllers, model validation,
exception handler, authorization, cookie authentication, Identity password/token
providers, and password-recovery rate limiter. No auth service or authentication
handler is mocked. Each test case has a separate host and uniquely named EF
InMemory database, so users and rate-limit counters are isolated. HTTPS clients
retain cookies and disable redirects to expose authentication status codes.

The test host replaces SQL Server options before startup role seeding. It uses
in-memory data-protection keys, inert storage settings, and a no-op email sender.
There are no SQL Server, email, R2, frontend, or migration calls. InMemory does
not verify SQL translation, relational constraints, or transaction behavior.

Coverage includes anonymous 401s without redirects; automatic validation 400s
with field errors; generic forgot-password success; invalid/valid Identity reset
tokens; rejected and successful password changes; MeDto flags and refreshed
cookies; logout; and the sixth password-recovery request returning 429.

Application validation regression checks verify that GlobalExceptionHandler
preserves the errors dictionary when serializing ValidationProblemDetails.
Invalid reset tokens expose the general error entry; an incorrect current
password exposes the Identity PasswordMismatch entry. Both responses retain
their status, detail, and instance. Automatic MVC field validation remains
covered separately.

Error-contract coverage additionally checks empty 401/403/404/429 responses,
ProblemDetails on invalid login, and direct handler tests for 400/401/404/409/500,
redacted logs/payloads and client cancellation. Non-concurrency database failures
remain generic 500s. These handler cases simulate exceptions rather than
provisioning a SQL Server or testing provider-specific constraint errors.

Configuration tests cover CORS origin rules and required email/CORS settings.
Development and Production startup checks use the same isolated DB/storage/email
replacements as the integration host; they do not verify live deployment
credentials or SQL availability. Missing required configuration must prevent
startup, and preflight tests distinguish allowed and untrusted origins.
