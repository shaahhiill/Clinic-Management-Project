using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Security;

/// <summary>The only way to reach patient data. It applies "Who can open a patient record" in Docs/Rules.md and logs
/// every view. Permissions decide what a role may do. This decides to whom.</summary>
public sealed class Records(ClinicDb db, CurrentUser current, TimeProvider clock)
{
    /// <summary>A booking opens the record this long before the visit, and keeps it open this long after. Proposed values: see Docs/Rules.md.</summary>
    private static readonly (TimeSpan Before, TimeSpan After) Booked = (TimeSpan.FromDays(7), TimeSpan.FromDays(30));

    public DateTimeOffset Now => clock.GetUtcNow();
    public DateOnly Today => ClinicTime.Date(Now);

    /// <summary>The patients this person may open now. Everyone else is invisible except in search.</summary>
    public IQueryable<Patient> Visible()
    {
        if (current is not { Stage: SessionStage.Active, Role: Role.Doctor or Role.Nurse }) return InCare();
        var (me, now, care, isNurse) = (current.UserId, Now, InCare().Select(p => p.Id), current.Role is Role.Nurse);
        var (dayStart, soon) = (ClinicTime.StartOf(Today), Today.AddDays(FollowUp.DaysAhead));
        return db.Patients.Where(p => care.Contains(p.Id)
            || db.EmergencyAccess.Any(e => e.PatientId == p.Id && e.UserId == me && e.ExpiresAt > now)
            // An unsigned note is an open task: its author must be able to come back and sign it.
            || db.Notes.Any(n => n.PatientId == p.Id && n.AuthorId == me && n.SignedAt == null)
            // So is a lab order: for the doctor who must review it, and for the nurses who collect it and enter its results.
            || db.LabOrders.Any(o => o.PatientId == p.Id && o.ReviewerId == me
                && (o.Status == LabStatus.Ordered || o.Status == LabStatus.Collected || o.Status == LabStatus.Resulted))
            || (isNurse && db.LabOrders.Any(o => o.PatientId == p.Id && (o.Status == LabStatus.Ordered || o.Status == LabStatus.Collected)
                && db.StaffSites.Any(s => s.UserId == me && s.SiteId == o.SiteId)))
            // Until the end of the day, so that a slip can be put right and a reviewed result can be released.
            || db.LabOrders.Any(o => o.PatientId == p.Id && o.Steps.Any(s => s.By == me && s.At >= dayStart))
            || db.FollowUps.Any(f => f.PatientId == p.Id
                && ((f.ResponsibleId == me && f.Status == FollowUpStatus.Open && f.DueOn <= soon) || (f.ClosedBy == me && f.ClosedAt >= dayStart))));
    }

    /// <summary>As <see cref="Visible"/>, but without emergency access or open tasks.</summary>
    public IQueryable<Patient> InCare()
    {
        var (me, today) = (current.UserId, Today);
        var (dayStart, dayEnd) = (ClinicTime.StartOf(today), ClinicTime.StartOf(today.AddDays(1)));
        var (earliest, latest) = (Now - Booked.After, Now + Booked.Before);
        // A cancelled booking gives no access.
        var bookings = db.Appointments.Where(a => a.Status != AppointmentStatus.Cancelled);
        var all = db.Patients.AsQueryable();
        return (current.Stage, current.Role) switch
        {
            // These roles have no permission to any clinical endpoint.
            (SessionStage.Active, Role.Admin or Role.Receptionist or Role.Billing) => all,
            (SessionStage.Active, Role.Doctor) => all.Where(p =>
                db.CareAssignments.Any(a => a.PatientId == p.Id && a.DoctorId == me && a.From <= today && (a.To == null || a.To >= today))
                || bookings.Any(a => a.PatientId == p.Id && a.ClinicianId == me && a.End >= earliest && a.Start <= latest)),
            (SessionStage.Active, Role.Nurse) => all.Where(p =>
                bookings.Any(a => a.PatientId == p.Id && a.Start >= dayStart && a.Start < dayEnd
                    && db.StaffSites.Any(s => s.UserId == me && s.SiteId == a.SiteId))),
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
