using System.ComponentModel.DataAnnotations;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Organisation;

public sealed record ShiftResponse(Guid Id, Guid UserId, Guid? RoomId, DateOnly Date, TimeOnly Start, TimeOnly End);

/// <param name="Type">Why someone is away is shown only to those who manage the rota.</param>
public sealed record AbsenceResponse(Guid Id, Guid UserId, DateOnly From, DateOnly To, AbsenceType? Type);

public sealed record RotaResponse(IReadOnlyList<ShiftResponse> Shifts, IReadOnlyList<AbsenceResponse> Absences);

public sealed record ShiftsRequest(
    Guid UserId, Guid SiteId, Guid? RoomId,
    [property: MinLength(1, ErrorMessage = "Choose at least one day."), MaxLength(60, ErrorMessage = "Add at most 60 days at a time.")] DateOnly[] Dates,
    TimeOnly Start, TimeOnly End) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (End <= Start) yield return new("The end must be after the start.", [nameof(End)]);
    }
}

public sealed record AbsenceRequest(Guid UserId, DateOnly From, DateOnly To, AbsenceType Type) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (To < From) yield return new("The last day cannot be before the first.", [nameof(To)]);
    }
}

public sealed record WorkingResponse(Guid UserId, string Name, Role Role, string? Specialty, Guid? RoomId, TimeOnly Start, TimeOnly End);

public static class RotaEndpoints
{
    public static void MapRota(this IEndpointRouteBuilder app)
    {
        var rota = app.MapGroup("/api/rota").WithTags("Rota");
        rota.MapGet("", Get).Requires(Permission.OrganisationRead);
        rota.MapGet("/working", Working).Requires(Permission.OrganisationRead);
        rota.MapPost("/shifts", AddShifts).Requires(Permission.OrganisationWrite);
        rota.MapDelete("/shifts/{id:guid}", RemoveShift).Requires(Permission.OrganisationWrite);
        rota.MapPost("/absences", AddAbsence).Requires(Permission.OrganisationWrite);
        rota.MapDelete("/absences/{id:guid}", RemoveAbsence).Requires(Permission.OrganisationWrite);
    }

    /// <summary>Shifts at a site on a day, leaving out anyone who is away or whose account is closed.</summary>
    public static IQueryable<RotaShift> WorkingShifts(this ClinicDb db, Guid siteId, DateOnly date) =>
        db.Shifts.Where(s => s.SiteId == siteId && s.Date == date
            && db.Users.Any(u => u.Id == s.UserId && u.IsActive)
            && !db.Absences.Any(a => a.UserId == s.UserId && a.From <= date && date <= a.To));

    /// <summary>One week, starting on the day given.</summary>
    private static async Task<Results<Ok<RotaResponse>, NotFound>> Get(
        Guid siteId, DateOnly from, ClinicDb db, CurrentUser current, CancellationToken ct)
    {
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var to = from.AddDays(6);
        var seesReason = PermissionMatrix.Allows(current.Role!.Value, Permission.OrganisationWrite);
        var shifts = await db.Shifts.Where(s => s.SiteId == siteId && s.Date >= from && s.Date <= to).OrderBy(s => s.Start)
            .Select(s => new ShiftResponse(s.Id, s.UserId, s.RoomId, s.Date, s.Start, s.End)).ToListAsync(ct);
        var absences = await db.Absences
            .Where(a => a.From <= to && a.To >= from && db.StaffSites.Any(x => x.UserId == a.UserId && x.SiteId == siteId))
            .Select(a => new AbsenceResponse(a.Id, a.UserId, a.From, a.To, seesReason ? a.Type : null)).ToListAsync(ct);
        return TypedResults.Ok(new RotaResponse(shifts, absences));
    }

    private static async Task<Results<Ok<List<WorkingResponse>>, NotFound>> Working(
        Guid siteId, DateOnly date, ClinicDb db, CurrentUser current, CancellationToken ct) =>
        await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)
            ? TypedResults.Ok(await (from s in db.WorkingShifts(siteId, date)
                                     join u in db.Users on s.UserId equals u.Id
                                     orderby u.DisplayName, s.Start
                                     select new WorkingResponse(u.Id, u.DisplayName, u.Role, u.Specialty, s.RoomId, s.Start, s.End)).ToListAsync(ct))
            : TypedResults.NotFound();

    private static async Task<Results<NoContent, ValidationProblem>> AddShifts(ShiftsRequest request, ClinicDb db, CancellationToken ct)
    {
        if (!await db.StaffSites.AnyAsync(x => x.UserId == request.UserId && x.SiteId == request.SiteId
                && db.Users.Any(u => u.Id == x.UserId && u.IsActive), ct))
            return Input.Invalid("userId", "This person does not work at this site.");
        if (request.RoomId is { } room && !await db.Rooms.AnyAsync(r => r.Id == room && r.SiteId == request.SiteId && r.IsActive, ct))
            return Input.Invalid("roomId", "Choose a room at this site.");

        db.AddRange(request.Dates.Distinct().Select(date => new RotaShift
        {
            UserId = request.UserId, SiteId = request.SiteId, RoomId = request.RoomId,
            Date = date, Start = request.Start, End = request.End,
        }));
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <returns>How many booked appointments now need to be moved.</returns>
    private static async Task<Results<Ok<int>, ValidationProblem>> AddAbsence(AbsenceRequest request, ClinicDb db, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == request.UserId && u.Role != Role.Patient, ct))
            return Input.Invalid("userId", "Choose a member of staff.");
        db.Add(new StaffAbsence { UserId = request.UserId, From = request.From, To = request.To, Type = request.Type });
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(await Booked(db, request.UserId, ClinicTime.StartOf(request.From), ClinicTime.StartOf(request.To.AddDays(1))).CountAsync(ct));
    }

    private static IQueryable<Appointment> Booked(ClinicDb db, Guid userId, DateTimeOffset from, DateTimeOffset to) =>
        db.Appointments.Where(a => a.ClinicianId == userId && a.Status == AppointmentStatus.Scheduled && a.Start >= from && a.Start < to);

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> RemoveShift(Guid id, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await db.Shifts.FindAsync([id], ct) is not { } shift) return TypedResults.NotFound();
        if (ClinicTime.Moment(shift.Date, shift.Start) is { } from && ClinicTime.Moment(shift.Date, shift.End) is { } to
            && await Booked(db, shift.UserId, from > records.Now ? from : records.Now, to).AnyAsync(a => a.SiteId == shift.SiteId, ct))
            return TypedResults.Problem("There are appointments booked in this shift. Move or cancel them first.", statusCode: StatusCodes.Status409Conflict);
        db.Remove(shift);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> RemoveAbsence(Guid id, ClinicDb db, CancellationToken ct)
    {
        if (await db.Absences.FindAsync([id], ct) is not { } record) return TypedResults.NotFound();
        db.Remove(record);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}
