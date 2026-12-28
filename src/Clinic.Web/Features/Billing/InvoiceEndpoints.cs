using System.ComponentModel.DataAnnotations;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Features.Patients;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Billing;

/// <param name="Date">When it was issued, or when the draft was started.</param>
/// <param name="Balance">Below zero when the clinic owes the patient.</param>
public sealed record InvoiceItem(
    Guid Id, Guid PatientId, string Patient, string ClinicId, string? Reference, InvoiceStatus Status, bool IsOverdue, DateOnly Date, DateOnly? DueDate, decimal Total, decimal Balance);

/// <param name="Owed">Everything patients owe at this site, whatever the page or filter.</param>
public sealed record InvoicePage(IReadOnlyList<InvoiceItem> Items, int Total, int PageSize, decimal Owed, decimal Overdue);

public sealed record PatientInvoices(IReadOnlyList<InvoiceItem> Items, decimal Owed);

public sealed record InvoiceLineItem(Guid ServiceId, string Description, int Quantity, decimal UnitPrice, decimal? VatPercent, decimal Net);

public sealed record PaymentItem(Guid Id, bool IsRefund, decimal Amount, PaymentMethod Method, string? Reference, string? Reason, DateOnly Date, string RecordedBy);

public sealed record CreditNoteItem(string Reference, decimal Amount, string Reason, DateOnly Date, string IssuedBy);

public sealed record InvoiceDetails(
    InvoiceItem Invoice, string Site, DateOnly? VisitDate, decimal Vat, decimal Paid, decimal Credited, IReadOnlyList<InvoiceLineItem> Lines,
    IReadOnlyList<PaymentItem> Payments, IReadOnlyList<CreditNoteItem> CreditNotes, uint Version);

public sealed record VisitToInvoice(Guid AppointmentId, Guid PatientId, string Patient, string ClinicId, DateOnly Date, string Clinician, AppointmentType Type);

public sealed record VisitsToInvoice(IReadOnlyList<VisitToInvoice> Items, int Total, int PageSize);

public sealed record LineRequest(Guid ServiceId, [property: Range(1, 999, ErrorMessage = "Choose between 1 and 999.")] int Quantity);

/// <param name="Id">Made by the screen, so a repeated click cannot create a second draft.</param>
public sealed record NewInvoiceRequest(
    Guid Id, Guid SiteId, Guid? AppointmentId,
    [property: MinLength(1, ErrorMessage = "Add at least one service."), MaxLength(50)] IReadOnlyList<LineRequest> Lines);

public sealed record DraftRequest([property: MinLength(1, ErrorMessage = "Add at least one service."), MaxLength(50)] IReadOnlyList<LineRequest> Lines, uint Version);

/// <param name="Total">The total on the screen. Nothing is issued if prices have changed since it was shown.</param>
public sealed record IssueInvoiceRequest(decimal Total, uint Version);

[AttributeUsage(AttributeTargets.Property)]
public sealed class AmountAttribute() : ValidationAttribute("Enter an amount in pounds and pence.")
{
    public override bool IsValid(object? value) => value is decimal d and > 0 and <= Invoice.MostAllowed && d == Money.Round(d);
}

public sealed record PaymentRequest(
    Guid Id, [property: Amount] decimal Amount, PaymentMethod Method, [property: MaxLength(60)] string? Reference, DateOnly Date) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Payments are only recorded here. A card number must never be stored.
        if (Reference?.Count(char.IsAsciiDigit) >= 13) yield return new("This looks like a card number. Never enter one here.", [nameof(Reference)]);
    }
}

public sealed record RefundRequest(
    Guid Id, [property: Amount] decimal Amount, PaymentMethod Method, [property: Required(ErrorMessage = "Enter a reason."), MaxLength(200)] string Reason);

public sealed record CreditRequest(Guid Id, [property: Amount] decimal Amount, [property: Required(ErrorMessage = "Enter a reason."), MaxLength(200)] string Reason);

/// <summary>Owed includes refunds that are due, because both need someone to act.</summary>
public enum InvoiceView { Owed, Drafts, All }

public static class InvoiceEndpoints
{
    private const int PageSize = 25;

