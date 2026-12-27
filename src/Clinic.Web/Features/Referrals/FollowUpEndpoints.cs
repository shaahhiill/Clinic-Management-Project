using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Referrals;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Referrals;

/// <param name="Reason">Null for reception, who see dates only. The same goes for the outcome.</param>
public sealed record FollowUpItem(
    Guid Id, Guid PatientId, string Patient, string ClinicId, string Site, DateOnly DueOn, bool IsOverdue, Guid ResponsibleId, string Responsible,
    FollowUpStatus Status, string? Reason, string? Outcome, DateTimeOffset? ClosedAt, uint Version);

public sealed record FollowUpPage(IReadOnlyList<FollowUpItem> Items, int Total, int PageSize);

/// <summary>Due includes everything overdue and what is coming soon.</summary>
public enum FollowUpView { Due, Later }

/// <param name="ResponsibleId">Null means the person asking.</param>
public sealed record FollowUpRequest(
    Guid Id, Guid SiteId, DateOnly DueOn, Guid? ResponsibleId, [property: Required(ErrorMessage = "Enter what needs to happen."), MaxLength(300)] string Reason);

public sealed record FollowUpChange(DateOnly DueOn, Guid ResponsibleId, uint Version);

public sealed record OutcomeRequest([property: Required(ErrorMessage = "Enter a few words."), MaxLength(1000)] string Outcome, uint Version);

public static class FollowUpEndpoints
{
    private const int PageSize = 25;

