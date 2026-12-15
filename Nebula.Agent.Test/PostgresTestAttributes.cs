namespace Nebula;

internal static class PostgresTestDatabase
{
    private const string Variable = "NEBULA_TEST_POSTGRES_CONNECTION";

    public static string? SkipReason =>
        string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable))
            ? $"Set {Variable} to a disposable PostgreSQL database to run this test."
            : null;

    public static string ConnectionString => Environment.GetEnvironmentVariable(Variable)
        ?? throw new InvalidOperationException($"Missing {Variable}.");
}

internal sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute() => Skip = PostgresTestDatabase.SkipReason;
}

internal sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute() => Skip = PostgresTestDatabase.SkipReason;
}
