using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Referrals;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Referrals;

public sealed record ReferralStepItem(ReferralStatus Status, string By, DateTimeOffset At, DateOnly? AppointmentOn, string? Note);

/// <summary>Reception sees the dates and the status. For them everything that says what it is about is null.</summary>
public sealed record ReferralItem(
    Guid Id, ReferralStatus Status, ReferralUrgency Urgency, string Site, string Author, DateTimeOffset WrittenAt, DateOnly? AppointmentOn,
    string? Specialty, string? Destination, string? Letter, IReadOnlyList<ReferralStepItem> Steps, uint Version);

/// <param name="WaitingSince">When it reached its current step.</param>
public sealed record ReferralWorkItem(
    Guid Id, Guid PatientId, string Patient, string ClinicId, ReferralUrgency Urgency, string Specialty, string Destination, ReferralStatus Status,
    DateTimeOffset WaitingSince, DateOnly? AppointmentOn);

public sealed record ReferralWork(IReadOnlyList<ReferralWorkItem> Items, int Total, int PageSize);

/// <param name="Id">Made by the screen, so a repeated click cannot write it twice.</param>
public sealed record ReferralRequest(
    Guid Id, Guid SiteId, ReferralUrgency Urgency,
    [property: Required(ErrorMessage = "Enter a specialty."), MaxLength(100)] string Specialty,
    [property: Required(ErrorMessage = "Enter who it is to."), MaxLength(200)] string Destination,
    [property: Required(ErrorMessage = "Write the letter."), MaxLength(6000)] string Letter);

public sealed record SentRequest([property: MaxLength(200)] string? How, uint Version);

public sealed record BookedRequest(DateOnly On, uint Version);

public static class ReferralEndpoints
{
    private const int PageSize = 25;

