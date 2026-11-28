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
| SchoolLibrary.Infrastructure | EF Core/SQL Server, Identity, service implementations, R2 and Resend |
| SchoolLibrary.Application.Tests | DTO validation unit tests |
| SchoolLibrary.Infrastructure.Tests | Service, model/configuration tests with controlled dependencies |
| SchoolLibrary.Api.Tests | API integration and exception-handler tests |

The solution is `SchoolLibrary.slnx`. Auth business logic is in AuthService;
there is no parallel command/handler validation pipeline.

## Prerequisites and branch workflow

- .NET 10 **SDK**, including the ASP.NET Core runtime (`dotnet --info`). There is
  currently no global.json pin; use a supported .NET 10 SDK.
- SQL Server accessible from your development machine, and permission to create
  or update your development database. Windows LocalDB/SQL Express are options
  only if installed and configured locally.
- EF CLI compatible with EF Core 10 (current infrastructure packages: 10.0.10).
- For an actual app startup: R2 bucket credentials and Resend configuration.
  Automated tests do not require those services or a real database.
- Git; Node/npm are required only for the separate frontend.

Develop in `ai`. Begin work with a clean status check and `git pull --ff-only
origin ai`. Preserve unrelated local edits. Make focused commits after checks;
push to `ai` only after explicit approval. Integration uses PRs `ai → dev` and
`dev → master`; do not directly change stable branches as part of AI work.
CI checks do not merge, deploy or modify branches. Branch protection is managed
separately by the repository owner.

## Local setup

Run commands from this repository's root. Keep your existing working SQL
connection string: do not replace a named instance with localhost just because
it appears in an example. Use the server/instance that works in SSMS.

1. Restore packages: `dotnet restore SchoolLibrary.slnx`.
2. Configure API User Secrets (next section), including the exact SQL instance.
3. Prepare the development database with the existing migrations.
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
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<your existing working SQL connection string>" --project SchoolLibrary.Api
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

Development JSON supplies a localhost SQL fallback with Windows integrated
security, localhost CORS/reset URL, and Resend sandbox delivery. That SQL fallback
is not discovery: named instances, LocalDB, Linux or SQL authentication need your
own connection string. In a JSON string, escape backslashes: the server
`.\SQLEXPRESS` is written as `.\\SQLEXPRESS`, and `(localdb)\MSSQLLocalDB` as
`(localdb)\\MSSQLLocalDB`. These are instance examples, not credentials or
instructions to create a new database server.

Base appsettings.json leaves deployment-specific SQL/storage/email settings
empty. [appsettings.Production.example.json](SchoolLibrary.Api/appsettings.Production.example.json)
is a template only, not automatically loaded. Supply production values through
the hosting configuration/secret store. Do not commit a populated settings file.

| Configuration key | Environment variable | Purpose |
| --- | --- | --- |
| ConnectionStrings:DefaultConnection | `ConnectionStrings__DefaultConnection` | Exact SQL Server/database/auth settings; production should encrypt and validate the server certificate |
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

Configure User Secrets first. If needed, install the EF tool (skip installation
if an appropriate version is already available):

```sh
dotnet tool install --global dotnet-ef --version 10.0.10
dotnet ef --version
dotnet ef migrations list --no-connect --project SchoolLibrary.Infrastructure --startup-project SchoolLibrary.Api -- --environment Development
dotnet ef database update --project SchoolLibrary.Infrastructure --startup-project SchoolLibrary.Api -- --environment Development
```

Confirm the target connection points to your intended development database before
updating. Do not drop/recreate an existing database, delete migration history, or
apply commands to production as part of local setup. When authoring a schema
change, inspect its migration before applying it. To check model drift without
updating a database:

```sh
dotnet ef migrations has-pending-model-changes --project SchoolLibrary.Infrastructure --startup-project SchoolLibrary.Api -- --environment Development
```

On app startup IdentitySeeder creates missing Student, Teacher and Admin roles.
It does **not** create users or a default admin password. Registration creates a
Student. A first administrator must be provisioned through an authorized project
setup process; this repository supplies no public bootstrap endpoint or seeded
admin login. Do not invent or share default credentials.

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

Test hosts use isolated in-memory stores/test email senders, so no SQL/R2/Resend
credentials are needed for tests. Their boundaries and commands are documented
in [Application tests](SchoolLibrary.Application.Tests/README.md),
[Infrastructure tests](SchoolLibrary.Infrastructure.Tests/README.md) and
[API tests](SchoolLibrary.Api.Tests/README.md). They do not replace tests of real
SQL constraints, transactions, external-service failures or production hosting.

Infrastructure explicitly references System.Security.Cryptography.Pkcs 9.0.23
to override SqlClient's transitive 9.0.4 (GHSA-2fmv-rv2c-59x7 and
GHSA-846f-f764-76mx). Keep it until the transitive graph resolves a patched
version. Re-run the audit; a previous clean report is not a permanent guarantee.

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
It does not deploy, use live services or apply migrations. Required merge checks
need separate branch protection; tests cannot protect a direct push before that
push happens.

## Troubleshooting and known limits

| Symptom | Check |
| --- | --- |
| `R2 BucketName is required` | Add the actual R2Storage:BucketName to API User Secrets; other R2 credentials do not imply a bucket name |
| SQL network/instance error in IdentitySeeder | Test the exact instance in SSMS, check the SQL service and restore your existing working connection string in User Secrets; do not edit the seeder |
| SQL login/TLS failure | Verify the authentication method and server certificate; integrated Windows auth is not a portable Linux default |
| Missing tables during seeding | Apply existing migrations to the intended development database, then restart |
| OptionsValidationException | Verify environment/key names/overrides; errors name settings without showing values |
| Login appears successful but /me is 401 | Use HTTPS, trust the certificate, check credentials/CORS and browser cookie policy |
| Reset email missing | Check active account, sandbox delivery, token/sender/domain and provider status without sharing reset links |
| HTTP 429 | Wait for the password-recovery window; do not create retry loops |
| R2 PUT fails after URL creation | Check bucket CORS, signed Content-Type, credentials/expiry and file validation |

MustChangePassword restoration on a failed user update preserves the tracked
flag, but does not roll back an already successful Identity password write.
CollectionType sentinel fixes change no schema; their SQL-provider model tests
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
hosting/proxy behavior and persistent data-protection key storage remain
separate checks.
