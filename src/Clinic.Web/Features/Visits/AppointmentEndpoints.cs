using System.ComponentModel.DataAnnotations;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Features.Organisation;
using Clinic.Web.Features.Patients;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Visits;

/// <summary>Who, when and where. It never includes why, because everyone at the site can see the calendar.</summary>
/// <param name="IsClinicianAway">An absence was added after booking, so this needs moving.</param>
public sealed record AppointmentItem(
    Guid Id, Guid PatientId, string Patient, DateOnly DateOfBirth, string ClinicId, Guid ClinicianId, string Clinician, Guid? RoomId,
    DateOnly Date, TimeOnly Start, TimeOnly End, AppointmentType Type, AppointmentStatus Status, DateTimeOffset? ArrivedAt,
    bool CanOpen, bool IsClinicianAway, Guid? ConsultationId);

public sealed record StatusChangeItem(AppointmentStatus To, string By, DateTimeOffset At, string? Reason);

/// <param name="Reason">Left out for people who may not open the record.</param>
public sealed record AppointmentDetails(
    AppointmentItem Appointment, Guid SiteId, string? Reason, string? OutsideRotaReason, IReadOnlyList<StatusChangeItem> Changes, uint Version);

public sealed record SlotRequest(
    Guid ClinicianId, Guid? RoomId, DateOnly Date, TimeOnly Start,
    [property: Range(5, 240, ErrorMessage = "Choose between 5 minutes and 4 hours.")] int Minutes,
    [property: MaxLength(200)] string? OutsideRotaReason);

public sealed record BookingRequest(
    Guid PatientId, Guid SiteId, SlotRequest Slot, AppointmentType Type, [property: MaxLength(200)] string? Reason);

public sealed record RescheduleRequest(SlotRequest Slot, uint Version);

public sealed record FreeClinician(Guid ClinicianId, string Clinician, string? Specialty, IReadOnlyList<TimeOnly> Times);