    public static void MapInvoices(this IEndpointRouteBuilder app)
    {
        var invoices = app.MapGroup("/api/invoices").WithTags("Billing");
        invoices.MapGet("", List).Requires(Permission.InvoicesRead);
        invoices.MapGet("/visits", Visits).Requires(Permission.InvoicesWrite);
        invoices.MapPost("/visits/{appointmentId:guid}/no-charge", DoNotCharge).Requires(Permission.InvoicesWrite);
        invoices.MapGet("/{id:guid}", Get).Requires(Permission.InvoicesRead);
        invoices.MapPut("/{id:guid}", Edit).Requires(Permission.InvoicesWrite);
        invoices.MapDelete("/{id:guid}", Delete).Requires(Permission.InvoicesWrite);
        invoices.MapPost("/{id:guid}/issue", Issue).Requires(Permission.InvoicesWrite);
        invoices.MapPost("/{id:guid}/payments", Pay).Requires(Permission.PaymentsWrite);
        invoices.MapPost("/{id:guid}/refunds", Refund).Requires(Permission.InvoicesWrite);
        invoices.MapPost("/{id:guid}/credit-notes", Credit).Requires(Permission.InvoicesWrite);
        invoices.MapGet("/{id:guid}/print", Print).Requires(Permission.InvoicesRead);

        var patient = app.MapGroup("/api/patients/{patientId:guid}/invoices").WithTags("Billing");
        patient.MapGet("", ForPatient).Requires(Permission.InvoicesRead);
        patient.MapPost("", Create).Requires(Permission.InvoicesWrite);
    }

    /// <summary>Invoices from the sites this person works at. A closed site still counts, because its debts remain.</summary>
    private static IQueryable<Invoice> Mine(ClinicDb db, Records records, CurrentUser current)
    {
        var (patients, isAdmin, me) = (records.Visible(), current.Role is Role.Admin, current.UserId);
        return db.Invoices.Where(i => patients.Any(p => p.Id == i.PatientId) && (isAdmin || db.StaffSites.Any(s => s.SiteId == i.SiteId && s.UserId == me)));
    }

