using Npgsql;

namespace Clinic.Web.Data;

/// <summary>Makes the two limited database users of a hosted database, with the names and passwords in their connection strings.
/// Running it again sets the passwords again. On a development machine scripts/setup.ps1 does this.</summary>
public static class DatabaseUsers
{
    public static async Task CreateAsync(IConfiguration config)
    {
        await using var connection = new NpgsqlConnection(config.GetConnectionString("Owner"));
        await connection.OpenAsync();
        foreach (var name in new[] { "App", "Portal" })
        {
            var user = new NpgsqlConnectionStringBuilder(config.GetConnectionString(name));
            // These commands take no parameters, so the database itself puts the values in quotes.
            await using var quote = new NpgsqlCommand(
                "SELECT format(CASE WHEN EXISTS (SELECT 1 FROM pg_roles WHERE rolname = $1) THEN 'ALTER' ELSE 'CREATE' END || ' ROLE %I LOGIN PASSWORD %L', $1, $2)", connection)
            {
                Parameters = { new() { Value = user.Username! }, new() { Value = user.Password! } },
            };
            await using var create = new NpgsqlCommand((string)(await quote.ExecuteScalarAsync())!, connection);
            await create.ExecuteNonQueryAsync();
        }
    }
}
