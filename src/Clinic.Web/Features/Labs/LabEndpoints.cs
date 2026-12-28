using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Web.Data;
using Clinic.Web.Features.Patients;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Labs;

public sealed record LabTestItem(Guid Id, string Name, string? Unit, decimal? Low, decimal? High, bool IsSample);

public sealed record LabResultItem(
    decimal? Value, string? Text, string? Unit, decimal? Low, decimal? High, LabFlag Flag, string EnteredBy, DateTimeOffset EnteredAt, string? CorrectionReason);

public sealed record PreviousResult(decimal Value, DateTimeOffset OrderedAt);

/// <param name="Unit">Null when the result is given in words.</param>
/// <param name="Results">The latest first. The others were corrected.</param>
/// <param name="Previous">The last number for the same test and unit from an earlier order.</param>
public sealed record LabItem(Guid Id, string Test, string? Unit, IReadOnlyList<LabResultItem> Results, PreviousResult? Previous);

public sealed record LabStepItem(LabStatus Status, string By, DateTimeOffset At, string? Note);

public sealed record LabOrderResponse(
    Guid Id, string Site, string Reviewer, LabPriority Priority, string? Reason, LabStatus Status, DateTimeOffset OrderedAt, bool IsSample,
    IReadOnlyList<LabItem> Items, IReadOnlyList<LabStepItem> Steps, uint Version);

public enum LabView { ToCollect, AwaitingResults, ToReview, ToRelease }

/// <param name="Outside">Results that are low or high.</param>
/// <param name="NotChecked">Results in words or without a range, which a person has to read.</param>
public sealed record LabWorkItem(
    Guid Id, Guid PatientId, string Patient, string ClinicId, LabPriority Priority, DateTimeOffset OrderedAt, string Reviewer, IReadOnlyList<string> Tests, int ResultsIn, int Outside, int NotChecked);

public sealed record LabWork(IReadOnlyList<LabWorkItem> Items, int Total, int PageSize);

/// <param name="Id">Made by the screen, so a repeated click cannot order twice.</param>
/// <param name="ReviewerId">Null means the doctor who is ordering.</param>
public sealed record LabOrderRequest(
    Guid Id, Guid SiteId, Guid? ConsultationId, Guid? ReviewerId, LabPriority Priority,
    [property: MaxLength(300)] string? Reason,
    [property: MinLength(1, ErrorMessage = "Choose at least one test."), MaxLength(20)] IReadOnlyList<Guid> TestIds);

/// <param name="Version">The version on the screen, so nobody acts on something they have not seen.</param>
public sealed record LabStepRequest(uint Version);

public sealed record LabResultRequest(
    Guid ItemId, decimal? Value, [property: MaxLength(500)] string? Text, [property: MaxLength(200)] string? CorrectionReason) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // The database would round anything longer without saying so.
        if (Value is { } v && (Math.Abs(v) >= 100_000_000 || v != Math.Round(v, 4))) yield return new("Enter a number with at most 4 decimal places.", [nameof(Value)]);
    }
}

public sealed record LabResultsRequest([property: MinLength(1, ErrorMessage = "Enter at least one result."), MaxLength(20)] IReadOnlyList<LabResultRequest> Results, uint Version);

public sealed record LabNoteRequest([property: MaxLength(1000)] string? Note, uint Version);

public sealed record LabCancelRequest([property: Required(ErrorMessage = "Enter a reason."), MaxLength(200)] string Reason, uint Version);

public static class LabEndpoints
{
    private const int PageSize = 25;

    public static void MapLabs(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/lab-tests", async (ClinicDb db, CancellationToken ct) =>
                TypedResults.Ok(await db.LabTests.Where(t => t.IsActive).OrderBy(t => t.Name)
                    .Select(t => new LabTestItem(t.Id, t.Name, t.Unit, t.Low, t.High, t.IsSample)).ToListAsync(ct)))
            .WithTags("Labs").Requires(Permission.LabsRead);
        app.MapGet("/api/labs", Work).WithTags("Labs").Requires(Permission.LabsRead);