    private static async Task<Results<Ok<InvoicePage>, NotFound, ValidationProblem>> List(
        Guid siteId, InvoiceView view, int? number, int page, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (page is < 1 or > 10_000) return Input.Invalid("page", "Choose a page.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var today = records.Today;
        var all = Mine(db, records, current).Where(i => i.SiteId == siteId);
        var owing = all.Where(i => i.IssuedAt != null && i.Total - i.Credited - i.Paid > 0);
        var owed = await owing.SumAsync(i => i.Total - i.Credited - i.Paid, ct);
        var overdue = await owing.Where(i => i.DueDate < today).SumAsync(i => i.Total - i.Credited - i.Paid, ct);

        var found = number is { } n ? all.Where(i => i.Number == n)
            : view switch
            {
                InvoiceView.Owed => all.Where(i => i.IssuedAt != null && i.Total - i.Credited - i.Paid != 0),
                InvoiceView.Drafts => all.Where(i => i.IssuedAt == null),
                _ => all,
            };
        // The oldest debt first. Otherwise the newest invoice first.
        found = view is InvoiceView.Owed ? found.OrderBy(i => i.DueDate).ThenBy(i => i.Number) : found.OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id);
        var total = await found.CountAsync(ct);
        var items = await Items(found.Skip((page - 1) * PageSize).Take(PageSize), db, today, ct);
        db.AuditViews("Invoice list", items.Select(i => i.PatientId));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new InvoicePage(items, total, PageSize, owed, overdue));
    }

    private static async Task<List<InvoiceItem>> Items(IQueryable<Invoice> invoices, ClinicDb db, DateOnly today, CancellationToken ct)
    {
        var found = await invoices.AsNoTracking().ToListAsync(ct);
        var ids = found.Select(i => i.PatientId).ToList();
        var patients = await db.Patients.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        return [.. found.Select(i => Item(i, patients[i.PatientId], today))];
    }

    private static InvoiceItem Item(Invoice i, Patient p, DateOnly today) => new(
        i.Id, p.Id, $"{p.LastName}, {p.FirstName}", p.ClinicId, i.Reference, i.Status, i.IsOverdue(today), ClinicTime.Date(i.IssuedAt ?? i.CreatedAt), i.DueDate, i.Total, i.Balance);

    private static async Task<Results<Ok<PatientInvoices>, NotFound>> ForPatient(
        Guid patientId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Invoices", ct) is null) return TypedResults.NotFound();
        var items = await Items(Mine(db, records, current).Where(i => i.PatientId == patientId).OrderByDescending(i => i.CreatedAt), db, records.Today, ct);
        return TypedResults.Ok(new PatientInvoices(items, items.Where(i => i.Status is not InvoiceStatus.Draft && i.Balance > 0).Sum(i => i.Balance)));
    }

    /// <summary>Finished visits with no invoice, oldest first.</summary>
    private static async Task<Results<Ok<VisitsToInvoice>, NotFound, ValidationProblem>> Visits(
        Guid siteId, int page, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (page is < 1 or > 10_000) return Input.Invalid("page", "Choose a page.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var waiting = db.Appointments.Where(a => a.SiteId == siteId && a.Status == AppointmentStatus.Completed
            && !db.NoCharges.Any(n => n.AppointmentId == a.Id)
            && !db.Invoices.Any(i => i.AppointmentId == a.Id && (i.IssuedAt == null || i.Credited < i.Total || i.Total == 0)));
        var total = await waiting.CountAsync(ct);
        var found = await (from a in waiting
                           join p in records.Visible() on a.PatientId equals p.Id
                           join u in db.Users on a.ClinicianId equals u.Id
                           orderby a.Start, a.Id
                           select new { a, p, u.DisplayName }).AsNoTracking().Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        db.AuditViews("Visits to invoice", found.Select(x => x.p.Id));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new VisitsToInvoice(
            [.. found.Select(x => new VisitToInvoice(x.a.Id, x.p.Id, $"{x.p.LastName}, {x.p.FirstName}", x.p.ClinicId, ClinicTime.Date(x.a.Start), x.DisplayName, x.a.Type))],
            total, PageSize));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DoNotCharge(
        Guid appointmentId, ReasonRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var sites = db.SitesFor(current).Select(s => s.Id);
        if (await db.Appointments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == appointmentId && sites.Contains(a.SiteId), ct) is not { } visit) return TypedResults.NotFound();
        if (visit.Status is not AppointmentStatus.Completed) return Conflict("This visit is not finished.");
        if (await db.Invoices.AnyAsync(i => i.AppointmentId == appointmentId, ct)) return Conflict("This visit already has an invoice.");
        db.Add(new NoCharge { AppointmentId = appointmentId, PatientId = visit.PatientId, Reason = request.Reason.Trim(), By = current.RequiredUserId, At = records.Now });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem, ProblemHttpResult>> Create(
        Guid patientId, NewInvoiceRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == request.SiteId && s.IsActive, ct)) return Input.Invalid("siteId", "Choose a site you work at.");
        if (await Mine(db, records, current).AnyAsync(i => i.Id == request.Id && i.PatientId == patientId, ct)) return TypedResults.Ok(request.Id);
        if (request.AppointmentId is { } visit && !await db.Appointments.AnyAsync(a => a.Id == visit && a.PatientId == patientId && a.SiteId == request.SiteId
                && (a.Status == AppointmentStatus.Completed || a.Status == AppointmentStatus.DidNotAttend), ct))
            return Input.Invalid("appointmentId", "Choose a finished visit by this patient at this site.");

        var (lines, problem) = await PricedAsync(request.Lines, db, ct);
        if (problem is not null) return problem;
        var invoice = new Invoice { Id = request.Id, PatientId = patientId, SiteId = request.SiteId, AppointmentId = request.AppointmentId, CreatedAt = records.Now };
        if (invoice.SetLines(lines) is { } refused) return Conflict(refused);
        db.Add(invoice);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(invoice.Id);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Edit(
        Guid id, DraftRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await Mine(db, records, current).Include(i => i.Lines).SingleOrDefaultAsync(i => i.Id == id, ct) is not { } invoice) return TypedResults.NotFound();
        var (lines, problem) = await PricedAsync(request.Lines, db, ct);
        if (problem is not null) return problem;
        if (invoice.SetLines(lines) is { } refused) return Conflict(refused);
        Claim(db, invoice, request.Version);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Makes the save check the version even when only the lines changed and the total stayed the same.</summary>
    private static void Claim(ClinicDb db, Invoice invoice, uint version)
    {
        db.Expect(invoice, version);
        db.Entry(invoice).Property(i => i.Total).IsModified = true;
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Delete(
        Guid id, uint version, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await Mine(db, records, current).Include(i => i.Lines).SingleOrDefaultAsync(i => i.Id == id, ct) is not { } invoice) return TypedResults.NotFound();
        if (invoice.IssuedAt is not null) return Conflict("An issued invoice cannot be deleted. Use a credit note.");
        db.Expect(invoice, version);
        db.Remove(invoice);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Issue(
        Guid id, IssueInvoiceRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await Mine(db, records, current).Include(i => i.Lines).SingleOrDefaultAsync(i => i.Id == id, ct) is not { } invoice) return TypedResults.NotFound();
        if (invoice.IssuedAt is not null) return Conflict("This invoice has already been issued.");
        var services = await ServicesOf(invoice, db, ct);
        if (services.Values.FirstOrDefault(s => !s.IsActive) is { } gone) return Conflict($"{gone.Name} is no longer offered. Edit the draft and remove it.");
        if (invoice.SetLines(Current(invoice, services)) is { } refused) return Conflict(refused);
        if (invoice.Total != request.Total) return Conflict("Prices have changed since you opened this draft. Reload to see the new total.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // The lines first: the database locks them as soon as the invoice is issued.
        Claim(db, invoice, request.Version);
        await db.SaveChangesAsync(ct);
        if (invoice.Issue(await NextNumberAsync(db, db.Invoices.Select(i => i.Number), ct), current.RequiredUserId, records.Now, current.Settings.InvoiceDaysToPay) is { } problem) return Conflict(problem);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>One at a time, so the numbers have no gaps and no repeats. The lock ends with the transaction.</summary>
    private static async Task<int> NextNumberAsync(ClinicDb db, IQueryable<int?> numbers, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(7001)", ct);
        return (await numbers.MaxAsync(ct) ?? 0) + 1;
    }

    private static Task<Dictionary<Guid, Service>> ServicesOf(Invoice invoice, ClinicDb db, CancellationToken ct)
    {
        var ids = invoice.Lines.Select(l => l.ServiceId).ToList();
        return db.Services.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
    }

    /// <summary>The same services and quantities at today's prices.</summary>
    private static List<(Service, int)> Current(Invoice invoice, Dictionary<Guid, Service> services) =>
        [.. invoice.Lines.OrderBy(l => l.Position).Select(l => (services[l.ServiceId], l.Quantity))];

    private static async Task<(List<(Service, int)> Lines, ValidationProblem? Problem)> PricedAsync(IReadOnlyList<LineRequest> lines, ClinicDb db, CancellationToken ct)
    {
        var ids = lines.Select(l => l.ServiceId).ToList();
        var services = await db.Services.AsNoTracking().Where(s => ids.Contains(s.Id) && s.IsActive).ToDictionaryAsync(s => s.Id, ct);
        return lines.All(l => services.ContainsKey(l.ServiceId))
            ? ([.. lines.Select(l => (services[l.ServiceId], l.Quantity))], null)
            : ([], Input.Invalid("lines", "Choose services from the list."));
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Pay(
        Guid id, PaymentRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await WithMoney(id, db, records, current, ct) is not { } invoice) return TypedResults.NotFound();
        if (invoice.Payments.Exists(p => p.Id == request.Id)) return TypedResults.NoContent();
        if (invoice.IssuedAt is { } issued && request.Date < ClinicTime.Date(issued) || request.Date > records.Today)
            return Input.Invalid("date", "Choose a date from the day of the invoice until today.");
        return await Save(db, invoice.Pay(new Payment
        {
            Id = request.Id, InvoiceId = id, PatientId = invoice.PatientId, Amount = request.Amount, IsRefund = false, Method = request.Method,
            Reference = request.Reference.Clean(), Date = request.Date, RecordedBy = current.RequiredUserId, RecordedAt = records.Now,
        }), ct);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Refund(
        Guid id, RefundRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await WithMoney(id, db, records, current, ct) is not { } invoice) return TypedResults.NotFound();
        if (invoice.Payments.Exists(p => p.Id == request.Id)) return TypedResults.NoContent();
        return await Save(db, invoice.Refund(new Payment
        {
            Id = request.Id, InvoiceId = id, PatientId = invoice.PatientId, Amount = request.Amount, IsRefund = true, Method = request.Method,
            Reason = request.Reason.Trim(), Date = records.Today, RecordedBy = current.RequiredUserId, RecordedAt = records.Now,
        }), ct);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Credit(
        Guid id, CreditRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await WithMoney(id, db, records, current, ct) is not { } invoice) return TypedResults.NotFound();
        if (invoice.CreditNotes.Exists(c => c.Id == request.Id)) return TypedResults.NoContent();
        var number = await NextNumberAsync(db, db.Set<CreditNote>().Select(c => (int?)c.Number), ct);
        if (invoice.Credit(request.Id, number, request.Amount, request.Reason.Trim(), current.RequiredUserId, records.Now) is { } problem) return Conflict(problem);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Two people cannot pay the same balance: saving fails if the invoice changed after it was read here.</summary>
    private static Task<Invoice?> WithMoney(Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
        Mine(db, records, current).Include(i => i.Payments).Include(i => i.CreditNotes).AsSplitQuery().SingleOrDefaultAsync(i => i.Id == id, ct);

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> Save(ClinicDb db, string? problem, CancellationToken ct)
    {
        if (problem is not null) return Conflict(problem);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Opens the record, which logs the view.</summary>
    private static async Task<(Invoice Invoice, Patient Patient)?> OpenAsync(Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var invoice = await Mine(db, records, current).AsNoTracking().Include(i => i.Lines).Include(i => i.Payments).Include(i => i.CreditNotes).AsSplitQuery()
            .SingleOrDefaultAsync(i => i.Id == id, ct);
        return invoice is not null && await records.OpenAsync(invoice.PatientId, nameof(Invoice), ct) is { } patient ? (invoice, patient) : null;
    }

    private static async Task<Results<Ok<InvoiceDetails>, NotFound>> Get(Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await OpenAsync(id, db, records, current, ct) is not var (invoice, patient)) return TypedResults.NotFound();
        // A draft always shows today's prices. They are fixed when it is issued.
        if (invoice.IssuedAt is null) invoice.SetLines(Current(invoice, await ServicesOf(invoice, db, ct)));
        var site = await db.Sites.Where(s => s.Id == invoice.SiteId).Select(s => s.Name).SingleAsync(ct);
        var visit = await db.Appointments.Where(a => a.Id == invoice.AppointmentId).Select(a => (DateTimeOffset?)a.Start).SingleOrDefaultAsync(ct);
        var people = invoice.Payments.Select(p => p.RecordedBy).Concat(invoice.CreditNotes.Select(c => c.IssuedBy)).ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return TypedResults.Ok(new InvoiceDetails(
            Item(invoice, patient, records.Today), site, visit is { } v ? ClinicTime.Date(v) : null, invoice.Vat, invoice.Paid, invoice.Credited,
            [.. invoice.Lines.OrderBy(l => l.Position).Select(l => new InvoiceLineItem(l.ServiceId, l.Description, l.Quantity, l.UnitPrice, l.VatPercent, l.Net))],
            [.. invoice.Payments.OrderBy(p => p.RecordedAt).Select(p => new PaymentItem(p.Id, p.IsRefund, p.Amount, p.Method, p.Reference, p.Reason, p.Date, names[p.RecordedBy]))],
            [.. invoice.CreditNotes.OrderBy(c => c.Number).Select(c => new CreditNoteItem(c.Reference, c.Amount, c.Reason, ClinicTime.Date(c.At), names[c.IssuedBy]))],
            invoice.Version));
    }

    private static async Task<Results<FileContentHttpResult, NotFound, ProblemHttpResult>> Print(
        Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await OpenAsync(id, db, records, current, ct) is not var (invoice, patient)) return TypedResults.NotFound();
        if (invoice.IssuedAt is null) return Conflict("Issue the invoice before printing it.");
        var site = await db.Sites.AsNoTracking().SingleAsync(s => s.Id == invoice.SiteId, ct);
        db.Audit(AuditActions.Printed, nameof(Invoice), id, invoice.PatientId);
        await db.SaveChangesAsync(ct);
        return TypedResults.File(InvoicePdf.Create(invoice, patient, site), "application/pdf", $"{invoice.Reference}.pdf");
    }

    /// <summary>For the patient's own copy. The caller must already know that this issued invoice is theirs.</summary>
    public static async Task<FileContentHttpResult> PrintAsync(Guid id, ClinicDb db, CancellationToken ct)
    {
        var invoice = await db.Invoices.AsNoTracking().AsSplitQuery().Include(i => i.Lines).Include(i => i.Payments).Include(i => i.CreditNotes).SingleAsync(i => i.Id == id, ct);
        var patient = await db.Patients.AsNoTracking().SingleAsync(p => p.Id == invoice.PatientId, ct);
        var site = await db.Sites.AsNoTracking().SingleAsync(s => s.Id == invoice.SiteId, ct);
        db.Audit(AuditActions.Printed, nameof(Invoice), id, invoice.PatientId);
        await db.SaveChangesAsync(ct);
        return TypedResults.File(InvoicePdf.Create(invoice, patient, site), "application/pdf", $"{invoice.Reference}.pdf");
    }

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}