    public static void MapReferrals(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/referrals", Work).WithTags("Referrals").Requires(Permission.ReferralsRead);

        var patient = app.MapGroup("/api/patients/{patientId:guid}/referrals").WithTags("Referrals");
        patient.MapGet("", List).Requires(Permission.FollowUpDatesRead);
        patient.MapPost("", Write).Requires(Permission.ReferralsWrite);
        patient.MapPost("/{id:guid}/sent", (Guid patientId, Guid id, SentRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            StepAsync(patientId, id, request.Version, r => r.Send(request.How.Clean(), current.RequiredUserId, records.Now), db, records, ct)).Requires(Permission.ReferralsWrite);
        patient.MapPost("/{id:guid}/booked", Book).Requires(Permission.ReferralsWrite);
        patient.MapPost("/{id:guid}/close", (Guid patientId, Guid id, OutcomeRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            StepAsync(patientId, id, request.Version, r => r.Close(request.Outcome.Trim(), current.RequiredUserId, records.Now), db, records, ct)).Requires(Permission.ReferralsWrite);
        patient.MapPost("/{id:guid}/cancel", (Guid patientId, Guid id, OutcomeRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            StepAsync(patientId, id, request.Version, r => r.Cancel(request.Outcome.Trim(), current.RequiredUserId, records.Now), db, records, ct)).Requires(Permission.ReferralsWrite);
        patient.MapGet("/{id:guid}/print", Print).Requires(Permission.ReferralsRead);
    }

    /// <summary>Everything unfinished at a site: urgent first, then whatever has waited longest.</summary>
    private static async Task<Results<Ok<ReferralWork>, NotFound, ValidationProblem>> Work(
        Guid siteId, int page, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (page is < 1 or > 10_000) return Input.Invalid("page", "Choose a page.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var patients = records.Visible();
        var open = db.Referrals.Where(r => r.SiteId == siteId && patients.Any(p => p.Id == r.PatientId)
            && (r.Status == ReferralStatus.Written || r.Status == ReferralStatus.Sent || r.Status == ReferralStatus.Booked));
        var total = await open.CountAsync(ct);
        var found = await (from r in open
                           join p in db.Patients on r.PatientId equals p.Id
                           orderby r.Urgency == ReferralUrgency.Urgent descending, r.UpdatedAt, r.Id
                           select new { r, p }).AsNoTracking().Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        foreach (var id in found.Select(x => x.p.Id).Distinct()) db.Audit(AuditActions.Viewed, "Referral list", id, id);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new ReferralWork(
            [.. found.Select(x => new ReferralWorkItem(x.r.Id, x.p.Id, $"{x.p.LastName}, {x.p.FirstName}", x.p.ClinicId, x.r.Urgency, x.r.Specialty, x.r.Destination,
                x.r.Status, x.r.UpdatedAt, x.r.AppointmentOn))], total, PageSize));
    }

    private static async Task<Results<Ok<List<ReferralItem>>, NotFound>> List(
        Guid patientId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Referrals", ct) is null) return TypedResults.NotFound();
        var isClinical = PermissionMatrix.Allows(current.Role!.Value, Permission.ReferralsRead);
        var all = await db.Referrals.AsNoTracking().Include(r => r.Steps).Where(r => r.PatientId == patientId).OrderByDescending(r => r.WrittenAt).ToListAsync(ct);
        var people = all.SelectMany(r => r.Steps).Select(s => s.By).Concat(all.Select(r => r.AuthorId)).Distinct().ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var sites = await db.Sites.ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return TypedResults.Ok(all.Select(r => new ReferralItem(
            r.Id, r.Status, r.Urgency, sites[r.SiteId], names[r.AuthorId], r.WrittenAt, r.AppointmentOn,
            isClinical ? r.Specialty : null, isClinical ? r.Destination : null, isClinical ? r.Letter : null,
            [.. r.Steps.OrderBy(s => s.Number).Select(s => new ReferralStepItem(s.Status, names[s.By], s.At, s.AppointmentOn, isClinical ? s.Note : null))], r.Version)).ToList());
    }

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem>> Write(
        Guid patientId, ReferralRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        if (await db.Referrals.AnyAsync(r => r.Id == request.Id && r.PatientId == patientId && r.AuthorId == current.UserId, ct)) return TypedResults.Ok(request.Id);
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == request.SiteId && s.IsActive, ct)) return Input.Invalid("siteId", "Choose a site you work at.");
        db.Add(new Referral
        {
            Id = request.Id, PatientId = patientId, SiteId = request.SiteId, AuthorId = current.RequiredUserId, Urgency = request.Urgency, Specialty = request.Specialty.Trim(),
            Destination = request.Destination.Trim(), Letter = request.Letter.Trim(), WrittenAt = records.Now,
        }.Begin());
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(request.Id);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Book(
        Guid patientId, Guid id, BookedRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        // The past is allowed, because the clinic may hear about it late.
        if (request.On < records.Today.AddYears(-1) || request.On > records.Today.AddYears(3)) return Input.Invalid("on", "Check the date.");
        var result = await StepAsync(patientId, id, request.Version, r => r.Book(request.On, current.RequiredUserId, records.Now), db, records, ct);
        return result.Result switch { NoContent done => done, NotFound missing => missing, var other => (ProblemHttpResult)other };
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> StepAsync(
        Guid patientId, Guid id, uint version, Func<Referral, string?> step, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null
            || await db.Referrals.Include(r => r.Steps).SingleOrDefaultAsync(r => r.Id == id && r.PatientId == patientId, ct) is not { } referral) return TypedResults.NotFound();
        db.Expect(referral, version);
        if (step(referral) is { } problem) return TypedResults.Problem(problem, statusCode: StatusCodes.Status409Conflict);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<FileContentHttpResult, NotFound>> Print(Guid patientId, Guid id, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Referral letter", ct) is not { } patient
            || await db.Referrals.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.PatientId == patientId, ct) is not { } referral) return TypedResults.NotFound();
        var author = await db.Users.AsNoTracking().SingleAsync(u => u.Id == referral.AuthorId, ct);
        var site = await db.Sites.AsNoTracking().SingleAsync(s => s.Id == referral.SiteId, ct);
        db.Audit(AuditActions.Printed, nameof(Referral), id, patientId);
        await db.SaveChangesAsync(ct);
        return TypedResults.File(ReferralPdf.Create(referral, patient, author, site), "application/pdf", $"referral-{id.ToString()[..8]}.pdf");
    }
}
