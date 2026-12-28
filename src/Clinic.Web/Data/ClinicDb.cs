using System.Text.RegularExpressions;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Labs;
using Clinic.Domain.Medicines;
using Clinic.Domain.Messages;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Domain.Stock;
using Clinic.Domain.Visits;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Clinic.Web.Data;

public sealed partial class ClinicDb(DbContextOptions<ClinicDb> options, CurrentUser current, TimeProvider clock)
    : IdentityUserContext<User, Guid>(options)
{
    /// <summary>Changes on every sign-in and says nothing useful about the record.</summary>
    private static readonly HashSet<string> NotAudited =
        ["AccessFailedCount", "LockoutEnd", "ConcurrencyStamp", "SecurityStamp", "CodeFailedCount", "CodeLockedUntil", "LinkHash", "LinkSentAt"];

    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<KnownDevice> KnownDevices => Set<KnownDevice>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Settings> Settings => Set<Settings>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<StaffSite> StaffSites => Set<StaffSite>();
    public DbSet<RotaShift> Shifts => Set<RotaShift>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<MedicalHistoryEntry> MedicalHistory => Set<MedicalHistoryEntry>();
    public DbSet<PatientDocument> Documents => Set<PatientDocument>();
    public DbSet<CareAssignment> CareAssignments => Set<CareAssignment>();
    public DbSet<PatientAccount> PatientAccounts => Set<PatientAccount>();
    public DbSet<EmergencyAccess> EmergencyAccess => Set<EmergencyAccess>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<Consultation> Consultations => Set<Consultation>();
    public DbSet<ClinicalNote> Notes => Set<ClinicalNote>();
    public DbSet<Diagnosis> Diagnoses => Set<Diagnosis>();
    public DbSet<VitalSet> Vitals => Set<VitalSet>();
    public DbSet<Medication> Medications => Set<Medication>();
    public DbSet<Prescription> Prescriptions => Set<Prescription>();
    public DbSet<LabTest> LabTests => Set<LabTest>();
    public DbSet<LabOrder> LabOrders => Set<LabOrder>();
    public DbSet<Referral> Referrals => Set<Referral>();
    public DbSet<FollowUp> FollowUps => Set<FollowUp>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<StockItem> StockItems => Set<StockItem>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<NoCharge> NoCharges => Set<NoCharge>();
    public DbSet<StaffAbsence> Absences => Set<StaffAbsence>();

    /// <summary>Saving fails with a conflict if the record has changed since the version the user was editing.</summary>
    public void Expect(IVersioned record, uint version) => Entry(record).Property(nameof(IVersioned.Version)).OriginalValue = version;

    /// <summary>Starts a transaction in which nobody else can change this patient, or anything else saved under the same lock.
    /// For decisions that depend on several rows, such as allergies and current medicines. End with <see cref="SaveAndCommitAsync"/>.</summary>
    public async Task LockPatientAsync(Guid id, CancellationToken ct)
    {
        await Database.BeginTransactionAsync(ct);
        await Database.ExecuteSqlAsync($"SELECT 1 FROM patient WHERE id = {id} FOR UPDATE", ct);
    }

    /// <summary>As <see cref="LockPatientAsync"/>, for the notes and diagnoses of one visit.</summary>
    public async Task LockConsultationAsync(Guid id, CancellationToken ct)
    {
        await Database.BeginTransactionAsync(ct);
        await Database.ExecuteSqlAsync($"SELECT 1 FROM consultation WHERE id = {id} FOR UPDATE", ct);
    }

    public async Task SaveAndCommitAsync(CancellationToken ct)
    {
        await SaveChangesAsync(ct);
        if (Database.CurrentTransaction is not null) await Database.CommitTransactionAsync(ct);
    }

    /// <summary>For lists that show several patients at once. Save before showing the list.</summary>
    public void AuditViews(string part, IEnumerable<Guid> patients)
    {
        foreach (var id in patients.Distinct()) Audit(AuditActions.Viewed, part, id, id);
    }

    /// <summary>Adds an audit event. It is saved in the same transaction as any pending change.</summary>
    public void Audit(string action, string? recordType = null, Guid? recordId = null, Guid? patientId = null,
        string[]? fields = null, Guid? userId = null, Role? role = null, Guid? subject = null) =>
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
            SubjectUserId = subject,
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
                ? [.. entry.Properties.Where(p => p.IsModified && !IsFalseAlarm(entry, p)).Select(p => p.Metadata.Name).Where(n => !NotAudited.Contains(n))]
                : [];
            if (entry.State is EntityState.Modified && fields.Length == 0) continue;

            // Who gained or lost access is the point of these records, so the log says it even after the record is gone.
            var (record, subject) = entry.Entity switch
            {
                CareAssignment care => (care.Id, care.DoctorId),
                StaffSite link => (link.SiteId, link.UserId),
                Appointment visit when entry.State is EntityState.Added || entry.Property(nameof(Appointment.ClinicianId)).IsModified => (visit.Id, visit.ClinicianId),
                var other => (other.Id, (Guid?)null),
            };
            Audit(action, entry.Metadata.ClrType.Name, record, (entry.Entity as IPatientOwned)?.PatientId, fields, subject: subject);
            if (entry.Entity is Appointment && entry.State is EntityState.Modified
                && entry.Property(nameof(Appointment.ClinicianId)) is { IsModified: true, OriginalValue: Guid before } && before != subject)
                Audit(action, nameof(Appointment), record, ((IPatientOwned)entry.Entity).PatientId, ["ClinicianId"], subject: before);
        }
    }

    /// <summary>ASP.NET Core Identity marks every column of a user as changed on each save.</summary>
    private static bool IsFalseAlarm(EntityEntry entry, PropertyEntry property) =>
        entry.Entity is User && Equals(property.OriginalValue, property.CurrentValue);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        // Money, unless a column says otherwise.
        configurationBuilder.Properties<decimal>().HavePrecision(12, 2);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<User>(e =>
        {
            e.Property(x => x.DisplayName).HasMaxLength(120);
            e.Property(x => x.JobTitle).HasMaxLength(100);
            e.Property(x => x.Specialty).HasMaxLength(100);
            e.Property(x => x.RegistrationNumber).HasMaxLength(30);
            // Identity does not enforce this in the database by itself.
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
        });

        builder.Entity<UserSession>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<KnownDevice>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.TokenHash }).IsUnique();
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

        OrganisationModel.Configure(builder);
        PatientModel.Configure(builder);
        VisitModel.Configure(builder);
        MedicineModel.Configure(builder);
        BillingModel.Configure(builder);
        LabModel.Configure(builder);
        FollowUpModel.Configure(builder);
        StockModel.Configure(builder);

        foreach (var entity in builder.Model.GetEntityTypes().Where(e => e.ClrType.IsAssignableTo(typeof(IVersioned))).ToList())
            builder.Entity(entity.ClrType).Property(nameof(IVersioned.Version)).IsRowVersion();
        UseSnakeCase(builder);
    }

    private static void UseSnakeCase(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            // "user" is a reserved word in PostgreSQL.
            entity.SetTableName(entity.ClrType == typeof(User) ? "app_user" : Snake(entity.ClrType.Name.Split('`')[0]));
            foreach (var p in entity.GetProperties())
                // PostgreSQL keeps a version of every row in the hidden column "xmin".
                p.SetColumnName(p.IsConcurrencyToken && p.ClrType == typeof(uint) ? "xmin" : Snake(p.Name));
            foreach (var k in entity.GetKeys()) k.SetName(Snake(k.GetName()!));
            foreach (var f in entity.GetForeignKeys()) f.SetConstraintName(Snake(f.GetConstraintName()!));
            foreach (var i in entity.GetIndexes()) i.SetDatabaseName(Snake(i.GetDatabaseName()!));
        }
    }

    private static string Snake(string name) => WordStart().Replace(name, "$1_$2").Replace("__", "_").ToLowerInvariant();

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex WordStart();
}
