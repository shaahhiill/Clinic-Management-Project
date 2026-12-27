using System.Data.Common;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Clinic.Web.Security;

/// <summary>The only way the patient portal reads records. It signs in to the database as a user who can only read, and only what belongs
/// to the patient of the current session. The database works out who that is, so a mistake here cannot show someone else's record.</summary>
public sealed class PortalDb(IConfiguration config, CurrentUser current, TimeProvider clock) : IAsyncDisposable
{
    private readonly ClinicDb _db = new(
        new DbContextOptionsBuilder<ClinicDb>()
            .UseNpgsql(new NpgsqlConnectionStringBuilder(config.GetConnectionString("Portal")) { Options = "-c default_transaction_read_only=on" }.ConnectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddInterceptors(new TellSession(current)).Options, current, clock);

    public IQueryable<T> Mine<T>() where T : class => _db.Set<T>();

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    /// <summary>Says which session is asking, each time a connection is taken from the pool. The pool clears it again.</summary>
    private sealed class TellSession(CurrentUser current) : DbConnectionInterceptor
    {
        public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT set_config('clinic.session', $1, false)";
            command.Parameters.Add(new NpgsqlParameter { Value = current.SessionId?.ToString() ?? "" });
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
            throw new NotSupportedException("The portal reads only with asynchronous queries.");
    }
}
