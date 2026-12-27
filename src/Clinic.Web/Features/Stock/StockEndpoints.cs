using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Medicines;
using Clinic.Domain.Stock;
using Clinic.Web.Data;
using Clinic.Web.Features.Medicines;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Stock;

public sealed record StockBatchItem(Guid Id, string Number, DateOnly ExpiresOn, bool IsExpired, bool IsExpiringSoon, int Quantity, uint Version);

/// <param name="Usable">Everything that has not expired.</param>
/// <param name="Batches">Those with something left, soonest to expire first.</param>
public sealed record StockListItem(
    Guid Id, string Medicine, bool IsSample, string Unit, int ReorderAt, int Usable, bool IsLow, IReadOnlyList<StockBatchItem> Batches, uint Version);

/// <param name="Patient">Null when it was not for a patient, and for people who may not open that patient's record.</param>
public sealed record StockMovementItem(
    Guid Id, DateTimeOffset At, MovementType Type, string Batch, int Change, int Balance, string Reason, string By, bool IsForPatient, Guid? PatientId, string? Patient);

public sealed record NewStockRequest(
    Guid SiteId, Guid MedicationId, [property: Required(ErrorMessage = "Enter what is counted."), MaxLength(30)] string Unit,
    [property: Range(0, StockItem.MostAllowed, ErrorMessage = "Enter a number from 0.")] int ReorderAt);

public sealed record ReorderRequest([property: Range(0, StockItem.MostAllowed, ErrorMessage = "Enter a number from 0.")] int ReorderAt, uint Version);

/// <param name="Id">Made by the screen, so a repeated click cannot add the delivery twice. The same goes for every movement.</param>
public sealed record ReceiptRequest(
    Guid Id, [property: Required(ErrorMessage = "Enter the batch number."), MaxLength(40)] string BatchNumber, DateOnly ExpiresOn,
    [property: Range(1, StockItem.MostAllowed, ErrorMessage = "Enter how many.")] int Quantity,
    [property: Required(ErrorMessage = "Enter where it came from."), MaxLength(200)] string Reason);

/// <param name="Quantity">How many went. For a count, how many are really there.</param>
/// <param name="Version">The version on the screen. A count is refused if anything moved since.</param>
public sealed record MovementRequest(
    Guid Id, MovementType Type, [property: Range(0, StockItem.MostAllowed, ErrorMessage = "Enter how many.")] int Quantity,
    [property: Required(ErrorMessage = "Enter a reason."), MaxLength(200)] string Reason, uint Version);

/// <param name="IssuedBefore">How many this prescription has had from stock already, at any site.</param>
public sealed record SupplyOption(string Medicine, string Prescribed, string Unit, int IssuedBefore, IReadOnlyList<StockBatchItem> Batches);

public sealed record SupplyRequest(Guid Id, Guid BatchId, [property: Range(1, StockItem.MostAllowed, ErrorMessage = "Enter how many.")] int Quantity);

public static class StockEndpoints
{
    public static void MapStock(this IEndpointRouteBuilder app)
    {
        var stock = app.MapGroup("/api/stock").WithTags("Stock");
        stock.MapGet("", List).Requires(Permission.StockRead);
        stock.MapGet("/{id:guid}/movements", Movements).Requires(Permission.StockRead);
        stock.MapPost("", Add).Requires(Permission.StockWrite);
        stock.MapPut("/{id:guid}", Change).Requires(Permission.StockWrite);
        stock.MapPost("/{id:guid}/receipts", Receive).Requires(Permission.StockWrite);
        stock.MapPost("/batches/{id:guid}/movements", Move).Requires(Permission.StockWrite);

        var supply = app.MapGroup("/api/patients/{patientId:guid}/prescriptions/{id:guid}/stock").WithTags("Stock");
        supply.MapGet("", SupplyOptions).Requires(Permission.StockWrite);
        supply.MapPost("", Supply).Requires(Permission.StockWrite);
    }

    private static StockBatchItem Item(StockBatch b, DateOnly today, CurrentUser current) => new(b.Id, b.Number, b.ExpiresOn, b.IsExpired(today), b.IsExpiringSoon(today, current.Settings.StockExpiringDays), b.Quantity, b.Version);

