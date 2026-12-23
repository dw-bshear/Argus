using Argus.Web.Data;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Data.Common;

namespace Argus.Web.Services;

public sealed class DatabaseConnectionProbe : IDatabaseConnectionProbe
{
    private static readonly (string Table, string[] Permissions)[] Grants =
    [
        ("Roles", ["SELECT"]), ("Users", ["SELECT", "INSERT", "UPDATE"]),
        ("Settings", ["SELECT", "INSERT", "UPDATE"]), ("SyncRuns", ["SELECT", "INSERT", "UPDATE"]),
        ("SolarWindsNodes", ["SELECT", "INSERT", "UPDATE"]), ("Locations", ["SELECT", "INSERT", "UPDATE"]),
        ("NodeLocationAssignments", ["SELECT", "INSERT", "UPDATE", "DELETE"]), ("NodeAnnotations", ["SELECT", "INSERT", "UPDATE"])
    ];

    public async Task<DatabaseConnectionResult> TestAsync(string connectionString, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        try
        {
            var testConnection = new SqlConnectionStringBuilder(connectionString) { Pooling = false, ConnectTimeout = 8 };
            await using var connection = new SqlConnection(testConnection.ConnectionString);
            await connection.OpenAsync(token);
            using (var privilege = new SqlCommand("SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=1 OR IS_ROLEMEMBER('db_owner')=1 OR IS_ROLEMEMBER('db_securityadmin')=1 OR IS_ROLEMEMBER('db_ddladmin')=1 OR HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL')=1 OR HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER')=1 THEN 1 ELSE 0 END", connection) { CommandTimeout = 6 })
                if (Convert.ToInt32(await privilege.ExecuteScalarAsync(token)) == 1)
                    return new(false, "Use a least-privilege Argus runtime identity, not a setup, database-owner or SQL administrator identity.");

            // Build expected metadata without EnsureCreated, migrations, seeding, or any write.
            await using var model = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseSqlServer(connectionString).Options);
            using var quote = new SqlCommandBuilder();
            foreach (var entity in model.Model.GetEntityTypes())
            {
                var table = entity.GetTableName()!;
                var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
                var properties = entity.GetProperties().Where(p => p.GetColumnName(store) is not null).ToArray();
                var columns = properties.Select(p => quote.QuoteIdentifier(p.GetColumnName(store)!));
                using var command = new SqlCommand($"SELECT TOP(0) {string.Join(',', columns)} FROM {quote.QuoteIdentifier(entity.GetSchema() ?? "dbo")}.{quote.QuoteIdentifier(table)}", connection) { CommandTimeout = 6 };
                await using var reader = await command.ExecuteReaderAsync(token);
                var actual = reader.GetColumnSchema();
                for (var i = 0; i < properties.Length; i++)
                {
                    var expected = properties[i];
                    var expectedType = expected.GetColumnType()!.Split('(')[0];
                    if (!string.Equals(expectedType, actual[i].DataTypeName, StringComparison.OrdinalIgnoreCase)
                        || expected.IsNullable != actual[i].AllowDBNull
                        || (expected.GetMaxLength() is { } length && actual[i].ColumnSize < length)
                        || (expected.GetPrecision() is { } precision && actual[i].NumericPrecision != precision)
                        || (expected.GetScale() is { } scale && actual[i].NumericScale != scale))
                        return new(false, "Database schema does not match Argus. Run the approved setup or upgrade separately; this test makes no schema changes.");
                }
            }
            foreach (var (table, permissions) in Grants)
                foreach (var permission in permissions)
                {
                    using var command = new SqlCommand("SELECT HAS_PERMS_BY_NAME(@object,'OBJECT',@permission)", connection) { CommandTimeout = 6 };
                    command.Parameters.AddWithValue("@object", "dbo." + table);
                    command.Parameters.AddWithValue("@permission", permission);
                    if (Convert.ToInt32(await command.ExecuteScalarAsync(token)) != 1)
                        return new(false, "The SQL identity is missing required Argus runtime grants. Ask the database administrator to apply the versioned runtime grants.");
                }
            using (var roles = new SqlCommand("SELECT COUNT(*) FROM dbo.Roles WHERE (Id=1 AND Name=N'View') OR (Id=2 AND Name=N'User') OR (Id=3 AND Name=N'Administrator')", connection) { CommandTimeout = 6 })
                if (Convert.ToInt32(await roles.ExecuteScalarAsync(token)) != 3)
                    return new(false, "The target requires initialized Argus reference roles. Run setup or upgrade separately first.");
            using (var recovery = new SqlCommand("SELECT COUNT(*) FROM dbo.Users WHERE RoleId=3 AND IsActive=1 AND Source=N'Local' AND DirectoryDisabled=0 AND PasswordHash IS NOT NULL", connection) { CommandTimeout = 6 })
                if (Convert.ToInt32(await recovery.ExecuteScalarAsync(token)) == 0)
                    return new(false, "The target requires an existing active local administrator with a password. Initialize it through the approved setup workflow first.");

            return new(true, "Connection, Argus schema, runtime grants and local administrator checks succeeded. No data was changed.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, "SQL connection test timed out. Check server availability, firewall and certificate trust.");
        }
        catch (SqlException error) when (error.Number is 207 or 208)
        {
            return new(false, "The target is missing the required Argus schema. Run setup or upgrade separately; this test does not create tables.");
        }
        catch (SqlException error) when (error.Number == 229)
        {
            return new(false, "The SQL identity is missing required Argus runtime permissions. Ask the database administrator to apply the versioned grants.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new(false, "SQL connection or readiness checks failed. Check server, database, credentials, TLS trust and the matching Argus keyring. No configuration was saved.");
        }
    }
}