        var patient = app.MapGroup("/api/patients/{patientId:guid}/labs").WithTags("Labs");
        patient.MapGet("", List).Requires(Permission.LabsRead);
        patient.MapPost("", Order).Requires(Permission.LabsWrite);
        patient.MapPost("/{id:guid}/collect", (Guid patientId, Guid id, LabStepRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            StepAsync(patientId, id, request.Version, o => o.Collect(current.RequiredUserId, records.Now), db, records, ct)).Requires(Permission.LabsWrite);
        patient.MapPost("/{id:guid}/results", Enter).Requires(Permission.LabsWrite);
        patient.MapPost("/{id:guid}/cancel", (Guid patientId, Guid id, LabCancelRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            StepAsync(patientId, id, request.Version, o => o.Cancel(request.Reason.Trim(), current.RequiredUserId, records.Now), db, records, ct)).Requires(Permission.LabsWrite);
        patient.MapPost("/{id:guid}/review", (Guid patientId, Guid id, LabNoteRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            StepAsync(patientId, id, request.Version, o => o.Review(request.Note.Clean(), current.RequiredUserId, records.Now), db, records, ct)).Requires(Permission.LabsRelease);
        patient.MapPost("/{id:guid}/release", (Guid patientId, Guid id, LabNoteRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            StepAsync(patientId, id, request.Version, o => o.Release(request.Note.Clean(), current.RequiredUserId, records.Now), db, records, ct)).Requires(Permission.LabsRelease);
    }

    private static IQueryable<LabOrder> Full(ClinicDb db) =>
        db.LabOrders.Include(o => o.Items).ThenInclude(i => i.Results).Include(o => o.Steps).AsSplitQuery();

    /// <summary>What is waiting at a site, urgent first and then oldest first.</summary>
    private static async Task<Results<Ok<LabWork>, NotFound, ValidationProblem>> Work(
        Guid siteId, LabView view, int page, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (page is < 1 or > 10_000) return Input.Invalid("page", "Choose a page.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var status = view switch
        {
            LabView.ToCollect => LabStatus.Ordered, LabView.AwaitingResults => LabStatus.Collected, LabView.ToReview => LabStatus.Resulted, _ => LabStatus.Reviewed,
        };
        var patients = records.Visible();
        var waiting = db.LabOrders.Where(o => o.SiteId == siteId && o.Status == status && patients.Any(p => p.Id == o.PatientId));
        var total = await waiting.CountAsync(ct);
        var found = await waiting.AsNoTracking().AsSplitQuery().Include(o => o.Items).ThenInclude(i => i.Results)
            .OrderByDescending(o => o.Priority == LabPriority.Urgent).ThenBy(o => o.OrderedAt).ThenBy(o => o.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);

        var ids = found.Select(o => o.PatientId).Distinct().ToList();
        var people = await db.Patients.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var names = await NamesAsync(db, found.Select(o => o.ReviewerId), ct);
        // This list says what was tested, so it counts as looking at each of these records.
        db.AuditViews("Lab list", ids);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new LabWork(
            [.. found.Select(o => new LabWorkItem(
                o.Id, o.PatientId, $"{people[o.PatientId].LastName}, {people[o.PatientId].FirstName}", people[o.PatientId].ClinicId, o.Priority, o.OrderedAt, names[o.ReviewerId],
                [.. o.Items.Select(i => i.Test).Order()], o.Items.Count(i => i.Current is not null), o.Items.Count(i => i.Current?.Flag is LabFlag.Low or LabFlag.High),
                o.Items.Count(i => i.Current?.Flag is LabFlag.NotChecked)))],
            total, PageSize));
    }

    private static async Task<Results<Ok<List<LabOrderResponse>>, NotFound>> List(Guid patientId, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Labs", ct) is null) return TypedResults.NotFound();
        var orders = await Full(db).AsNoTracking().Where(o => o.PatientId == patientId).OrderByDescending(o => o.OrderedAt).ThenBy(o => o.Id).ToListAsync(ct);
        var testIds = orders.SelectMany(o => o.Items).Select(i => i.TestId).Distinct().ToList();
        var tests = await db.LabTests.AsNoTracking().Where(t => testIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var sites = await db.Sites.ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var names = await NamesAsync(db, orders.SelectMany(o => (IEnumerable<Guid>)[o.ReviewerId, .. o.Steps.Select(s => s.By), .. o.Items.SelectMany(i => i.Results).Select(r => r.EnteredBy)]), ct);

        PreviousResult? Before(LabOrder order, LabOrderItem item) => (
            from o in orders
            where o.OrderedAt < order.OrderedAt
            from i in o.Items
            where i.TestId == item.TestId && i.Current is { Value: not null } r && r.Unit == tests[item.TestId].Unit
            select new PreviousResult(i.Current!.Value!.Value, o.OrderedAt)).FirstOrDefault();

        return TypedResults.Ok(orders.Select(o => new LabOrderResponse(
            o.Id, sites[o.SiteId], names[o.ReviewerId], o.Priority, o.Reason, o.Status, o.OrderedAt, o.Items.Any(i => tests[i.TestId].IsSample),
            [.. o.Items.OrderBy(i => i.Test).Select(i => new LabItem(i.Id, i.Test, tests[i.TestId].Unit,
                [.. i.Results.OrderByDescending(r => r.Number).Select(r => new LabResultItem(
                    r.Value, r.Text, r.Unit, r.Low, r.High, r.Flag, names[r.EnteredBy], r.EnteredAt, r.CorrectionReason))], Before(o, i)))],
            [.. o.Steps.OrderBy(s => s.Number).Select(s => new LabStepItem(s.Status, names[s.By], s.At, s.Note))], o.Version)).ToList());
    }

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem, ProblemHttpResult>> Order(
        Guid patientId, LabOrderRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        if (await db.LabOrders.AnyAsync(o => o.Id == request.Id && o.PatientId == patientId && o.Steps.Any(s => s.Number == 1 && s.By == current.UserId), ct))
            return TypedResults.Ok(request.Id);

        var siteId = request.SiteId;
        if (request.ConsultationId is { } visit)
        {
            // A visit happened at one site, whichever one the screen is showing.
            var at = await (from c in db.Consultations where c.Id == visit && c.PatientId == patientId join a in db.Appointments on c.AppointmentId equals a.Id select (Guid?)a.SiteId)
                .SingleOrDefaultAsync(ct);
            if (at is null) return Input.Invalid("consultationId", "This consultation belongs to someone else.");
            siteId = at.Value;
        }
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId && s.IsActive, ct)) return Input.Invalid("siteId", "Choose a site you work at.");
        var reviewerId = request.ReviewerId ?? current.RequiredUserId;
        if (!await db.Users.AnyAsync(u => u.Id == reviewerId && u.Role == Role.Doctor && u.IsActive && db.StaffSites.Any(s => s.UserId == u.Id && s.SiteId == siteId), ct))
            return Input.Invalid("reviewerId", "Choose a doctor who works at this site.");
        // The order opens the record to its reviewer until it is reviewed. So, as with a booking, emergency access is not enough to give that.
        if (!await records.InCare().AnyAsync(p => p.Id == patientId, ct) && !await records.IsInCareOfAsync(reviewerId, patientId, ct))
            return Input.Invalid("reviewerId", "This patient is not in your care. Choose their own doctor to review the results, or ask reception to assign one.");
        var tests = await db.LabTests.Where(t => request.TestIds.Contains(t.Id) && t.IsActive).ToListAsync(ct);
        if (tests.Count != request.TestIds.Count) return Input.Invalid("testIds", "Choose each test once from the list.");

        var order = LabOrder.Place(request.Id, patientId, siteId, request.ConsultationId, reviewerId, request.Priority, request.Reason.Clean(), tests, current.RequiredUserId, records.Now);
        order.Steps[0].KeepsRecordOpen = await records.IsLastingAsync(patientId, ct);
        db.Add(order);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(request.Id);
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Enter(
        Guid patientId, Guid id, LabResultsRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var ids = request.Results.Select(r => r.ItemId).ToList();
        var tests = await db.LabTests.Where(t => db.Set<LabOrderItem>().Any(i => i.TestId == t.Id && ids.Contains(i.Id))).ToDictionaryAsync(t => t.Id, ct);
        return await StepAsync(patientId, id, request.Version, order =>
        {
            var items = order.Items.ToDictionary(i => i.Id);
            if (ids.Distinct().Count() != ids.Count || !ids.TrueForAll(items.ContainsKey)) return "These results do not match the tests on this order.";
            return order.Enter([.. request.Results.Select(r => new NewResult(items[r.ItemId], tests[items[r.ItemId].TestId], r.Value, r.Text.Clean(), r.CorrectionReason.Clean()))],
                current.RequiredUserId, records.Now);
        }, db, records, ct);
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> StepAsync(
        Guid patientId, Guid id, uint version, Func<LabOrder, string?> step, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null
            || await Full(db).SingleOrDefaultAsync(o => o.Id == id && o.PatientId == patientId, ct) is not { } order) return TypedResults.NotFound();
        db.Expect(order, version);
        var (before, status) = (order.Steps.Count, order.Status);
        if (step(order) is { } problem) return TypedResults.Problem(problem, statusCode: StatusCodes.Status409Conflict);
        // A correction puts a finished order back to its reviewer and so opens the record again, which emergency access must not do.
        if (status is LabStatus.Reviewed or LabStatus.Released && order.Status is LabStatus.Resulted && !await records.InCare().AnyAsync(p => p.Id == patientId, ct))
            return TypedResults.Problem("These results were already reviewed, and this patient is not in your care. Ask their doctor to correct them.", statusCode: StatusCodes.Status409Conflict);
        var isLasting = await records.IsLastingAsync(patientId, ct);
        foreach (var added in order.Steps.Skip(before)) added.KeepsRecordOpen = isLasting;
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static Task<Dictionary<Guid, string>> NamesAsync(ClinicDb db, IEnumerable<Guid> people, CancellationToken ct)
    {
        var ids = people.Distinct().ToList();
        return db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
    }
}