    // ponytail: everything a site keeps in one answer. Add paging when a site keeps more than a few hundred medicines.
    private static async Task<Results<Ok<List<StockListItem>>, NotFound>> List(Guid siteId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var today = records.Today;
        var found = await db.StockItems.AsNoTracking().Include(i => i.Batches.Where(b => b.Quantity > 0)).Where(i => i.SiteId == siteId)
            .Join(db.Medications, i => i.MedicationId, m => m.Id, (i, m) => new { i, m }).ToListAsync(ct);
        return TypedResults.Ok(found.OrderBy(x => x.m.FullName, StringComparer.OrdinalIgnoreCase).Select(x => new StockListItem(
            x.i.Id, x.m.FullName, x.m.IsSample, x.i.Unit, x.i.ReorderAt, x.i.Usable(today), x.i.IsLow(today),
            [.. x.i.Batches.OrderBy(b => b.ExpiresOn).ThenBy(b => b.Number).Select(b => Item(b, today, current))], x.i.Version)).ToList());
    }

    /// <summary>The newest 200. Patients are named only to clinicians who may open their records.</summary>
    private static async Task<Results<Ok<List<StockMovementItem>>, NotFound>> Movements(Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (!await Mine(db, current).AnyAsync(i => i.Id == id, ct)) return TypedResults.NotFound();
        var isClinical = PermissionMatrix.Allows(current.Role!.Value, Permission.PrescriptionsRead);
        var visible = records.Visible();
        var found = await (from m in db.Set<StockMovement>()
                           join b in db.Set<StockBatch>() on m.BatchId equals b.Id
                           join u in db.Users on m.By equals u.Id
                           where b.ItemId == id
                           orderby m.At descending, m.Id
                           select new
                           {
                               m, b.Number, u.DisplayName,
                               Patient = isClinical ? visible.Where(p => db.Prescriptions.Any(x => x.Id == m.PrescriptionId && x.PatientId == p.Id)).FirstOrDefault() : null,
                           }).AsNoTracking().Take(200).ToListAsync(ct);
        foreach (var patient in found.Select(x => x.Patient?.Id).OfType<Guid>().Distinct()) db.Audit(AuditActions.Viewed, "Stock history", patient, patient);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(found.Select(x => new StockMovementItem(x.m.Id, x.m.At, x.m.Type, x.Number, x.m.Change, x.m.Balance, x.m.Reason, x.DisplayName,
            x.m.PrescriptionId is not null, x.Patient?.Id, x.Patient is { } p ? $"{p.LastName}, {p.FirstName}" : null)).ToList());
    }

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem>> Add(NewStockRequest request, ClinicDb db, CurrentUser current, CancellationToken ct)
    {
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == request.SiteId && s.IsActive, ct)) return TypedResults.NotFound();
        if (!await db.Medications.AnyAsync(m => m.Id == request.MedicationId && m.IsActive, ct)) return Input.Invalid("medicationId", "Choose a medicine from the list.");
        var item = new StockItem { SiteId = request.SiteId, MedicationId = request.MedicationId, Unit = request.Unit.Trim(), ReorderAt = request.ReorderAt };
        db.Add(item);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(item.Id);
    }

    private static async Task<Results<NoContent, NotFound>> Change(Guid id, ReorderRequest request, ClinicDb db, CurrentUser current, CancellationToken ct)
    {
        if (await Mine(db, current).SingleOrDefaultAsync(i => i.Id == id, ct) is not { } item) return TypedResults.NotFound();
        db.Expect(item, request.Version);
        item.ReorderAt = request.ReorderAt;
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Receive(
        Guid id, ReceiptRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await Mine(db, current).Include(i => i.Batches).SingleOrDefaultAsync(i => i.Id == id, ct) is not { } item) return TypedResults.NotFound();
        if (await IsDoneAsync(request.Id, db, current, ct)) return TypedResults.NoContent();
        if (request.ExpiresOn > records.Today.AddYears(20)) return Input.Invalid("expiresOn", "Check the expiry date.");
        if (item.Receive(request.Id, request.BatchNumber.Trim(), request.ExpiresOn, request.Quantity, request.Reason.Trim(), current.RequiredUserId, records.Now) is { } problem)
            return Conflict(problem);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Move(
        Guid id, MovementRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await BatchAsync(id, db, current, ct) is not { } batch) return TypedResults.NotFound();
        if (await IsDoneAsync(request.Id, db, current, ct)) return TypedResults.NoContent();
        if (request.Type is MovementType.Received) return Input.Invalid("type", "Record a delivery with its batch number and expiry date.");
        // Setting a number is only right for what the person saw. Taking some away is right whatever happened since.
        if (request.Type is MovementType.Counted) db.Expect(batch, request.Version);
        if (batch.Move(request.Id, request.Type, request.Quantity, request.Reason.Trim(), current.RequiredUserId, records.Now) is { } problem) return Conflict(problem);
        // A count that finds the right number changes nothing else, but must still check the version.
        db.Entry(batch).Property(b => b.Quantity).IsModified = true;
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>What this site has for a prescription, soonest to expire first. Expired batches are left out.</summary>
    private static async Task<Results<Ok<List<SupplyOption>>, NotFound>> SupplyOptions(
        Guid patientId, Guid id, Guid? siteId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Medicines", ct) is null || !await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)
            || await db.Prescriptions.AsNoTracking().Include(p => p.Items).SingleOrDefaultAsync(p => p.Id == id && p.PatientId == patientId, ct) is not { } prescription)
            return TypedResults.NotFound();
        var today = records.Today;
        var medicines = prescription.Items.Select(i => i.MedicationId).ToList();
        var stock = await db.StockItems.AsNoTracking().Include(i => i.Batches.Where(b => b.Quantity > 0 && b.ExpiresOn >= today))
            .Where(i => i.SiteId == siteId && medicines.Contains(i.MedicationId)).ToDictionaryAsync(i => i.MedicationId, ct);
        var issued = await Issued(db).Where(x => x.PrescriptionId == id).GroupBy(x => x.MedicationId).Select(g => new { g.Key, Total = g.Sum(x => x.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        return TypedResults.Ok(prescription.Items.OrderBy(i => i.Medicine).Select(i => new SupplyOption(
            i.Medicine, i.Quantity, stock.GetValueOrDefault(i.MedicationId)?.Unit ?? "", issued.GetValueOrDefault(i.MedicationId),
            stock.TryGetValue(i.MedicationId, out var item) ? [.. item.Batches.OrderBy(b => b.ExpiresOn).ThenBy(b => b.Number).Select(b => Item(b, today, current))] : [])).ToList());
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Supply(
        Guid patientId, Guid id, SupplyRequest request, ClinicDb db, Records records, CurrentUser current, IMedicationSafetyProvider safety, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is not { } patient
            || await PrescriptionEndpoints.Full(db).SingleOrDefaultAsync(p => p.Id == id && p.PatientId == patientId, ct) is not { } prescription
            || await BatchAsync(request.BatchId, db, current, ct) is not { } batch) return TypedResults.NotFound();
        if (await IsDoneAsync(request.Id, db, current, ct)) return TypedResults.NoContent();
        if (!prescription.IsCurrent(records.Today)) return Conflict("This prescription is not current. A doctor must prescribe again.");
        var medicine = await db.StockItems.Where(i => i.Id == batch.ItemId).Select(i => i.MedicationId).SingleAsync(ct);
        if (!prescription.Items.Any(i => i.MedicationId == medicine)) return Conflict("This batch is not a medicine on this prescription.");
        // The last chance to notice an allergy recorded after it was prescribed.
        if (await PrescriptionEndpoints.WhyUnsafeNowAsync(patient, prescription, db, records, safety, ct) is { } unsafeNow) return Conflict(unsafeNow);

        if (batch.Move(request.Id, MovementType.Issued, request.Quantity, "Given to a patient", current.RequiredUserId, records.Now, id) is { } problem) return Conflict(problem);
        db.Audit(AuditActions.MedicineIssued, nameof(Prescription), id, patientId);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Everything given to patients from stock.</summary>
    public static IQueryable<IssuedStock> Issued(ClinicDb db) =>
        from m in db.Set<StockMovement>()
        join b in db.Set<StockBatch>() on m.BatchId equals b.Id
        join i in db.StockItems on b.ItemId equals i.Id
        where m.PrescriptionId != null
        select new IssuedStock { PrescriptionId = m.PrescriptionId!.Value, MedicationId = i.MedicationId, Quantity = -m.Change, Unit = i.Unit, Batch = b.Number, By = m.By, At = m.At };

    private static IQueryable<StockItem> Mine(ClinicDb db, CurrentUser current)
    {
        var sites = db.SitesFor(current).Select(s => s.Id);
        return db.StockItems.Where(i => sites.Contains(i.SiteId));
    }

    private static Task<StockBatch?> BatchAsync(Guid id, ClinicDb db, CurrentUser current, CancellationToken ct)
    {
        var items = Mine(db, current).Select(i => i.Id);
        return db.Set<StockBatch>().SingleOrDefaultAsync(b => b.Id == id && items.Contains(b.ItemId), ct);
    }

    private static Task<bool> IsDoneAsync(Guid movementId, ClinicDb db, CurrentUser current, CancellationToken ct) =>
        db.Set<StockMovement>().AnyAsync(m => m.Id == movementId && m.By == current.UserId, ct);

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}

public sealed class IssuedStock
{
    public required Guid PrescriptionId { get; init; }
    public required Guid MedicationId { get; init; }
    public required int Quantity { get; init; }
    public required string Unit { get; init; }
    public required string Batch { get; init; }
    public required Guid By { get; init; }
    public required DateTimeOffset At { get; init; }
}
