using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Labs;
using Clinic.Domain.Medicines;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Features.Billing;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Portal;

public sealed record MyAllergy(string Substance, string Reaction, Severity Severity);

public sealed record MyDetails(
    string Name, DateOnly DateOfBirth, string ClinicId, string? NhsNumber, string? Phone, string? Email, string? Address, AllergyStatus AllergyStatus, IReadOnlyList<MyAllergy> Allergies);

public sealed record MyAppointment(Guid Id, DateOnly Date, TimeOnly Start, AppointmentType Type, AppointmentStatus Status, string Clinician, string Site, string Address, string Phone);

public sealed record MyMedicine(string Medicine, string Dose, string Frequency, string Route, int? DurationDays, string Quantity, string? Instructions);

public sealed record MyPrescription(
    Guid Id, DateOnly IssuedOn, string Prescriber, bool IsCurrent, bool IsSample, int RepeatsLeft, DateOnly? ReviewDate, IReadOnlyList<MyMedicine> Medicines);

public sealed record MyResult(string Test, decimal? Value, string? Text, string? Unit, decimal? Low, decimal? High, LabFlag Flag);

/// <param name="Message">What the doctor wrote for the patient.</param>
public sealed record MyResults(Guid Id, DateOnly OrderedOn, DateOnly ReleasedOn, string ReleasedBy, bool IsSample, string? Message, IReadOnlyList<MyResult> Results);

public sealed record MyInvoice(Guid Id, string Reference, DateOnly IssuedOn, DateOnly DueDate, InvoiceStatus Status, bool IsOverdue, decimal Total, decimal Balance, string Site, string Phone, IReadOnlyList<string> Services);

/// <summary>What patients see of their own record. No address here takes a patient's ID, so there is none to change.</summary>
public static class PortalEndpoints
{
    public static void MapPortal(this IEndpointRouteBuilder app)
    {
        var portal = app.MapGroup("/api/portal").WithTags("Portal");
        portal.MapGet("/details", Details).Requires(Permission.PortalView);
        portal.MapGet("/appointments", Appointments).Requires(Permission.PortalView);
        portal.MapGet("/prescriptions", Prescriptions).Requires(Permission.PortalView);
        portal.MapGet("/results", Results).Requires(Permission.PortalView);
        portal.MapGet("/invoices", Invoices).Requires(Permission.PortalView);
        portal.MapGet("/invoices/{id:guid}/print", PrintInvoice).Requires(Permission.PortalView);
    }

    /// <summary>Logged before anything is read, like every other view. Null when the account has been closed.</summary>
    private static async Task<Guid?> OpenAsync(string part, ClinicDb db, CurrentUser current, CancellationToken ct)
    {
        var patient = await db.PatientAccounts.Where(a => a.UserId == current.UserId && a.EndedAt == null).Select(a => (Guid?)a.PatientId).SingleOrDefaultAsync(ct);
        db.Audit(patient is null ? AuditActions.RecordRefused : AuditActions.Viewed, $"Portal: {part}", patient, patient);
        await db.SaveChangesAsync(ct);
        return patient;
    }

    private static async Task<Results<Ok<MyDetails>, NotFound>> Details(ClinicDb db, PortalDb portal, CurrentUser current, CancellationToken ct)
    {
        if (await OpenAsync("details", db, current, ct) is null) return TypedResults.NotFound();
        // Only the columns named here can be read at all: see the PatientPortal migration.
        var p = await portal.Mine<Patient>().Select(p => new { p.FirstName, p.LastName, p.DateOfBirth, p.ClinicNumber, p.NhsNumber, p.Phone, p.Email, p.Address, p.AllergyStatus }).SingleAsync(ct);
        var allergies = await portal.Mine<Allergy>().OrderBy(a => a.Substance).Select(a => new MyAllergy(a.Substance, a.Reaction, a.Severity)).ToListAsync(ct);
        return TypedResults.Ok(new MyDetails($"{p.FirstName} {p.LastName}", p.DateOfBirth, $"C-{p.ClinicNumber:D6}", p.NhsNumber, p.Phone, p.Email, p.Address, p.AllergyStatus, allergies));
    }

    private static async Task<Results<Ok<List<MyAppointment>>, NotFound>> Appointments(ClinicDb db, PortalDb portal, CurrentUser current, CancellationToken ct)
    {
        if (await OpenAsync("appointments", db, current, ct) is null) return TypedResults.NotFound();
        var found = await (from a in portal.Mine<Appointment>()
                           join u in portal.Mine<User>() on a.ClinicianId equals u.Id
                           join s in portal.Mine<Site>() on a.SiteId equals s.Id
                           orderby a.Start
                           select new { a.Id, a.Start, a.Type, a.Status, u.DisplayName, s.Name, s.Address, s.Phone }).ToListAsync(ct);
        return TypedResults.Ok(found.Select(a =>
        {
            var start = ClinicTime.Local(a.Start);
            return new MyAppointment(a.Id, DateOnly.FromDateTime(start), TimeOnly.FromDateTime(start), a.Type, a.Status, a.DisplayName, a.Name, a.Address, a.Phone);
        }).ToList());
    }