public static class AppointmentEndpoints
{
    public static void MapAppointments(this IEndpointRouteBuilder app)
    {
        var visits = app.MapGroup("/api/appointments").WithTags("Appointments");
        visits.MapGet("", List).Requires(Permission.AppointmentsRead);
        visits.MapGet("/free", Free).Requires(Permission.AppointmentsWrite);
        visits.MapGet("/{id:guid}", Get).Requires(Permission.AppointmentsRead);
        visits.MapPost("", Book).Requires(Permission.AppointmentsWrite);
        visits.MapPut("/{id:guid}/slot", Reschedule).Requires(Permission.AppointmentsWrite);
        visits.MapPost("/{id:guid}/arrive", (Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            Move(id, AppointmentStatus.Arrived, null, db, records, current, ct)).Requires(Permission.AppointmentsWrite);
        visits.MapPost("/{id:guid}/did-not-attend", (Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            Move(id, AppointmentStatus.DidNotAttend, null, db, records, current, ct)).Requires(Permission.AppointmentsWrite);
        visits.MapPost("/{id:guid}/cancel", (Guid id, ReasonRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            Move(id, AppointmentStatus.Cancelled, request.Reason.Trim(), db, records, current, ct)).Requires(Permission.AppointmentsWrite);
        app.MapGet("/api/patients/{patientId:guid}/appointments", ForPatient).WithTags("Appointments").Requires(Permission.AppointmentsRead);
    }

    /// <summary>Everything at one site between two days, both included.</summary>
    private static async Task<Results<Ok<List<AppointmentItem>>, NotFound, ValidationProblem>> List(
        Guid siteId, DateOnly from, DateOnly to, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber > 6) return Input.Invalid("to", "Ask for up to seven days.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var (start, end) = (ClinicTime.StartOf(from), ClinicTime.StartOf(to.AddDays(1)));
        // The calendar names everyone who is coming. One entry says who looked at which days. The screen reloads it often, so not every time.
        var (days, recently) = ($"{from:yyyy-MM-dd} to {to:yyyy-MM-dd}", records.Now.AddMinutes(-15));
        if (!await db.AuditEvents.AnyAsync(e => e.UserId == current.UserId && e.At > recently && e.SessionId == current.SessionId
                && e.RecordType == "Calendar" && e.RecordId == siteId && e.Fields.Contains(days), ct))
        {
            db.Audit(AuditActions.Viewed, "Calendar", siteId, fields: [days]);
            await db.SaveChangesAsync(ct);
        }
        return TypedResults.Ok(await Items(db.Appointments.Where(a => a.SiteId == siteId && a.Start >= start && a.Start < end), db, records, ct));
    }

    private static async Task<Results<Ok<List<AppointmentItem>>, NotFound>> ForPatient(
        Guid patientId, ClinicDb db, Records records, CancellationToken ct) =>
        await records.OpenAsync(patientId, "Appointments", ct) is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await Items(db.Appointments.Where(a => a.PatientId == patientId), db, records, ct));

    private static async Task<List<AppointmentItem>> Items(IQueryable<Appointment> appointments, ClinicDb db, Records records, CancellationToken ct)
    {
        var visible = records.Visible();
        var found = await (from a in appointments
                           join p in db.Patients on a.PatientId equals p.Id
                           join u in db.Users on a.ClinicianId equals u.Id
                           orderby a.Start, u.DisplayName
                           select new
                           {
                               a, p, Clinician = u.DisplayName, CanOpen = visible.Any(v => v.Id == p.Id),
                               ConsultationId = db.Consultations.Where(c => c.AppointmentId == a.Id).Select(c => (Guid?)c.Id).FirstOrDefault(),
                           }).AsNoTracking().ToListAsync(ct);
        if (found.Count == 0) return [];

        var clinicians = found.Select(x => x.a.ClinicianId).Distinct().ToList();
        var absences = await db.Absences.AsNoTracking().Where(x => clinicians.Contains(x.UserId)).ToListAsync(ct);
        return [.. found.Select(x =>
        {
            var (start, end) = (ClinicTime.Local(x.a.Start), ClinicTime.Local(x.a.End));
            var date = DateOnly.FromDateTime(start);
            return new AppointmentItem(x.a.Id, x.p.Id, $"{x.p.LastName}, {x.p.FirstName}", x.p.DateOfBirth, x.p.ClinicId, x.a.ClinicianId, x.Clinician,
                x.a.RoomId, date, TimeOnly.FromDateTime(start), TimeOnly.FromDateTime(end), x.a.Type, x.a.Status, x.a.ArrivedAt, x.CanOpen,
                x.a.Status is AppointmentStatus.Scheduled && absences.Any(b => b.UserId == x.a.ClinicianId && b.From <= date && date <= b.To),
                x.ConsultationId);
        })];
    }

    private static async Task<Results<Ok<AppointmentDetails>, NotFound>> Get(
        Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var sites = db.SitesFor(current).Select(s => s.Id);
        var appointment = await db.Appointments.AsNoTracking().Include(a => a.Changes)
            .SingleOrDefaultAsync(a => a.Id == id && sites.Contains(a.SiteId), ct);
        if (appointment is null) return TypedResults.NotFound();

        var item = (await Items(db.Appointments.Where(a => a.Id == id), db, records, ct)).Single();
        // Administrators and billing can open demographics, but why someone is coming is clinical.
        var seesReason = item.CanOpen && (current.Role is Role.Receptionist or Role.Doctor or Role.Nurse);
        db.Audit(AuditActions.Viewed, nameof(Appointment), id, appointment.PatientId);
        await db.SaveChangesAsync(ct);

        var people = appointment.Changes.Select(c => c.By).ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return TypedResults.Ok(new AppointmentDetails(item, appointment.SiteId, seesReason ? appointment.Reason : null, appointment.OutsideRotaReason,
            [.. appointment.Changes.OrderBy(c => c.At).Select(c => new StatusChangeItem(c.To, names[c.By], c.At, seesReason ? c.Reason : null))],
            appointment.Version));
    }

    private static async Task<Results<Ok<List<FreeClinician>>, NotFound, ValidationProblem>> Free(
        Guid siteId, DateOnly date, int minutes, Guid? except, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (minutes is < 5 or > 240) return Input.Invalid("minutes", "Choose between 5 minutes and 4 hours.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();

        var shifts = await (from s in db.WorkingShifts(siteId, date)
                            join u in db.Users on s.UserId equals u.Id
                            where u.Role == Role.Doctor || u.Role == Role.Nurse
                            orderby u.DisplayName, s.Start
                            select new { Shift = s, u.DisplayName, u.Specialty }).AsNoTracking().ToListAsync(ct);
        var (dayStart, dayEnd) = (ClinicTime.StartOf(date), ClinicTime.StartOf(date.AddDays(1)));
        var people = shifts.Select(s => s.Shift.UserId).ToList();
        // At any site: nobody can be in two places. "except" is the appointment being moved, which does not block itself.
        var busy = await Active(db).Where(a => people.Contains(a.ClinicianId) && a.Id != except && a.Start < dayEnd && a.End > dayStart)
            .Select(a => new { a.ClinicianId, a.Start, a.End }).ToListAsync(ct);
        var now = records.Now;

        return TypedResults.Ok(shifts.GroupBy(s => new { s.Shift.UserId, s.DisplayName, s.Specialty }).Select(g => new FreeClinician(
            g.Key.UserId, g.Key.DisplayName, g.Key.Specialty,
            [.. g.SelectMany(s => ClinicTime.Moment(date, s.Shift.Start) is { } from && ClinicTime.Moment(date, s.Shift.End) is { } to
                    ? FreeTimes.Find(from, to, TimeSpan.FromMinutes(minutes), [.. busy.Where(b => b.ClinicianId == g.Key.UserId).Select(b => (b.Start, b.End))])
                    : [])
                .Where(t => t > now).Select(t => TimeOnly.FromDateTime(ClinicTime.Local(t)))])).ToList());
    }

    private const string OwnBooking = "You chose the time of this patient's last booking yourself, and they are not assigned to you. Reception can book the next one.";

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem>> Book(
        BookingRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == request.SiteId && s.IsActive, ct)) return TypedResults.NotFound();
        // A booking gives the clinician access to the record. So a clinician may book only patients already in their
        // care, and emergency access does not count. Otherwise a booking would be a quiet way around the review.
        var patient = await records.InCare().Where(p => p.Id == request.PatientId).Select(p => new { p.IsActive }).SingleOrDefaultAsync(ct);
        if (patient is null)
            return Input.Invalid("patientId", "Choose a patient in your care. Reception can book anyone.");
        if (!await records.MayBookAsync(request.PatientId, ct)) return Input.Invalid("patientId", OwnBooking);
        if (!patient.IsActive) return Input.Invalid("patientId", "This patient is inactive. Make them active first.");

        var (slot, problem) = await CheckAsync(request.Slot, request.SiteId, db, records, current, ct);
        if (problem is not null) return problem;
        var appointment = new Appointment
        {
            PatientId = request.PatientId, SiteId = request.SiteId, ClinicianId = request.Slot.ClinicianId, RoomId = slot!.RoomId,
            Start = slot.Start, End = slot.End, Type = request.Type, Reason = request.Reason.Clean(), OutsideRotaReason = slot.OutsideRotaReason,
            SlotSetBy = current.UserId,
        };
        db.Add(appointment);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(appointment.Id);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Reschedule(
        Guid id, RescheduleRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await ForChangeAsync(id, db, records, current, ct) is not { } appointment) return TypedResults.NotFound();
        if (appointment.Status is not AppointmentStatus.Scheduled)
            return TypedResults.Problem("Only an appointment that has not started can be moved.", statusCode: StatusCodes.Status409Conflict);

        if (!await records.MayBookAsync(appointment.PatientId, ct)) return Input.Invalid("slot.start", OwnBooking);
        var (slot, problem) = await CheckAsync(request.Slot, appointment.SiteId, db, records, current, ct);
        if (problem is not null) return problem;
        db.Expect(appointment, request.Version);
        (appointment.ClinicianId, appointment.RoomId, appointment.Start, appointment.End, appointment.OutsideRotaReason, appointment.SlotSetBy) =
            (request.Slot.ClinicianId, slot!.RoomId, slot.Start, slot.End, slot.OutsideRotaReason, current.UserId);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Move(
        Guid id, AppointmentStatus next, string? reason, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await ForChangeAsync(id, db, records, current, ct) is not { } appointment) return TypedResults.NotFound();
        if (appointment.MoveTo(next, current.RequiredUserId, records.Now, reason) is { } problem)
            return TypedResults.Problem(problem, statusCode: StatusCodes.Status409Conflict);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Appointment?> ForChangeAsync(Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var sites = db.SitesFor(current).Select(s => s.Id);
        if (await db.Appointments.SingleOrDefaultAsync(a => a.Id == id && sites.Contains(a.SiteId), ct) is not { } appointment) return null;
        if (await records.InCare().AnyAsync(p => p.Id == appointment.PatientId, ct)) return appointment;
        await records.RefusedAsync(appointment.PatientId, nameof(Appointment), ct);
        return null;
    }

    /// <summary>Appointments that take up a clinician's time. Matches the database's overlap rule.</summary>
    public static IQueryable<Appointment> Active(ClinicDb db) => db.Appointments.Where(a =>
        a.Status == AppointmentStatus.Scheduled || a.Status == AppointmentStatus.Arrived || a.Status == AppointmentStatus.InConsultation);

    private sealed record Slot(DateTimeOffset Start, DateTimeOffset End, Guid? RoomId, string? OutsideRotaReason);

    /// <summary>Checks a time against the rota. Clashes are left to the database, which cannot be raced.</summary>
    private static async Task<(Slot? Slot, ValidationProblem? Problem)> CheckAsync(
        SlotRequest request, Guid siteId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        static (Slot?, ValidationProblem?) No(string field, string message) => (null, Input.Invalid($"slot.{field}", message));

        if (ClinicTime.Moment(request.Date, request.Start) is not { } start) return No("start", "The clocks go forward then, so this time does not exist.");
        if (start < records.Now) return No("start", "Choose a time in the future.");
        var end = start.AddMinutes(request.Minutes);
        if (ClinicTime.Date(end) != request.Date) return No("start", "An appointment must end on the day it starts.");

        if (!await db.Users.AnyAsync(u => u.Id == request.ClinicianId && u.IsActive && (u.Role == Role.Doctor || u.Role == Role.Nurse)
                && u.Sites.Any(s => s.SiteId == siteId), ct))
            return No("clinicianId", "Choose a clinician who works at this site.");
        if (await db.Absences.AnyAsync(a => a.UserId == request.ClinicianId && a.From <= request.Date && request.Date <= a.To, ct))
            return No("clinicianId", "This clinician is away that day.");
        if (request.RoomId is { } room && !await db.Rooms.AnyAsync(r => r.Id == room && r.SiteId == siteId && r.IsActive, ct))
            return No("roomId", "Choose a room at this site.");

        var shifts = await db.WorkingShifts(siteId, request.Date).AsNoTracking().Where(s => s.UserId == request.ClinicianId).ToListAsync(ct);
        if (shifts.Find(s => s.Covers(request.Start, TimeOnly.FromDateTime(ClinicTime.Local(end)))) is { } shift)
            return (new Slot(start, end, request.RoomId ?? shift.RoomId, null), null);

        if (!PermissionMatrix.Allows(current.Role!.Value, Permission.AppointmentsOverrideRota))
            return No("start", "This is outside the clinician's shift. Reception can book it with a reason.");
        return request.OutsideRotaReason.Clean() is { } reason
            ? (new Slot(start, end, request.RoomId, reason), null)
            : No("outsideRotaReason", "This is outside the clinician's shift. Enter a reason to book it anyway.");
    }
}
