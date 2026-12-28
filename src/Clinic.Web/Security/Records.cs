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
    public DateTimeOffset Now => clock.GetUtcNow();
    public DateOnly Today => ClinicTime.Date(Now);

    /// <summary>The patients this person may open now. Everyone else is invisible except in search.</summary>
    public IQueryable<Patient> Visible() => Open(countsEmergency: true);

    /// <summary>As <see cref="Visible"/>, but without emergency access. Work started under emergency access must not outlast it.</summary>
    public Task<bool> IsLastingAsync(Guid patientId, CancellationToken ct) => Open(countsEmergency: false).AnyAsync(p => p.Id == patientId, ct);

    private IQueryable<Patient> Open(bool countsEmergency)
    {
        if (current is not { Stage: SessionStage.Active, Role: Role.Doctor or Role.Nurse }) return InCare();
        var (me, now, care, isNurse) = (current.UserId, Now, InCare().Select(p => p.Id), current.Role is Role.Nurse);
        var (dayStart, soon) = (ClinicTime.StartOf(Today), Today.AddDays(current.Settings.FollowUpDaysAhead));
        return db.Patients.Where(p => care.Contains(p.Id)
            || (countsEmergency && db.EmergencyAccess.Any(e => e.PatientId == p.Id && e.UserId == me && e.ExpiresAt > now))
            // An unsigned note is an open task: its author must be able to come back and sign it.
            || db.Notes.Any(n => n.PatientId == p.Id && n.AuthorId == me && n.SignedAt == null && n.KeepsRecordOpen)
            // So is a lab order: for the doctor who must review it, and for the nurses who collect it and enter its results.
            || (!isNurse && db.LabOrders.Any(o => o.PatientId == p.Id && o.ReviewerId == me
                && (o.Status == LabStatus.Ordered || o.Status == LabStatus.Collected || o.Status == LabStatus.Resulted)))
            || (isNurse && db.LabOrders.Any(o => o.PatientId == p.Id && (o.Status == LabStatus.Ordered || o.Status == LabStatus.Collected)
                && db.StaffSites.Any(s => s.UserId == me && s.SiteId == o.SiteId)))
            // Until the end of the day, so that a slip can be put right and a reviewed result can be released.
            || db.LabOrders.Any(o => o.PatientId == p.Id && o.Steps.Any(s => s.By == me && s.At >= dayStart && s.KeepsRecordOpen)
                && (!isNurse || db.StaffSites.Any(s => s.UserId == me && s.SiteId == o.SiteId)))
            // Closing someone else's follow-up gives nothing. A nurse who has left the site has handed its follow-ups over.
            || db.FollowUps.Any(f => f.PatientId == p.Id && f.ResponsibleId == me
                && ((f.Status == FollowUpStatus.Open && f.DueOn <= soon) || (f.ClosedBy == me && f.ClosedAt >= dayStart))
                && (!isNurse || db.StaffSites.Any(s => s.UserId == me && s.SiteId == f.SiteId))));
    }

    /// <summary>As <see cref="Visible"/>, but without emergency access or open tasks.</summary>
    public IQueryable<Patient> InCare()
    {
        var (me, today) = (current.UserId, Today);
        var (dayStart, dayEnd) = (ClinicTime.StartOf(today), ClinicTime.StartOf(today.AddDays(1)));
        var all = db.Patients.AsQueryable();
        return (current.Stage, current.Role) switch
        {
            // These roles have no permission to any clinical endpoint.
            (SessionStage.Active, Role.Admin or Role.Receptionist or Role.Billing) => all,
            (SessionStage.Active, Role.Doctor) => CaredForBy(me, Bookings()),
            (SessionStage.Active, Role.Nurse) => all.Where(p =>
                Bookings().Any(a => a.PatientId == p.Id && a.Start >= dayStart && a.Start < dayEnd
                    && db.StaffSites.Any(s => s.UserId == me && s.SiteId == a.SiteId))),
            _ => all.Where(_ => false),
        };
    }

    /// <summary>A cancelled booking gives no access.</summary>
    private IQueryable<Appointment> Bookings() => db.Appointments.Where(a => a.Status != AppointmentStatus.Cancelled);

    private IQueryable<Patient> CaredForBy(Guid? doctorId, IQueryable<Appointment> bookings)
    {
        var today = Today;
        var (earliest, latest) = (Now.AddDays(-current.Settings.BookingDaysAfter), Now.AddDays(current.Settings.BookingDaysBefore));
        return db.Patients.Where(p =>
            db.CareAssignments.Any(a => a.PatientId == p.Id && a.DoctorId == doctorId && a.From <= today && (a.To == null || a.To >= today))
            || bookings.Any(a => a.PatientId == p.Id && a.ClinicianId == doctorId && a.End >= earliest && a.Start <= latest));
    }

    /// <summary>As <see cref="InCare"/>, for one patient and another doctor.</summary>
    public Task<bool> IsInCareOfAsync(Guid doctorId, Guid patientId, CancellationToken ct) => CaredForBy(doctorId, Bookings()).AnyAsync(p => p.Id == patientId, ct);

    /// <summary>Whether this clinician may choose a time for the patient. A booking gives access, so one they made for themselves is not
    /// a reason to make the next one. Otherwise access could be renewed for ever without anyone else.</summary>
    public Task<bool> MayBookAsync(Guid patientId, CancellationToken ct)
    {
        var (me, today) = (current.UserId, Today);
        var (dayStart, dayEnd) = (ClinicTime.StartOf(today), ClinicTime.StartOf(today.AddDays(1)));
        var byOthers = Bookings().Where(a => a.SlotSetBy != me);
        return current.Role switch
        {
            Role.Doctor => CaredForBy(me, byOthers).AnyAsync(p => p.Id == patientId, ct),
            Role.Nurse => byOthers.AnyAsync(a => a.PatientId == patientId && a.Start >= dayStart && a.Start < dayEnd && db.StaffSites.Any(s => s.UserId == me && s.SiteId == a.SiteId), ct),
            _ => Task.FromResult(true),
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
            await RefusedAsync(patientId, part, ct);
            return null;
        }
        db.Audit(AuditActions.Viewed, part, patientId, patientId);
        await db.SaveChangesAsync(ct);
        return patient;
    }

    /// <summary>Loads a patient to change something. Saving logs the change.</summary>
    /// <param name="isLocked">Nobody else can change this patient until <see cref="ClinicDb.SaveAndCommitAsync"/>.</param>
    public async Task<Patient?> ForChangeAsync(Guid patientId, CancellationToken ct, bool isLocked = false)
    {
        if (isLocked) await db.LockPatientAsync(patientId, ct);
        var patient = await Visible().Include(p => p.Allergies).SingleOrDefaultAsync(p => p.Id == patientId, ct);
        if (patient is null) await RefusedAsync(patientId, "Change", ct);
        return patient;
    }

    /// <summary>Logs that someone asked for a record they may not open.</summary>
    public Task RefusedAsync(Guid patientId, string part, CancellationToken ct)
    {
        db.Audit(AuditActions.RecordRefused, part, patientId: patientId);
        return db.SaveAndCommitAsync(ct);
    }
}
