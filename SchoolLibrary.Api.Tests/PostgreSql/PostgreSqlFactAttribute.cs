using Xunit;

namespace SchoolLibrary.Api.Tests.PostgreSql;

// Local unit/API tests stay usable without Docker. CI always supplies this variable.
public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public PostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SCHOOLLIBRARY_TEST_POSTGRES")))
            Skip = "Set SCHOOLLIBRARY_TEST_POSTGRES to run against an isolated PostgreSQL server.";
    }
}

public sealed class PostgreSqlTheoryAttribute : TheoryAttribute
{
    public PostgreSqlTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SCHOOLLIBRARY_TEST_POSTGRES")))
            Skip = "Set SCHOOLLIBRARY_TEST_POSTGRES to run against an isolated PostgreSQL server.";
    }
}
