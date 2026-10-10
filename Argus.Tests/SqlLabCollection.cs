namespace Argus.Tests;
[CollectionDefinition("SQLLab", DisableParallelization = true)]
public sealed class SqlLabCollection { }

public sealed class SqlLabFactAttribute : FactAttribute
{
    public SqlLabFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ARGUS_SQL_TEST_CONFIG") is null)
            Skip = "Set ARGUS_SQL_TEST_CONFIG to a protected dedicated SQL lab connection file.";
    }
}