    /// <summary>Cancelled ones are left out: they were wrong, and following one could do harm.</summary>
    private static async Task<Results<Ok<List<MyPrescription>>, NotFound>> Prescriptions(
        ClinicDb db, PortalDb portal, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await OpenAsync("prescriptions", db, current, ct) is null) return TypedResults.NotFound();
        var found = await portal.Mine<Prescription>().Include(p => p.Items).Include(p => p.Repeats).AsSplitQuery().OrderByDescending(p => p.IssuedAt).ToListAsync(ct);
        var names = await NamesAsync(portal, found.Select(p => p.PrescriberId), ct);
        var medicines = found.SelectMany(p => p.Items).Select(i => i.MedicationId).Distinct().ToList();
        var samples = await portal.Mine<Medication>().Where(m => medicines.Contains(m.Id) && m.IsSample).Select(m => m.Id).ToListAsync(ct);
        var today = records.Today;
        return TypedResults.Ok(found.Select(p => new MyPrescription(p.Id, ClinicTime.Date(p.IssuedAt), names[p.PrescriberId], p.IsCurrent(today), p.Items.Any(i => samples.Contains(i.MedicationId)),
            p.WhyNoRepeat(today) is null ? p.RepeatsAllowed - p.Repeats.Count : 0, p.ReviewDate,
            [.. p.Items.OrderBy(i => i.Medicine).Select(i => new MyMedicine(i.Medicine, i.Dose, i.Frequency, i.Route, i.DurationDays, i.Quantity, i.Instructions))])).ToList());
    }

    /// <summary>The database hands over released orders only.</summary>
    private static async Task<Results<Ok<List<MyResults>>, NotFound>> Results(ClinicDb db, PortalDb portal, CurrentUser current, CancellationToken ct)
    {
        if (await OpenAsync("results", db, current, ct) is null) return TypedResults.NotFound();
        var orders = await portal.Mine<LabOrder>().OrderByDescending(o => o.OrderedAt).Select(o => new { o.Id, o.OrderedAt }).ToListAsync(ct);
        var released = (await portal.Mine<LabStep>().Select(s => new { s.OrderId, s.Number, s.At, s.By, s.Note }).ToListAsync(ct)).ToLookup(s => s.OrderId);
        var items = (await portal.Mine<LabOrderItem>().Select(i => new { i.Id, i.OrderId, i.Test, i.TestId }).ToListAsync(ct)).ToLookup(i => i.OrderId);
        var results = (await portal.Mine<LabResult>().ToListAsync(ct)).ToLookup(r => r.ItemId);
        var samples = await portal.Mine<LabTest>().Where(t => t.IsSample).Select(t => t.Id).ToListAsync(ct);
        var names = await NamesAsync(portal, released.SelectMany(s => s).Select(s => s.By), ct);
        return TypedResults.Ok(orders.Select(o =>
        {
            var release = released[o.Id].MaxBy(s => s.Number)!;
            return new MyResults(o.Id, ClinicTime.Date(o.OrderedAt), ClinicTime.Date(release.At), names[release.By], items[o.Id].Any(i => samples.Contains(i.TestId)), release.Note,
                [.. items[o.Id].OrderBy(i => i.Test).Select(i => (i.Test, Result: results[i.Id].MaxBy(r => r.Number)!))
                    .Select(x => new MyResult(x.Test, x.Result.Value, x.Result.Text, x.Result.Unit, x.Result.Low, x.Result.High, x.Result.Flag))]);
        }).ToList());
    }

    private static async Task<Results<Ok<List<MyInvoice>>, NotFound>> Invoices(ClinicDb db, PortalDb portal, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await OpenAsync("invoices", db, current, ct) is null) return TypedResults.NotFound();
        var found = await portal.Mine<Invoice>().Include(i => i.Lines).OrderByDescending(i => i.IssuedAt).ToListAsync(ct);
        var sites = await portal.Mine<Site>().Select(s => new { s.Id, s.Name, s.Phone }).ToDictionaryAsync(s => s.Id, ct);
        return TypedResults.Ok(found.Select(i => new MyInvoice(i.Id, i.Reference!, ClinicTime.Date(i.IssuedAt!.Value), i.DueDate!.Value, i.Status, i.IsOverdue(records.Today), i.Total, i.Balance,
            sites[i.SiteId].Name, sites[i.SiteId].Phone, [.. i.Lines.OrderBy(l => l.Position).Select(l => l.Description)])).ToList());
    }

    private static async Task<Results<FileContentHttpResult, NotFound>> PrintInvoice(Guid id, ClinicDb db, PortalDb portal, CurrentUser current, CancellationToken ct)
    {
        // The portal's own database user decides whether this invoice is theirs. Only then is the document made.
        if (await OpenAsync("invoice", db, current, ct) is null || !await portal.Mine<Invoice>().AnyAsync(i => i.Id == id, ct)) return TypedResults.NotFound();
        return await InvoiceEndpoints.PrintAsync(id, db, ct);
    }

    private static Task<Dictionary<Guid, string>> NamesAsync(PortalDb portal, IEnumerable<Guid> people, CancellationToken ct)
    {
        var ids = people.Distinct().ToList();
        return portal.Mine<User>().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.DisplayName }).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
    }
}
