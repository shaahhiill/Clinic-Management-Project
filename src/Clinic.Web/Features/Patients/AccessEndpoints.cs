using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Patients;

public sealed record CareTeamMember(Guid Id, Guid DoctorId, string Doctor, CareRole Role, DateOnly From, DateOnly? To);

public sealed record CareTeamRequest(Guid DoctorId, CareRole Role, DateOnly From, DateOnly? To) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (To < From) yield return new("The last day cannot be before the first.", [nameof(To)]);
        if (Role is CareRole.Cover && To is null) yield return new("Cover needs a last day.", [nameof(To)]);
        if (Role is CareRole.Assigned && To is not null) yield return new("An assigned doctor has no end date.", [nameof(To)]);
    }
}

public sealed record EmergencyRequest(
    [property: Required(ErrorMessage = "Enter why you need this record now."), MinLength(10, ErrorMessage = "Give a little more detail."), MaxLength(500)] string Reason);

public sealed record EmergencyItem(
    Guid Id, string Patient, string ClinicId, string RequestedBy, string Reason, DateTimeOffset GrantedAt, DateTimeOffset ExpiresAt,
    ReviewOutcome? Outcome, string? ReviewedBy, string? ReviewNote);

public sealed record ReviewRequest(ReviewOutcome Outcome, [property: MaxLength(500)] string? Note) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Outcome is ReviewOutcome.Concern && Note.Clean() is null) yield return new("Say what the concern is.", [nameof(Note)]);
    }
}

public static class AccessEndpoints
{
    public static void MapRecordAccess(this IEndpointRouteBuilder app)
    {
        var patient = app.MapGroup("/api/patients/{patientId:guid}").WithTags("Record access");
        patient.MapGet("/care-team", GetCareTeam).Requires(Permission.CareTeamRead);
        patient.MapPost("/care-team", AddToCareTeam).Requires(Permission.CareTeamWrite);
        patient.MapPost("/care-team/{id:guid}/end", EndCare).Requires(Permission.CareTeamWrite);
        patient.MapPost("/emergency-access", RequestAccess).Requires(Permission.EmergencyAccessRequest);

        var review = app.MapGroup("/api/emergency-access").WithTags("Record access");
        review.MapGet("", ListEmergencies).Requires(Permission.EmergencyAccessReview);
        review.MapPost("/{id:guid}/review", Review).Requires(Permission.EmergencyAccessReview);
    }

    private static async Task<Results<Ok<List<CareTeamMember>>, NotFound>> GetCareTeam(
        Guid patientId, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Care team", ct) is null) return TypedResults.NotFound();
        var today = records.Today;
        return TypedResults.Ok(await (from a in db.CareAssignments
                                      where a.PatientId == patientId && (a.To == null || a.To >= today)
                                      join u in db.Users on a.DoctorId equals u.Id
                                      orderby a.Role, a.From
                                      select new CareTeamMember(a.Id, a.DoctorId, u.DisplayName, a.Role, a.From, a.To)).ToListAsync(ct));
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> AddToCareTeam(
        Guid patientId, CareTeamRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        if (!await db.IsDoctorAsync(request.DoctorId, ct)) return Input.Invalid("doctorId", "Choose a doctor from the list.");
        // Otherwise an administrator could make an account for themselves and then give it any record.
        if (current.Role is Role.Admin && await db.Users.AnyAsync(u => u.Id == request.DoctorId && u.AccessSetBy == current.UserId, ct))
            return Input.Invalid("doctorId", "You set up this doctor's account, so someone else must add them. Ask reception or another administrator.");
        if (request.Role is CareRole.Assigned)
        {
            // A new assigned doctor replaces the current one, who loses access at once.
            var assigned = await db.CareAssignments.Where(a => a.PatientId == patientId && a.Role == CareRole.Assigned && a.To == null).ToListAsync(ct);
            foreach (var previous in assigned) End(previous, records.Today, db);
        }
        db.Add(new CareAssignment
        {
            PatientId = patientId, DoctorId = request.DoctorId, Role = request.Role,
            From = request.Role is CareRole.Assigned ? records.Today : request.From, To = request.To,
        });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> EndCare(
        Guid patientId, Guid id, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null
            || await db.CareAssignments.SingleOrDefaultAsync(a => a.Id == id && a.PatientId == patientId, ct) is not { } care)
            return TypedResults.NotFound();
        End(care, records.Today, db);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Access stops now, not at midnight. One that began today never covered a full day, so it is removed. The audit log keeps both facts and who the doctor was.</summary>
    private static void End(CareAssignment care, DateOnly today, ClinicDb db)
    {
        if (care.From >= today) db.Remove(care);
        else care.To = today.AddDays(-1);
    }

    /// <summary>Does not use the access filter on purpose: this is how a clinician gets past it, in the open.</summary>
    private static async Task<Results<Ok<DateTimeOffset>, NotFound>> RequestAccess(
        Guid patientId, EmergencyRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (!await db.Patients.AnyAsync(p => p.Id == patientId, ct)) return TypedResults.NotFound();
        var access = new EmergencyAccess
        {
            PatientId = patientId, UserId = current.RequiredUserId, Reason = request.Reason.Trim(),
            GrantedAt = records.Now, ExpiresAt = records.Now.AddHours(current.Settings.EmergencyHours),
        };
        db.Add(access);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(access.ExpiresAt);
    }

    private static async Task<Ok<List<EmergencyItem>>> ListEmergencies(ClinicDb db, Records records, CancellationToken ct)
    {
        var since = records.Now.AddDays(-90);
        var found = await (from e in db.EmergencyAccess
                                      where e.ReviewedAt == null || e.GrantedAt > since
                                      join p in db.Patients on e.PatientId equals p.Id
                                      join u in db.Users on e.UserId equals u.Id
                                      orderby e.ReviewedAt != null, e.GrantedAt descending
                                      select new { e.PatientId, Item = new EmergencyItem(e.Id, p.FirstName + " " + p.LastName, p.ClinicId, u.DisplayName, e.Reason, e.GrantedAt,
                                          e.ExpiresAt, e.Outcome, db.Users.Where(r => r.Id == e.ReviewedBy).Select(r => r.DisplayName).FirstOrDefault(),
                                          e.ReviewNote) }).ToListAsync(ct);
        db.AuditViews("Emergency access list", found.Select(x => x.PatientId));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(found.Select(x => x.Item).ToList());
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Review(
        Guid id, ReviewRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await db.EmergencyAccess.SingleOrDefaultAsync(e => e.Id == id && e.ReviewedAt == null, ct) is not { } access)
            return TypedResults.NotFound();
        if (access.UserId == current.UserId) return TypedResults.Problem("This was you. Another administrator must review it.", statusCode: StatusCodes.Status409Conflict);
        (access.Outcome, access.ReviewNote, access.ReviewedBy, access.ReviewedAt) =
            (request.Outcome, request.Note.Clean(), current.RequiredUserId, records.Now);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}
