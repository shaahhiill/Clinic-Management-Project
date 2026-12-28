using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Messages;
using Clinic.Domain.Referrals;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Administration;

public enum AttentionKind { EmergencyAccess, NeedsDoctor, ClinicianAway, LockedOut, NoSite, NoShifts, NotSignedIn, FailedMessages }

/// <param name="Link">The page where it can be put right.</param>
public sealed record AttentionItem(AttentionKind Kind, string Title, string Detail, string Link);

public sealed record UnsignedNote(Guid ConsultationId, string Patient, string ClinicId, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt);

/// <summary>What is waiting for someone to act, for the home page. Lists that already have an address of their own are read from there.</summary>
public static class AttentionEndpoints
{
    /// <summary>How far ahead the rota and bookings are checked.</summary>
    private const int DaysAhead = 14;

    public static void MapAttention(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/attention", ForAdministrator).WithTags("Administration").Requires(Permission.UsersManage);
        app.MapGet("/api/notes/unsigned", Unsigned).WithTags("Consultations").Requires(Permission.NotesRead);
    }

    private static async Task<Ok<List<UnsignedNote>>> Unsigned(ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var found = await (from n in db.Notes
                           where n.AuthorId == current.UserId && n.SignedAt == null
                           join c in db.Consultations on n.ConsultationId equals c.Id
                           join p in records.Visible() on n.PatientId equals p.Id
                           orderby c.StartedAt
                           select new { c.Id, PatientId = p.Id, c.StartedAt, n.UpdatedAt, p.LastName, p.FirstName, p.ClinicNumber }).Take(50).ToListAsync(ct);
        db.AuditViews("Unsigned notes", found.Select(x => x.PatientId));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(found.Select(x => new UnsignedNote(x.Id, $"{x.LastName}, {x.FirstName}", $"C-{x.ClinicNumber:D6}", x.StartedAt, x.UpdatedAt)).ToList());
    }

    private static async Task<Ok<List<AttentionItem>>> ForAdministrator(ClinicDb db, Records records, CancellationToken ct)
    {
        var (now, today) = (records.Now, records.Today);
        var items = new List<AttentionItem>();

        var emergencies = await db.EmergencyAccess.CountAsync(e => e.ReviewedAt == null, ct);
        if (emergencies > 0) items.Add(new(AttentionKind.EmergencyAccess, $"{Count(emergencies, "use", "uses")} of emergency access to review", "Someone opened a record outside their care team.", "/emergency-access"));

        // Work promised by someone who has left, or by a nurse who no longer works at the site, for a patient with no doctor to notice. Says nothing about what the work is, which is clinical.
        var left = db.Users.Where(u => !u.IsActive).Select(u => u.Id);
        var orphans = await db.Patients.Where(p => p.IsActive
                && !db.CareAssignments.Any(a => a.PatientId == p.Id && a.Role == CareRole.Assigned && a.To == null && !left.Contains(a.DoctorId))
                && (db.LabOrders.Any(o => o.PatientId == p.Id && left.Contains(o.ReviewerId) && (o.Status == LabStatus.Ordered || o.Status == LabStatus.Collected || o.Status == LabStatus.Resulted))
                    || db.FollowUps.Any(f => f.PatientId == p.Id && f.Status == FollowUpStatus.Open && (left.Contains(f.ResponsibleId)
                        || db.Users.Any(u => u.Id == f.ResponsibleId && u.Role == Role.Nurse && !u.Sites.Any(s => s.SiteId == f.SiteId))))))
            .OrderBy(p => p.ClinicNumber).Take(20).Select(p => new { p.Id, p.LastName, p.FirstName, p.ClinicNumber }).ToListAsync(ct);
        foreach (var p in orphans)
        {
            db.Audit(AuditActions.Viewed, "Home page", p.Id, p.Id);
            items.Add(new(AttentionKind.NeedsDoctor, $"{p.LastName}, {p.FirstName} (C-{p.ClinicNumber:D6}) needs an assigned doctor", "Work is waiting for someone who has left. Assign a doctor now.", $"/patients/{p.Id}"));
        }
        await db.SaveChangesAsync(ct);

        var until = now.AddDays(DaysAhead);
        var ahead = await db.Appointments.Where(a => a.Status == AppointmentStatus.Scheduled && a.Start >= now && a.Start < until)
            .Join(db.Users, a => a.ClinicianId, u => u.Id, (a, u) => new { a.Start, a.ClinicianId, u.DisplayName, u.IsActive }).ToListAsync(ct);
        var absences = await db.Absences.AsNoTracking().Where(a => a.To >= today).ToListAsync(ct);
        foreach (var g in ahead.Where(a => !a.IsActive || absences.Any(x => x.UserId == a.ClinicianId && x.From <= Domain.ClinicTime.Date(a.Start) && Domain.ClinicTime.Date(a.Start) <= x.To))
                     .GroupBy(a => a.DisplayName).OrderBy(g => g.Key))
            items.Add(new(AttentionKind.ClinicianAway, $"{Count(g.Count(), "booking", "bookings")} with {g.Key} to move", "They are away or have left. Reception can move these in the calendar.", "/appointments"));

        var staff = await db.Users.Where(u => u.IsActive && u.Role != Role.Patient).OrderBy(u => u.DisplayName)
            .Select(u => new { u.Id, u.DisplayName, u.Role, u.LockoutEnd, u.CodeLockedUntil, HasPassword = u.PasswordHash != null, HasSite = u.Sites.Any() }).ToListAsync(ct);
        var last = today.AddDays(DaysAhead);
        var working = await db.Shifts.Where(s => s.Date >= today && s.Date <= last).Select(s => s.UserId).Distinct().ToListAsync(ct);
        foreach (var u in staff)
        {
            if (u.LockoutEnd > now || u.CodeLockedUntil > now) items.Add(new(AttentionKind.LockedOut, $"{u.DisplayName} is locked out", "Too many wrong passwords or codes. It ends by itself, and they can still use a computer they have signed in on before. If it was not them, look at the audit log.", "/audit"));
            if (!u.HasPassword) items.Add(new(AttentionKind.NotSignedIn, $"{u.DisplayName} has not accepted their invitation", "The link lasts one hour. Send another from the staff page.", "/staff"));
            else if (!u.HasSite && u.Role is not Role.Admin) items.Add(new(AttentionKind.NoSite, $"{u.DisplayName} has no site", "They can see almost nothing until they are given one.", "/staff"));
            else if (u.Role is Role.Doctor or Role.Nurse && !working.Contains(u.Id)) items.Add(new(AttentionKind.NoShifts, $"{u.DisplayName} has no shifts in the next {DaysAhead} days", "Nobody can be booked with them.", "/rota"));
        }

        var since = now.AddDays(-7);
        var failed = await db.Messages.CountAsync(m => m.Status == MessageStatus.Failed && m.FinishedAt >= since, ct);
        if (failed > 0) items.Add(new(AttentionKind.FailedMessages, $"{Count(failed, "message", "messages")} to patients failed this week", "If there are many, check the mail server.", "/messages?view=failed"));
        return TypedResults.Ok(items.OrderBy(i => i.Kind).ToList());
    }

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
