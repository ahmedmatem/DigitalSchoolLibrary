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

The default test host replaces PostgreSQL options before startup role seeding. It uses
in-memory data-protection keys, inert storage settings, and a no-op email sender.
These default tests make no PostgreSQL, email, R2, frontend, or migration calls. InMemory does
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
provisioning PostgreSQL or testing provider-specific constraint errors.

Configuration tests cover CORS origin rules and required email/CORS settings.
Development and Production startup checks use the same isolated DB/storage/email
replacements as the integration host; they do not verify live deployment
credentials or PostgreSQL availability. Missing required configuration must prevent
startup, and preflight tests distinguish allowed and untrusted origins.

## PostgreSQL provider integration

PostgreSqlTests use the same API/Identity code with a real Npgsql context instead
of InMemory. Set SCHOOLLIBRARY_TEST_POSTGRES to a dedicated PostgreSQL 17 server
connection (maintenance database: postgres; account needs CREATEDB). Every case
creates a unique database, applies InitialPostgreSql, and drops that database in
cleanup. The variable is required in CI; locally missing configuration produces
explicit skips. No existing application database is migrated or erased.

These cases cover migrations/seeds/model drift, collection defaults, actual
check violations and stale-update concurrency, UTC timestamps, Cyrillic and
literal-wildcard search, API resource writes/saved library/archive, and real
registration/login/admin temporary password/change/reset/token replay/cookies.
Email is captured locally and storage settings are inert; external delivery and
R2 operations are not invoked. See the root README for commands.

Deployment preparation regressions additionally cover forwarded HTTPS/IP trust,
rejection of untrusted peers, distinct per-client recovery limits, ignored
X-Forwarded-For spoofing, anonymous non-redirected health probes and invalid proxy
configuration. PostgreSQL cases upgrade the existing baseline without losing
rows and verify a real cookie/reset token across two independent persistent-key
API hosts; a password reset still invalidates the old cookie. Railway release
execution itself is not performed by these tests.
