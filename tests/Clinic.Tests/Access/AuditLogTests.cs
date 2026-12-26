using Clinic.Domain.Access;
using Clinic.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Access;

public sealed class AuditLogTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private async Task<PostgresException> RefusedAsync(string user, string sql)
    {
        await using var connection = new NpgsqlConnection(app.Connection(user));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("App", "UPDATE audit_event SET action = 'x'")]
    [InlineData("App", "DELETE FROM audit_event")]
    [InlineData("App", "TRUNCATE audit_event")]
    [InlineData("Owner", "UPDATE audit_event SET action = 'x'")]
    [InlineData("Owner", "DELETE FROM audit_event")]
    [InlineData("Owner", "TRUNCATE audit_event")]
    public async Task Cannot_be_changed_even_with_direct_sql(string user, string sql)
    {
        await app.AddUserAsync(Role.Nurse); // Leaves at least one event to attack.
        var error = await RefusedAsync(user, sql);
        Assert.Contains(error.SqlState, new[] { PostgresErrorCodes.InsufficientPrivilege, PostgresErrorCodes.RaiseException });
    }

    [Fact]
    public async Task Patient_database_user_cannot_read_staff_tables() =>
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await RefusedAsync("Portal", "SELECT * FROM app_user")).SqlState);

    [Fact]
    public async Task Records_field_names_but_not_values()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await app.AddUserAsync(Role.Nurse);
        await app.WithDbAsync(async db =>
        {
            (await db.Users.SingleAsync(x => x.Id == user.Id, ct)).DisplayName = "Changed Name";
            await db.SaveChangesAsync(ct);
        });

        var entry = await app.QueryAsync(db => db.AuditEvents.SingleAsync(
            x => x.RecordId == user.Id && x.Action == AuditActions.Updated, ct));
        Assert.Equal(["DisplayName"], entry.Fields);
    }
}
