# Digital School Library — backend

ASP.NET Core API for the Digital School Library: a student resource catalog and
saved library, teacher resource management, admin moderation/user management,
and authentication/password recovery. The client is in the separate
[frontend repository](https://github.com/ahmedmatem/DigitalSchoolLibrary-fe).

## Architecture

| Project | Responsibility |
| --- | --- |
| SchoolLibrary.Api | Controllers, HTTP pipeline, configuration and ProblemDetails |
| SchoolLibrary.Application | Service interfaces, DTOs and application exceptions; request validation uses DataAnnotations |
| SchoolLibrary.Domain | Entities, enums and domain constants |
| SchoolLibrary.Infrastructure | EF Core/PostgreSQL, Identity/Data Protection keys, services, R2 and Resend |
| SchoolLibrary.Application.Tests | DTO validation unit tests |
| SchoolLibrary.Infrastructure.Tests | Service, model/configuration tests with controlled dependencies |
| SchoolLibrary.Api.Tests | API integration and exception-handler tests |

The solution is `SchoolLibrary.slnx`. Auth business logic is in AuthService;
there is no parallel command/handler validation pipeline.

## Prerequisites and branch workflow

- .NET 10 **SDK**, including the ASP.NET Core runtime (`dotnet --info`). There is
  currently no global.json pin; use a supported .NET 10 SDK.
- PostgreSQL 17, locally via Docker (`postgres:17-bookworm`) or an existing server.
  The application role needs access to its database; the migration role needs
  permission to create/update its schema.
- EF CLI compatible with EF Core 10 (current EF packages: 10.0.15).
- For an actual app startup: R2 bucket credentials and Resend configuration.
  Unit/InMemory tests need no external services. PostgreSQL integration tests
  additionally require an isolated PostgreSQL server (see below).
- Git; Node/npm are required only for the separate frontend.

Develop in `ai`. Begin work with a clean status check and `git pull --ff-only
origin ai`. Preserve unrelated local edits. Make focused commits after checks;
push to `ai` only after explicit approval. Integration uses PRs `ai → dev` and
`dev → master`; do not directly change stable branches as part of AI work.
CI checks do not merge, deploy or modify branches. Branch protection is managed
separately by the repository owner.

## Local setup

Run commands from this repository's root. Sprint 10 changes the database
provider to PostgreSQL. SQL Server connection strings and migrations are no
longer used by this branch. Existing SQL Server databases are not modified;
the old migrations remain in Git history. This is a fresh-database baseline,
not an in-place SQL Server upgrade or a data-transfer tool.

1. Restore packages: `dotnet restore SchoolLibrary.slnx`.
2. Configure API User Secrets (next section), including your PostgreSQL connection string.
3. Prepare a fresh PostgreSQL database with the new migration (below).
4. Trust the development HTTPS certificate where supported:
   `dotnet dev-certs https --trust`.
5. Start the API:

```sh
dotnet run --project SchoolLibrary.Api --launch-profile https
```

The HTTPS profile uses `https://localhost:7028` (also HTTP 5138) and sets
Development. The frontend uses `http://localhost:4200` locally. The HTTP-only
profile cannot provide a working secure-cookie login. Development exposes
`/openapi/v1.json`; no Swagger UI is configured by this project.

Startup validates required configuration before IdentitySeeder queries the
roles. It does not apply database migrations automatically.

## User Secrets and environment configuration

The API project already has a UserSecretsId. In Visual Studio, right-click
**SchoolLibrary.Api → Manage User Secrets**. Merge keys into the existing file;
do not overwrite other secrets or commit that file. Alternatively:

```sh
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=LibraryDb;Username=schoollibrary;Password=<local password>" --project SchoolLibrary.Api
dotnet user-secrets set "R2Storage:AccountId" "<account id>" --project SchoolLibrary.Api
dotnet user-secrets set "R2Storage:BucketName" "<actual bucket name>" --project SchoolLibrary.Api
dotnet user-secrets set "R2Storage:AccessKeyId" "<access key>" --project SchoolLibrary.Api
dotnet user-secrets set "R2Storage:SecretAccessKey" "<secret key>" --project SchoolLibrary.Api
dotnet user-secrets set "Email:ApiToken" "<Resend token>" --project SchoolLibrary.Api
```

Replace placeholders locally. User Secrets are development-only, unencrypted
and external to the repository. Environment variables override JSON/User Secrets;
check for an old environment override if changing a secret has no effect. Do
not paste secret values into logs, screenshots, shell transcripts or issues.

Development JSON supplies the local PostgreSQL host/database/username without
a password, localhost CORS/reset URL, and Resend sandbox delivery. Override the
complete DefaultConnection in API User Secrets, including your local password.
The old SQL Server User Secret takes precedence until you replace it; preserve
it privately if you need the previous branch, but do not use it with Npgsql.
For passwords containing connection-string delimiters, use proper Npgsql
quoting; JSON quoting is a separate layer.

Base appsettings.json leaves deployment-specific database/storage/email settings
empty. [appsettings.Production.example.json](SchoolLibrary.Api/appsettings.Production.example.json)
is a template only, not automatically loaded. Supply production values through
the hosting configuration/secret store. Do not commit a populated settings file.

| Configuration key | Environment variable | Purpose |
| --- | --- | --- |
| ConnectionStrings:DefaultConnection | `ConnectionStrings__DefaultConnection` | Npgsql Host/Port/Database/Username/Password; validate TLS certificates for remote TLS connections |
| R2Storage:AccountId | `R2Storage__AccountId` | R2 account identifier |
| R2Storage:BucketName | `R2Storage__BucketName` | Actual bucket name, required even when other R2 keys exist |
| R2Storage:AccessKeyId | `R2Storage__AccessKeyId` | Access key, secret store only |
| R2Storage:SecretAccessKey | `R2Storage__SecretAccessKey` | Secret key, secret store only |
| Email:ApiToken | `Email__ApiToken` | Resend API token |
| Email:FromAddress | `Email__FromAddress` | Verified sending-domain address outside Development |
| Email:FrontendBaseUrl | `Email__FrontendBaseUrl` | Public frontend URL for reset links, not the API URL |
| Email:UseTestRecipient | `Email__UseTestRecipient` | Must be false outside Development |
| Email:TestRecipient | `Email__TestRecipient` | Required when test delivery is enabled |
| Cors:AllowedOrigins:0 | `Cors__AllowedOrigins__0` | Exact frontend origin; use further indexes for more origins |
| AllowedHosts | `AllowedHosts` | Hosting allowlist, e.g. `library.example` |
| Environment | `ASPNETCORE_ENVIRONMENT` | Development locally; Production in deployment |

Non-development frontend URLs/origins must use HTTPS and cannot be localhost.
CORS origins have no path/trailing slash/wildcard. Reset base URLs may have a
frontend base path, but no credentials, query or fragment. Legacy
`RESEND_APITOKEN` remains supported and overrides Email:ApiToken when non-empty;
prefer one token source. Check DOTNET_ENVIRONMENT too if the effective environment
is unexpected; WebApplicationBuilder gives it precedence over
ASPNETCORE_ENVIRONMENT. Launch profiles set Development and are local tooling;
use `--no-launch-profile` when running with deployment-provided settings.

## Development database

Use PostgreSQL 17 both locally and in the intended Railway deployment. An
already-running `schoollibrary-postgres` with `LibraryDb` can be kept as-is;
do not start a second server on the same port or delete its volume.

For a new Docker setup, copy `.env.example` to `.env`, choose a local password,
then run:

```sh
docker volume create schoollibrary-pgdata
docker compose up -d
docker exec schoollibrary-postgres pg_isready -U schoollibrary -d LibraryDb
docker exec schoollibrary-postgres psql -U schoollibrary -d LibraryDb -c "SELECT current_database(), version();"
```

The named external volume survives container replacement. Compose binds port
5432 only to loopback; change POSTGRES_PORT locally if needed. POSTGRES_DB,
POSTGRES_USER and POSTGRES_PASSWORD initialize only an empty volume; changing
`.env` does not rename an existing database or reset its password. Do not use
`down -v` or delete the volume to solve a connection problem. If adopting the
manually created container into Compose, first stop and remove **only that
container**, keeping the existing volume and matching credentials. Otherwise
continue using `docker start schoollibrary-postgres`; Compose is optional.

The Docker password is not automatically read by ASP.NET Core. Set the matching
complete ConnectionStrings:DefaultConnection in API User Secrets. Keep `.env`
and credentials out of Git. The new initial migration creates the schema and
lookup seeds; ordinary app startup creates roles but does not apply schema migrations.
The separate `--migrate` release command applies pending migrations and exits.

Install/update the EF tool to 10.0.15 if necessary, then run:

```sh
dotnet tool install --global dotnet-ef --version 10.0.15
# If already installed: dotnet tool update --global dotnet-ef --version 10.0.15
dotnet ef migrations list --no-connect --project SchoolLibrary.Infrastructure --startup-project SchoolLibrary.Api -- --environment Development
dotnet ef database update --project SchoolLibrary.Infrastructure --startup-project SchoolLibrary.Api -- --environment Development
dotnet ef migrations has-pending-model-changes --project SchoolLibrary.Infrastructure --startup-project SchoolLibrary.Api -- --environment Development
```

Confirm the target is the intended **new PostgreSQL database** before updating.
The InitialPostgreSql baseline must not be applied to an old SQL Server database
or a populated PostgreSQL schema. Future changes get incremental migrations;
do not regenerate this baseline after it has been deployed.

Npgsql maps UTC DateTime values to timestamp with time zone; writes must use
UTC. Catalog, saved-resource and admin searches normalize both sides to lowercase
for case-insensitive substring matching, including Cyrillic. Contains keeps
percent/underscore literal rather than treating them as wildcard patterns.

On startup IdentitySeeder creates missing Student, Teacher and Admin roles.
It does **not** create users or a default admin password. Registration creates a
Student. Provision the first administrator through an authorized setup process;
this repository supplies no public bootstrap endpoint or default credentials.

For Railway, set ConnectionStrings__DefaultConnection as an Npgsql connection
string using the private PostgreSQL host and injected credentials. A Railway
`postgresql://...` DATABASE_URL is not automatically consumed by this app; do not
paste it unchanged into DefaultConnection. Choose TLS settings appropriate to
the endpoint and validate the certificate where TLS is used. Railway provisioning,
production secrets, backup/restore and deployment remain separate tasks.

Sprint 10 transition verification (2026-11-29): PostgreSQL 17.12 passed all
136 automated tests (including 11 PostgreSQL cases), with zero failures/skips.
Release build completed with zero warnings/errors. EF CLI applied the new
baseline to a fresh temporary database and repeated the update successfully;
model-drift detection found no changes and an idempotent SQL script generated.
The package audit reported no known vulnerable dependencies. Compose validation
and actionlint passed. This does not deploy to Railway or replace a local
browser smoke test after switching the API User Secret.

## Roles, authentication and password recovery

- **Student:** personal catalog and saved resources, subject to access rules.
- **Teacher:** own resources, create/edit, submission/moderation and archive flow.
- **Admin:** moderation, user management and permitted administrative actions.

Authentication uses ASP.NET Core Identity cookies, not browser-stored JWTs.
The `SchoolLibrary.Auth` cookie is HttpOnly, Secure=Always and SameSite=None.
Clients send credentials; API authorization failures do not redirect to HTML
login pages. Browser third-party-cookie restrictions can affect unrelated-site
hosting; preserve HTTPS and the existing supported deployment setup.

Register/login/me/logout and forgot/reset/change-password routes are under
`/api/auth`. Forgot-password returns the same success message for unknown or
inactive accounts. Active accounts receive a link to the configured frontend
`/reset-password` with encoded email/token. Token lifetime is 30 minutes;
password-recovery endpoints allow five requests per IP per 15-minute window.
Identity requires at least six characters, a lowercase letter and a digit.
Admin temporary passwords set MustChangePassword; the frontend requires change
before protected navigation. Never log passwords, reset URLs/tokens or cookies.

Resend setup: provide a token and sender. Development defaults use the sandbox
sender and `UseTestRecipient=true`; the sandbox test recipient is a delivery
sink, not the student's real inbox. For actual development email delivery,
configure an appropriate verified sender/recipient and delivery mode. Production
requires a verified-domain FromAddress and UseTestRecipient=false. Missing tokens
fail startup; an API permission/domain/delivery problem can still fail at send
time. A generic forgot-password response alone does not prove email delivery.

## R2 storage

Configure the existing bucket's account, exact bucket name and scoped access
credentials. The backend signs PUT/download URLs; the frontend uploads directly
to R2 with the signed Content-Type. Configure the bucket's own CORS for the
frontend origin and required operations/headers, including PUT and Content-Type.
API CORS does not configure R2 CORS. Keep signing credentials server-side and do
not log signed URLs. Do not make a bucket public as a workaround for failed PUTs.

Current defaults: upload URL lifetime 30 minutes, download URL 5 minutes;
resource files up to 50 MB, videos up to 250 MB and covers up to 5 MB. The storage
service also validates file kind, extension and MIME type; see
[R2FileStorageService](SchoolLibrary.Infrastructure/Storage/R2FileStorageService.cs)
for the actual allowlists. A successful API URL request does not prove the
browser-to-R2 upload succeeded.

## Build, tests and dependency audit

```sh
dotnet restore SchoolLibrary.slnx
dotnet build SchoolLibrary.slnx --configuration Release --no-restore
dotnet test SchoolLibrary.slnx --configuration Release --no-build --no-restore --logger trx --results-directory artifacts/test-results
dotnet list SchoolLibrary.slnx package --vulnerable --include-transitive
```

The existing tests use isolated InMemory stores and captured/no-op email.
PostgreSqlTests additionally create unique temporary databases on the server
specified by SCHOOLLIBRARY_TEST_POSTGRES, apply the actual migration and drop
only those databases afterward. Use a dedicated test server/account with
CREATEDB permission; never production credentials. No real R2/Resend calls occur.

For example, in PowerShell set the variable locally (do not share its value):

```powershell
$env:SCHOOLLIBRARY_TEST_POSTGRES = 'Host=localhost;Port=5432;Database=postgres;Username=schoollibrary;Password=<local password>'
dotnet test SchoolLibrary.slnx --configuration Release
Remove-Item Env:SCHOOLLIBRARY_TEST_POSTGRES
```

When this variable is absent, the PostgreSQL cases are explicitly skipped;
a green unit-only run does not establish provider compatibility. CI always
supplies an ephemeral PostgreSQL 17 service and runs them. Coverage includes
fresh/idempotent migrations and model drift, seeds/roles, collection defaults,
real constraints/concurrency, UTC round-trips, case-insensitive literal search,
resource create/update/save/archive, and the Identity password/cookie lifecycle.

See [Application tests](SchoolLibrary.Application.Tests/README.md),
[Infrastructure tests](SchoolLibrary.Infrastructure.Tests/README.md) and
[API tests](SchoolLibrary.Api.Tests/README.md). Npgsql.EntityFrameworkCore.PostgreSQL
10.0.4 requires EF Core >=10.0.15; EF packages are aligned at 10.0.15.
SQLClient and its Pkcs override were removed with the SQL Server provider.
Re-run the dependency audit after changes.

## Errors and logging

GlobalExceptionHandler uses ProblemDetails: 400 plus errors for application
validation, 404 for NotFoundException, 401 for missing service authentication,
409 for EF concurrency conflicts, and generic 500 for other unexpected/database
errors. Invalid login returns ProblemDetails.detail. Supported JSON requests
also receive ProblemDetails for otherwise empty 401/403/404/429 responses;
existing model-validation bodies are retained. Client-aborted cancellation is
499 with no body; unrelated server cancellation remains an unexpected error.

The handler logs exception type/status/method/path/trace ID, without raw exception
messages, query strings or request bodies. SQL diagnostics/stack traces are not
returned for unexpected failures; sensitive EF logging and developer exception
pages are not enabled. Do not enable logging of credential-bearing request data.

## CI

[Backend tests](.github/workflows/backend-tests.yml) runs on pushes to dev/master
and PRs targeting master. Pushes to ai do not trigger it; a PR from ai to master
still does. PR checks run before merge; push checks run after the commit/merge
has reached the target branch. The workflow must exist on that branch.

CI performs restore, Release build and all tests, cancels superseded runs for
the same ref and retains TRX artifacts for 14 days, including failed test runs.
It applies migrations only to disposable PostgreSQL test databases; it does not
use production services or deploy. Required merge checks
need separate branch protection; tests cannot protect a direct push before that
push happens.

## Manual Railway deployment (Sprint 10)

Deployment is performed by the project owner, not by GitHub Actions or an agent.
The repository now includes a multi-stage Dockerfile, .dockerignore and
railway.json. These files do not create services or deploy anything themselves.
The runtime image uses a non-root user and includes ICU for Bulgarian text.
PORT selects the HTTP listener (8080 by default in Docker); Railway terminates
public HTTPS and forwards requests to that listener.

1. Finish the normal PR/CI review before a production release. Record the exact
   commit to deploy. In Railway create/select the intended project/environment,
   add PostgreSQL **17**, and add an empty API service named `library-api` in the
   same region. These are owner actions and may incur costs. Keep the database
   private and retain its persistent volume. Start with one API replica; the
   recovery rate limiter is in-process, so multiple replicas need a distributed
   limit before claiming the same global per-IP quota.
2. For fully manual releases, leave the API service disconnected from GitHub
   automatic deployments and upload the chosen local checkout through the CLI.
   If using a GitHub-backed service instead, disable automatic deployments in
   Railway and use manual deploy controls; a git push alone must not release.
3. Set API variables in Railway (not appsettings, source code or Docker build
   arguments). Use one effective value per setting:

   | Variable | Value |
   | --- | --- |
   | ASPNETCORE_ENVIRONMENT | Production |
   | PORT | 8080 |
   | ConnectionStrings__DefaultConnection | Npgsql connection string using this project's private PostgreSQL host/database/credentials |
   | AllowedHosts | Actual API hostname plus `;healthcheck.railway.app` |
   | Cors__AllowedOrigins__0 | Exact HTTPS frontend origin, no trailing slash |
   | Email__FrontendBaseUrl | Actual HTTPS frontend URL for reset links |
   | Email__FromAddress | Verified Resend sending-domain address |
   | Email__ApiToken | Resend secret token; remove a conflicting legacy RESEND_APITOKEN |
   | Email__UseTestRecipient | false |
   | R2Storage__AccountId | R2 account |
   | R2Storage__BucketName | Actual bucket |
   | R2Storage__AccessKeyId | Scoped R2 access key |
   | R2Storage__SecretAccessKey | R2 secret key |
   | ReverseProxy__Enabled | true for the Railway edge ingress |
   | ReverseProxy__TrustAllProxies | See trust boundary below |

   If the PostgreSQL service is named `Postgres`, Railway variable references
   can build the connection value as:

   ```text
   Host=${{Postgres.PGHOST}};Port=${{Postgres.PGPORT}};Database=${{Postgres.PGDATABASE}};Username=${{Postgres.PGUSER}};Password="${{Postgres.PGPASSWORD}}";SSL Mode=Require
   ```

   Substitute the real service name. SSL Mode=Require encrypts the connection
   but does not validate server identity; VerifyFull additionally requires a
   trusted CA and matching hostname. Check the selected Railway endpoint's TLS
   configuration. DATABASE_URL is not automatically parsed by this application.
   Do not use the laptop's localhost, Windows authentication or public DB host
   for the API-to-Postgres connection. API User Secrets are not uploaded.
4. For production browser authentication, prefer frontend and API custom domains
   beneath the same registered domain. Unrelated pages.dev/up.railway.app sites
   can encounter browser third-party-cookie restrictions. Start with DNS-only
   routing for the API custom domain to Railway, so the documented single-hop
   client IP assumption holds. Add the final frontend origin to R2 bucket CORS
   separately; API CORS does not configure R2.
5. Install the official Railway CLI locally and log in. From the clean backend
   repository root, verify the commit and link the correct project/environment:

   ```powershell
   npm install -g @railway/cli
   railway login
   railway link
   git status --short --branch
   git log -1 --oneline
   railway up --service library-api
   ```

   The last command is the owner's explicit release action. The CLI uploads
   the local checkout, so verify it has no uncommitted edits. Railway builds the
   Dockerfile, then railway.json runs `dotnet SchoolLibrary.Api.dll --migrate`
   as a pre-deploy command. It applies pending migrations and exits; failure
   stops the release. It needs database access but does not start HTTP, seed
   users/roles or require R2/Resend delivery. Do not set it as the HTTP start
   command. The normal image entrypoint starts the API afterward and seeds roles.
6. Generate/configure the API domain targeting PORT 8080. Readiness path is
   `/health/ready` (database connectivity, no schema update or external calls);
   `/health/live` checks only the running process. Both allow anonymous HTTP
   probes without an HTTPS redirect and return only Healthy/Unhealthy. Railway
   probes readiness during deployment, not continuous uptime monitoring.
7. Check the logs without sharing secrets, then test health, registration,
   login/logout, resource create/open and password recovery from the intended
   frontend. Restart/redeploy the API and confirm a new valid login session
   survives. Establish and test backup/restore before production acceptance.
   Releasing old code does not roll back a schema migration; inspect schema
   compatibility and recovery options before any rollback.

### Railway proxy trust boundary

Forwarded headers are disabled by default. When enabled, the app consumes only
one hop of X-Forwarded-Proto and Railway's X-Real-IP, before redirects and the
per-IP password-recovery limiter. It does not trust X-Forwarded-Host or an
arbitrary client X-Forwarded-For chain.

If ingress proxy IPs are fixed, configure ReverseProxy__KnownProxies__0 (and
further indexes), leaving TrustAllProxies=false. Railway does not provide a
fixed proxy allowlist in the referenced header documentation. For its isolated
public HTTPS ingress, the explicit TrustAllProxies=true option accepts those
headers from any immediate peer. Use that option **only** when all access to
the API goes through that trusted ingress or trusted private services and the
edge supplies the headers. Do not expose a raw public API TCP endpoint. A peer
that bypasses the edge could otherwise spoof scheme/IP and bypass IP throttling.
Do not also enable ASPNETCORE_FORWARDEDHEADERS_ENABLED; use this one configuration.
Additional proxies/CDNs require a separately reviewed trust/header chain.

### Persistent authentication keys

The incremental PersistDataProtectionKeys migration adds DataProtectionKeys to
PostgreSQL; it does not replace the InitialPostgreSql baseline or remove data.
Apply it locally with Update-Database, or use the explicit --migrate command:

```sh
dotnet run --project SchoolLibrary.Api --launch-profile https -- --migrate
```

Data Protection uses the stable application name DigitalSchoolLibrary and the
shared database key ring. New cookies and reset tokens survive API replacement
when the database/key ring is retained. The switch from the old default key
location/application discriminator requires existing sessions to log in again.
Cookie expiry, security-stamp changes and reset-token expiry still apply.
No separate API volume is required, and the key table must be included in DB
backups. Do not delete old keys or share the key ring across unrelated apps.

Key XML is stored without application-level wrapping encryption. Database,
platform storage encryption and backup/access controls protect this deployment;
DB readers can access key material. Certificate/external key wrapping is not
configured or claimed by this change. Do not log/export the key XML.

References: [Railway manual upload](https://docs.railway.com/cli/up),
[config as code](https://docs.railway.com/config-as-code/reference),
[proxy headers](https://docs.railway.com/networking/public-networking/specs-and-limits),
[healthchecks](https://docs.railway.com/deployments/healthchecks), and
[ASP.NET Core key persistence](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0).

Local preparation verification (2026-11-29): restore/Release build/publish
succeeded with zero build warnings/errors; 147 tests passed with no failures or
skips against PostgreSQL 17.12, and the dependency audit found no known vulnerable
packages. Model-drift detection was clean. The multi-stage image built and passed
14 Production container checks: DB-only migration command and repeat, both
migrations applied, non-root execution, non-default PORT, health hostname/HTTP,
OpenAPI absent, Cyrillic registration, cookie flags, trusted edge scheme, key
persistence, cookie across container replacement with a read-only rootfs,
readiness 503 on DB loss and independent liveness 200.
The cloud build used a temporary proxy-CA secret and in-memory build storage;
its runtime layers were flattened with ownership/config retained to fit the
local VFS disk limit. These environment adaptations are not in the Dockerfile.
Actual Railway ingress/TLS, production variables and backup/restore still need
the owner's deployment acceptance. No Railway service or release was created.

## Troubleshooting and known limits

| Symptom | Check |
| --- | --- |
| `R2 BucketName is required` | Add the actual R2Storage:BucketName to API User Secrets; other R2 credentials do not imply a bucket name |
| PostgreSQL connection error in IdentitySeeder | Check container readiness, port, database, username/password and the effective User Secret; apply the migration before starting |
| Unsupported keyword Server/Trusted_Connection | Replace the old SQL Server connection string with Npgsql Host/Database/Username/Password settings |
| PostgreSQL database does not exist | pg_isready checks server readiness, not database existence; POSTGRES_DB applies only when initializing an empty volume |
| Missing tables during seeding | Apply existing migrations to the intended development database, then restart |
| OptionsValidationException | Verify environment/key names/overrides; errors name settings without showing values |
| Login appears successful but /me is 401 | Use HTTPS, trust the certificate, check credentials/CORS and browser cookie policy |
| Reset email missing | Check active account, sandbox delivery, token/sender/domain and provider status without sharing reset links |
| HTTP 429 | Wait for the password-recovery window; do not create retry loops |
| R2 PUT fails after URL creation | Check bucket CORS, signed Content-Type, credentials/expiry and file validation |

MustChangePassword restoration on a failed user update preserves the tracked
flag, but does not roll back an already successful Identity password write.
Historical Sprint 9 evidence below refers to the previous SQL Server branch.
CollectionType sentinel fixes changed no schema; their SQL-provider model tests
run without a live SQL connection. A subsequent one-off SQL Server 2022 check
passed 36 checks: clean/idempotent migrations, upgrade from the prior migration
with retained data, CollectionType round-trips (0 → SQL default 1, explicit 1/2),
real check-constraint/concurrency failures, and the Development API/Identity
registration/login/temporary-password/change/reset cycle with cookie invalidation
and reset-token replay rejection. It used isolated temporary SQL databases,
TestServer HTTP and captured email, not production data or real email delivery.
This is additional verification evidence, not SQL coverage added to the CI suite.
A subsequent one-off check against the configured real R2 bucket passed 10
checks through R2FileStorageService: unique temporary key, signed PUT/GET,
metadata existence, SHA-256 content equality, Content-Type, attachment/inline
disposition, deletion and subsequent 404. A PUT preflight for
http://localhost:4200 returned 204 with the origin, PUT and Content-Type allowed.
An unsigned GET returned 400. Only temporary objects were used and deleted;
no bucket settings were changed. This was an HTTP/service check, not a full
browser upload or a production-origin CORS check, and is not added to CI.
A subsequent one-off real Resend API check passed six checks using
ResendEmailSender with a synthetic reset link: API acceptance and email ID,
test-recipient override to the Resend delivery sink, HTML attribute encoding,
and propagation of real invalid-token and invalid-recipient failures as
HttpRequestException. It used the Development sandbox sender and no real user
recipient or password-reset token. API acceptance does not establish real-inbox
delivery or a verified production sending domain; these remain unverified.
These one-off checks are not added to CI. Additional R2 failure scenarios,
hosting/proxy behavior requires deployment acceptance. Data Protection keys
are now persisted in PostgreSQL as described above; production backup/restore
verification remains a separate task.

Sprint 9 local acceptance was subsequently confirmed by the project owner:
PDF/cover/video upload and viewing worked through the browser, and real-inbox
password recovery completed successfully, including old-password and token-replay
rejection. The native screen-reader listening test was deferred by the owner.
These checks do not establish production-domain CORS or deployment behavior.
