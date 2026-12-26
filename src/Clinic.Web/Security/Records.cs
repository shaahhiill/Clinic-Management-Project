using Clinic.Domain.Access;
using Clinic.Domain.Patients;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Security;

/// <summary>The only way to reach patient data. It applies "Who can open a patient record" in Docs/Rules.md and logs
/// every view. Permissions decide what a role may do. This decides to whom.</summary>
public sealed class Records(ClinicDb db, CurrentUser current, TimeProvider clock)
{
    private static readonly TimeZoneInfo Clinic = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public DateTimeOffset Now => clock.GetUtcNow();
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Clinic).DateTime);

    /// <summary>The patients this person may open now. Everyone else is invisible except in search.</summary>
    public IQueryable<Patient> Visible()
    {
        var (me, now, today) = (current.UserId, Now, Today);
        var all = db.Patients.AsQueryable();
        return (current.Stage, current.Role) switch
        {
            // These roles have no permission to any clinical endpoint.
            (SessionStage.Active, Role.Admin or Role.Receptionist or Role.Billing) => all,
            (SessionStage.Active, Role.Doctor) => all.Where(p =>
                db.CareAssignments.Any(a => a.PatientId == p.Id && a.DoctorId == me && a.From <= today && (a.To == null || a.To >= today))
                || db.EmergencyAccess.Any(e => e.PatientId == p.Id && e.UserId == me && e.ExpiresAt > now)),
            (SessionStage.Active, Role.Nurse) => all.Where(p =>
                db.EmergencyAccess.Any(e => e.PatientId == p.Id && e.UserId == me && e.ExpiresAt > now)),
            _ => all.Where(_ => false),
        };
    }

    /// <summary>Opens part of a record for reading. The view is logged before anything is returned, so if the log
    /// cannot be written nothing is shown. Null means the record does not exist or is not theirs to see.</summary>
    public async Task<Patient?> OpenAsync(Guid patientId, string part, CancellationToken ct)
    {
        var patient = await Visible().AsNoTracking().Include(p => p.Allergies.Where(a => a.EndedAt == null))
            .SingleOrDefaultAsync(p => p.Id == patientId, ct);
        if (patient is null)
        {
            db.Audit(AuditActions.RecordRefused, part, patientId: patientId);
            await db.SaveChangesAsync(ct);
            return null;
        }
        db.Audit(AuditActions.Viewed, part, patientId, patientId);
        await db.SaveChangesAsync(ct);
        return patient;
    }

    /// <summary>Loads a patient to change something. Saving logs the change.</summary>
    public Task<Patient?> ForChangeAsync(Guid patientId, CancellationToken ct) =>
        Visible().Include(p => p.Allergies).SingleOrDefaultAsync(p => p.Id == patientId, ct);
}