    public static void MapFollowUps(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/follow-ups", List).WithTags("Follow-ups").Requires(Permission.FollowUpDatesRead);
        app.MapGet("/api/follow-ups/mine", Mine).WithTags("Follow-ups").Requires(Permission.ReferralsRead);

        var patient = app.MapGroup("/api/patients/{patientId:guid}/follow-ups").WithTags("Follow-ups");
        patient.MapGet("", ForPatient).Requires(Permission.FollowUpDatesRead);
        patient.MapPost("", Add).Requires(Permission.ReferralsWrite);
        patient.MapPut("/{id:guid}", Change).Requires(Permission.ReferralsWrite);
        patient.MapPost("/{id:guid}/done", (Guid patientId, Guid id, OutcomeRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            Close(FollowUpStatus.Done, patientId, id, request, db, records, current, ct)).Requires(Permission.ReferralsWrite);
        patient.MapPost("/{id:guid}/cancel", (Guid patientId, Guid id, OutcomeRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            Close(FollowUpStatus.Cancelled, patientId, id, request, db, records, current, ct)).Requires(Permission.ReferralsWrite);
    }

    private static async Task<Results<Ok<FollowUpPage>, NotFound, ValidationProblem>> List(
        Guid siteId, FollowUpView view, int page, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (page is < 1 or > 10_000) return Input.Invalid("page", "Choose a page.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var (soon, patients) = (records.Today.AddDays(current.Settings.FollowUpDaysAhead), records.Visible());
        var found = db.FollowUps.Where(f => f.SiteId == siteId && f.Status == FollowUpStatus.Open && patients.Any(p => p.Id == f.PatientId)
            && (view == FollowUpView.Due ? f.DueOn <= soon : f.DueOn > soon));
        var total = await found.CountAsync(ct);
        var items = await Items(found.OrderBy(f => f.DueOn).ThenBy(f => f.Id).Skip((page - 1) * PageSize).Take(PageSize), db, records, current, ct);
        await LogAsync(items, db, ct);
        return TypedResults.Ok(new FollowUpPage(items, total, PageSize));
    }

    /// <summary>What this person has to deal with now, at every site.</summary>
    private static async Task<Ok<List<FollowUpItem>>> Mine(ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var (soon, patients) = (records.Today.AddDays(current.Settings.FollowUpDaysAhead), records.Visible());
        var items = await Items(db.FollowUps.Where(f => f.ResponsibleId == current.UserId && f.Status == FollowUpStatus.Open && f.DueOn <= soon && patients.Any(p => p.Id == f.PatientId))
            .OrderBy(f => f.DueOn).ThenBy(f => f.Id).Take(100), db, records, current, ct);
        await LogAsync(items, db, ct);
        return TypedResults.Ok(items);
    }

    private static async Task<Results<Ok<List<FollowUpItem>>, NotFound>> ForPatient(
        Guid patientId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
        await records.OpenAsync(patientId, "Follow-ups", ct) is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await Items(db.FollowUps.Where(f => f.PatientId == patientId).OrderBy(f => f.DueOn).ThenBy(f => f.Id), db, records, current, ct));

    private static async Task<List<FollowUpItem>> Items(IQueryable<FollowUp> followUps, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var (today, seesReason) = (records.Today, PermissionMatrix.Allows(current.Role!.Value, Permission.ReferralsRead));
        var found = await followUps.AsNoTracking().Select(f => new
        {
            f, Patient = db.Patients.Single(p => p.Id == f.PatientId), Site = db.Sites.Single(s => s.Id == f.SiteId).Name,
            Responsible = db.Users.Single(u => u.Id == f.ResponsibleId).DisplayName,
        }).ToListAsync(ct);
        return [.. found.Select(x => new FollowUpItem(
            x.f.Id, x.f.PatientId, $"{x.Patient.LastName}, {x.Patient.FirstName}", x.Patient.ClinicId, x.Site, x.f.DueOn, x.f.IsOverdue(today), x.f.ResponsibleId, x.Responsible,
            x.f.Status, seesReason ? x.f.Reason : null, seesReason ? x.f.Outcome : null, x.f.ClosedAt, x.f.Version))];
    }

    /// <summary>These lists say why someone is being followed up, so they count as looking at each of the records.</summary>
    private static async Task LogAsync(List<FollowUpItem> items, ClinicDb db, CancellationToken ct)
    {
        foreach (var id in items.Where(i => i.Reason is not null).Select(i => i.PatientId).Distinct()) db.Audit(AuditActions.Viewed, "Follow-up list", id, id);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem>> Add(
        Guid patientId, FollowUpRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        if (await db.FollowUps.AnyAsync(f => f.Id == request.Id && f.PatientId == patientId && f.CreatedBy == current.UserId, ct)) return TypedResults.Ok(request.Id);
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == request.SiteId && s.IsActive, ct)) return Input.Invalid("siteId", "Choose a site you work at.");
        var responsible = request.ResponsibleId ?? current.RequiredUserId;
        if (await ProblemAsync(patientId, request.SiteId, request.DueOn, responsible, db, records, ct) is { } problem) return problem;
        db.Add(new FollowUp
        {
            Id = request.Id, PatientId = patientId, SiteId = request.SiteId, DueOn = request.DueOn, ResponsibleId = responsible, Reason = request.Reason.Trim(),
            CreatedBy = current.RequiredUserId, CreatedAt = records.Now,
        });
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(request.Id);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Change(
        Guid patientId, Guid id, FollowUpChange request, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await ForChangeAsync(patientId, id, db, records, ct) is not { } followUp) return TypedResults.NotFound();
        if (followUp.Status is not FollowUpStatus.Open) return Conflict("This follow-up is already closed.");
        if (await ProblemAsync(patientId, followUp.SiteId, request.DueOn, request.ResponsibleId, db, records, ct) is { } problem) return problem;
        db.Expect(followUp, request.Version);
        (followUp.DueOn, followUp.ResponsibleId) = (request.DueOn, request.ResponsibleId);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Close(
        FollowUpStatus status, Guid patientId, Guid id, OutcomeRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await ForChangeAsync(patientId, id, db, records, ct) is not { } followUp) return TypedResults.NotFound();
        db.Expect(followUp, request.Version);
        if (followUp.Close(status, request.Outcome.Trim(), current.RequiredUserId, records.Now) is { } problem) return Conflict(problem);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<ValidationProblem?> ProblemAsync(
        Guid patientId, Guid siteId, DateOnly dueOn, Guid responsible, ClinicDb db, Records records, CancellationToken ct)
    {
        // It opens the record to whoever is responsible, so it follows the same rule as a booking: emergency access is not enough.
        if (!await records.InCare().AnyAsync(p => p.Id == patientId, ct))
            return Input.Invalid("responsibleId", "This patient is not in your care, so you cannot give someone a follow-up for them. Ask their doctor.");
        if (dueOn < records.Today || dueOn > records.Today.AddYears(5)) return Input.Invalid("dueOn", "Choose a date from today, within five years.");
        return await db.Users.AnyAsync(u => u.Id == responsible && u.IsActive && (u.Role == Role.Doctor || u.Role == Role.Nurse) && u.Sites.Any(s => s.SiteId == siteId), ct)
            ? null
            : Input.Invalid("responsibleId", "Choose a doctor or nurse who works at this site.");
    }

    private static async Task<FollowUp?> ForChangeAsync(Guid patientId, Guid id, ClinicDb db, Records records, CancellationToken ct) =>
        await records.ForChangeAsync(patientId, ct) is null ? null : await db.FollowUps.SingleOrDefaultAsync(f => f.Id == id && f.PatientId == patientId, ct);

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}
