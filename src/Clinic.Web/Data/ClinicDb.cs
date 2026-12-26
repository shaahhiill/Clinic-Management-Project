using System.Text.RegularExpressions;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

public sealed partial class ClinicDb(DbContextOptions<ClinicDb> options, CurrentUser current, TimeProvider clock)
    : IdentityUserContext<User, Guid>(options)
{
    /// <summary>Changes on every sign-in and says nothing useful about the record.</summary>
    private static readonly HashSet<string> NotAudited =
        ["AccessFailedCount", "LockoutEnd", "ConcurrencyStamp", "SecurityStamp"];

    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    /// <summary>Adds an audit event. It is saved in the same transaction as any pending change.</summary>
    public void Audit(string action, string? recordType = null, Guid? recordId = null, Guid? patientId = null,
        string[]? fields = null, Guid? userId = null, Role? role = null) =>
        AuditEvents.Add(new AuditEvent
        {
            At = clock.GetUtcNow(),
            UserId = userId ?? current.UserId,
            Role = role ?? current.Role,
            SessionId = current.SessionId,
            Action = action,
            RecordType = recordType,
            RecordId = recordId,
            PatientId = patientId,
            Fields = fields ?? [],
        });

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        AuditChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AuditChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private void AuditChanges()
    {
        foreach (var entry in ChangeTracker.Entries<IAudited>().ToList())
        {
            var action = entry.State switch
            {
                EntityState.Added => AuditActions.Created,
                EntityState.Modified => AuditActions.Updated,
                EntityState.Deleted => AuditActions.Deleted,
                _ => null,
            };
            if (action is null) continue;

            string[] fields = entry.State is EntityState.Modified
                ? [.. entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).Where(n => !NotAudited.Contains(n))]
                : [];
            if (entry.State is EntityState.Modified && fields.Length == 0) continue;

            Audit(action, entry.Metadata.ClrType.Name, entry.Entity.Id,
                (entry.Entity as IPatientOwned)?.PatientId, fields);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<User>().Property(x => x.DisplayName).HasMaxLength(120);

        builder.Entity<UserSession>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<AuditEvent>(e =>
        {
            // No foreign keys: the log must outlive and never block the records it describes.
            e.Property(x => x.Action).HasMaxLength(60);
            e.Property(x => x.RecordType).HasMaxLength(60);
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.PatientId, x.At });
            e.HasIndex(x => new { x.UserId, x.At });
        });

        UseSnakeCase(builder);
    }

    private static void UseSnakeCase(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            // "user" is a reserved word in PostgreSQL.
            entity.SetTableName(entity.ClrType == typeof(User) ? "app_user" : Snake(entity.ClrType.Name.Split('`')[0]));
            foreach (var p in entity.GetProperties()) p.SetColumnName(Snake(p.Name));
            foreach (var k in entity.GetKeys()) k.SetName(Snake(k.GetName()!));
            foreach (var f in entity.GetForeignKeys()) f.SetConstraintName(Snake(f.GetConstraintName()!));
            foreach (var i in entity.GetIndexes()) i.SetDatabaseName(Snake(i.GetDatabaseName()!));
        }
    }

    private static string Snake(string name) => WordStart().Replace(name, "$1_$2").Replace("__", "_").ToLowerInvariant();

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex WordStart();
}
