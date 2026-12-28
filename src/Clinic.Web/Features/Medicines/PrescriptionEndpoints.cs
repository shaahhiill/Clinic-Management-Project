using System.ComponentModel.DataAnnotations;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Medicines;
using Clinic.Domain.Patients;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Stock;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Medicines;

public sealed record MedicationItem(Guid Id, string Name, bool IsSample);

public sealed record PrescriptionItemResponse(
    string Medicine, string Dose, string Frequency, string Route, int? DurationDays, string Quantity, string? Instructions, IReadOnlyList<string> OverrideReasons);

public sealed record SupplyItem(string Medicine, int Quantity, string Unit, string Batch, string By, DateTimeOffset At);

/// <param name="WhyNoRepeat">Null when it can be issued again now.</param>
/// <param name="Supplies">What was given to the patient from the clinic's own stock.</param>
public sealed record PrescriptionResponse(
    Guid Id, string Prescriber, DateTimeOffset IssuedAt, bool IsCurrent, string? CancelReason, int RepeatsAllowed, int RepeatsIssued, DateOnly? ReviewDate,
    string? WhyNoRepeat, IReadOnlyList<PrescriptionItemResponse> Items, IReadOnlyList<SupplyItem> Supplies);

public sealed record SafetyCheckRequest([property: MinLength(1), MaxLength(20)] Guid[] MedicationIds);

public sealed record SafetyCheckResponse(AllergyStatus AllergyStatus, SafetyReport Report);

public sealed record PrescriptionItemRequest(
    Guid MedicationId,
    [property: Required(ErrorMessage = "Enter a dose."), MaxLength(100)] string Dose,
    [property: Required(ErrorMessage = "Enter how often."), MaxLength(100)] string Frequency,
    [property: Required(ErrorMessage = "Enter how it is taken."), MaxLength(40)] string Route,
    [property: Range(1, 365, ErrorMessage = "Choose between 1 and 365 days.")] int? DurationDays,
    [property: Required(ErrorMessage = "Enter a quantity."), MaxLength(60)] string Quantity,
    [property: MaxLength(300)] string? Instructions);

public sealed record OverrideRequest(Guid MedicationId, Guid AllergyId, [property: MaxLength(500)] string Reason);

/// <param name="Id">Made by the screen. Sending the same one twice issues it once.</param>
/// <param name="Items">A list, not an array: .NET skips the rules of types it only finds inside an array. ValidationTests guards this.</param>
/// <param name="AcceptedInteractions">The warnings that the doctor was shown and chose to go on with. One that appeared since must be shown first.</param>
public sealed record IssueRequest(
    Guid Id, Guid? ConsultationId,
    [property: MinLength(1, ErrorMessage = "Add at least one medicine."), MaxLength(20)] IReadOnlyList<PrescriptionItemRequest> Items,
    [property: Range(0, Prescription.MaxRepeats, ErrorMessage = "Choose between 0 and 12 repeats.")] int RepeatsAllowed,
    DateOnly? ReviewDate, IReadOnlyList<OverrideRequest> Overrides, IReadOnlyList<InteractionWarning> AcceptedInteractions) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (RepeatsAllowed > 0 && ReviewDate is null) yield return new("Repeats need a review date.", [nameof(ReviewDate)]);
        if (Items.DistinctBy(i => i.MedicationId).Count() != Items.Count) yield return new("The same medicine is listed twice.", [nameof(Items)]);
    }
}

/// <param name="Number">The repeat the doctor meant to issue, so a repeated click cannot issue the next one too.</param>
public sealed record RepeatRequest(int Number);

public static class PrescriptionEndpoints
{
    public static void MapPrescriptions(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/medications", async (ClinicDb db, CancellationToken ct) =>
                TypedResults.Ok((await db.Medications.AsNoTracking().Where(m => m.IsActive).OrderBy(m => m.Name).ThenBy(m => m.Strength).ToListAsync(ct))
                    .Select(m => new MedicationItem(m.Id, m.FullName, m.IsSample)).ToList()))
            .WithTags("Prescriptions").Requires(Permission.PrescriptionsRead);

        var patient = app.MapGroup("/api/patients/{patientId:guid}/prescriptions").WithTags("Prescriptions");
        patient.MapGet("", List).Requires(Permission.PrescriptionsRead);
        patient.MapPost("/check", Check).Requires(Permission.PrescriptionsWrite).AllowsDemo();
        patient.MapPost("", Issue).Requires(Permission.PrescriptionsWrite);
        patient.MapPost("/{id:guid}/repeats", IssueRepeat).Requires(Permission.PrescriptionsWrite);
        patient.MapPost("/{id:guid}/cancel", Cancel).Requires(Permission.PrescriptionsWrite);
        patient.MapGet("/{id:guid}/print", Print).Requires(Permission.PrescriptionsRead);
    }

    public static IQueryable<Prescription> Full(ClinicDb db) =>
        db.Prescriptions.Include(p => p.Items).ThenInclude(i => i.Overrides).Include(p => p.Repeats).AsSplitQuery();

    private static async Task<Results<Ok<List<PrescriptionResponse>>, NotFound>> List(Guid patientId, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Medicines", ct) is null) return TypedResults.NotFound();
        var today = records.Today;
        var all = await Full(db).AsNoTracking().Where(p => p.PatientId == patientId).OrderByDescending(p => p.IssuedAt).ToListAsync(ct);
        var ids = all.Select(p => p.Id).ToList();
        var supplies = (await StockEndpoints.Issued(db).Where(s => ids.Contains(s.PrescriptionId)).OrderBy(s => s.At).ToListAsync(ct)).ToLookup(s => s.PrescriptionId);
        var people = all.Select(p => p.PrescriberId).Concat(supplies.SelectMany(s => s).Select(s => s.By)).Distinct().ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return TypedResults.Ok(all.Select(p => new PrescriptionResponse(
            p.Id, names[p.PrescriberId], p.IssuedAt, p.IsCurrent(today), p.CancelReason, p.RepeatsAllowed, p.Repeats.Count, p.ReviewDate, p.WhyNoRepeat(today),
            [.. p.Items.OrderBy(i => i.Medicine).Select(i => new PrescriptionItemResponse(i.Medicine, i.Dose, i.Frequency, i.Route, i.DurationDays, i.Quantity,
                i.Instructions, [.. i.Overrides.Select(o => $"{o.Allergy}. Prescribed because: {o.Reason}")]))],
            [.. supplies[p.Id].Select(s => new SupplyItem(p.Items.First(i => i.MedicationId == s.MedicationId).Medicine, s.Quantity, s.Unit, s.Batch, names[s.By], s.At))])).ToList());
    }

    private static async Task<Results<Ok<SafetyCheckResponse>, NotFound, ValidationProblem>> Check(
        Guid patientId, SafetyCheckRequest request, ClinicDb db, Records records, IMedicationSafetyProvider safety, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Safety check", ct) is not { } patient) return TypedResults.NotFound();
        if (await MedicinesAsync(request.MedicationIds, db, ct) is not { } medicines) return Unknown();
        return TypedResults.Ok(new SafetyCheckResponse(patient.AllergyStatus, await CheckAsync(patient, medicines, null, db, records, safety, ct)));
    }

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem, ProblemHttpResult>> Issue(
        Guid patientId, IssueRequest request, ClinicDb db, Records records, CurrentUser current, IMedicationSafetyProvider safety, CancellationToken ct)
    {
        // Two prescriptions at the same moment would each miss the other in the safety check.
        if (await records.ForChangeAsync(patientId, ct, isLocked: true) is not { } patient) return TypedResults.NotFound();
        if (await db.Prescriptions.AnyAsync(p => p.Id == request.Id && p.PatientId == patientId && p.PrescriberId == current.UserId, ct))
            return TypedResults.Ok(request.Id);
        if (request.ReviewDate <= records.Today) return Input.Invalid("reviewDate", "Choose a date in the future.");
        if (request.ConsultationId is { } visit && !await db.Consultations.AnyAsync(c => c.Id == visit && c.PatientId == patientId, ct))
            return Input.Invalid("consultationId", "This consultation belongs to someone else.");
        if (await MedicinesAsync([.. request.Items.Select(i => i.MedicationId)], db, ct) is not { } medicines) return Unknown();

        // Checked again here, whatever the screen showed. The record may have changed since.
        if (patient.AllergyStatus is AllergyStatus.NotRecorded)
            return Conflict("Ask about allergies and record the answer before prescribing.");
        var report = await CheckAsync(patient, medicines, null, db, records, safety, ct);
        string? ReasonFor(AllergyMatch match) =>
            request.Overrides.FirstOrDefault(o => o.MedicationId == match.MedicationId && o.AllergyId == match.AllergyId)?.Reason.Clean();
        if (report.Allergies.FirstOrDefault(m => ReasonFor(m) is null) is { } blocked)
            return Input.Invalid("overrides", $"{blocked.Medicine} matches a recorded allergy ({blocked.Allergy}). Enter a reason or choose something else.");
        if (report.Interactions.Except(request.AcceptedInteractions).Any())
            return Input.Invalid("acceptedInteractions", "Read the interaction warnings first. There may be a new one.");

        var now = records.Now;
        var prescription = new Prescription
        {
            Id = request.Id, PatientId = patientId, PrescriberId = current.RequiredUserId, ConsultationId = request.ConsultationId, IssuedAt = now,
            RepeatsAllowed = request.RepeatsAllowed, ReviewDate = request.ReviewDate,
        };
        foreach (var line in request.Items)
        {
            var item = new PrescriptionItem
            {
                PrescriptionId = prescription.Id, PatientId = patientId, MedicationId = line.MedicationId, Medicine = medicines.Single(m => m.Id == line.MedicationId).FullName,
                Dose = line.Dose.Trim(), Frequency = line.Frequency.Trim(), Route = line.Route.Trim(), DurationDays = line.DurationDays,
                Quantity = line.Quantity.Trim(), Instructions = line.Instructions.Clean(),
            };
            item.Overrides.AddRange(report.Allergies.Where(m => m.MedicationId == line.MedicationId).Select(m => new AllergyOverride
            {
                ItemId = item.Id, PatientId = patientId, AllergyId = m.AllergyId, Allergy = m.Allergy, Reason = ReasonFor(m)!, DoctorId = current.RequiredUserId, At = now,
            }));
            prescription.Items.Add(item);
        }
        db.Add(prescription);
        if (report.Interactions.Count > 0) db.Audit(AuditActions.InteractionAccepted, nameof(Prescription), prescription.Id, patientId);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.Ok(prescription.Id);
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> IssueRepeat(
        Guid patientId, Guid id, RepeatRequest request, ClinicDb db, Records records, CurrentUser current, IMedicationSafetyProvider safety, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct, isLocked: true) is not { } patient
            || await Full(db).SingleOrDefaultAsync(p => p.Id == id && p.PatientId == patientId, ct) is not { } prescription) return TypedResults.NotFound();
        if (prescription.WhyNoRepeat(records.Today) is { } problem) return Conflict(problem);
        if (request.Number != prescription.Repeats.Count + 1) return Conflict("This repeat has already been issued. Reload to see it.");

        if (await WhyUnsafeNowAsync(patient, prescription, db, records, safety, ct) is { } unsafeNow) return Conflict(unsafeNow);

        db.Add(new RepeatIssue { PrescriptionId = id, PatientId = patientId, Number = request.Number, IssuedBy = current.RequiredUserId, At = records.Now });
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Allergies may have been added since it was first prescribed. Null when nothing new matches.</summary>
    public static async Task<string?> WhyUnsafeNowAsync(
        Patient patient, Prescription prescription, ClinicDb db, Records records, IMedicationSafetyProvider safety, CancellationToken ct)
    {
        if (patient.AllergyStatus is AllergyStatus.NotRecorded) return "Ask about allergies and record the answer first.";
        var ids = prescription.Items.Select(i => i.MedicationId).ToList();
        var medicines = await db.Medications.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        var report = await CheckAsync(patient, medicines, prescription.Id, db, records, safety, ct);
        return report.Allergies.FirstOrDefault(m => !prescription.Items.Any(i => i.MedicationId == m.MedicationId && i.Overrides.Any(o => o.AllergyId == m.AllergyId))) is { } match
            ? $"{match.Medicine} matches an allergy recorded later ({match.Allergy}). Cancel this prescription and review the patient."
            : null;
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Cancel(
        Guid patientId, Guid id, ReasonRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct, isLocked: true) is null
            || await db.Prescriptions.SingleOrDefaultAsync(p => p.Id == id && p.PatientId == patientId, ct) is not { } prescription) return TypedResults.NotFound();
        if (prescription.Cancel(request.Reason.Trim(), current.RequiredUserId, records.Now) is { } problem) return Conflict(problem);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<FileContentHttpResult, NotFound>> Print(
        Guid patientId, Guid id, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Prescription", ct) is not { } patient
            || await Full(db).AsNoTracking().SingleOrDefaultAsync(p => p.Id == id && p.PatientId == patientId, ct) is not { } prescription) return TypedResults.NotFound();
        var prescriber = await db.Users.AsNoTracking().SingleAsync(u => u.Id == prescription.PrescriberId, ct);
        var ids = prescription.Items.Select(i => i.MedicationId).ToList();
        var isSample = await db.Medications.AnyAsync(m => ids.Contains(m.Id) && m.IsSample, ct);
        db.Audit(AuditActions.Printed, nameof(Prescription), id, patientId);
        await db.SaveChangesAsync(ct);
        // The name says nothing about the patient, because downloads stay in the browser's history.
        return TypedResults.File(PrescriptionPdf.Create(prescription, patient, prescriber, isSample), "application/pdf", $"prescription-{id.ToString()[..8]}.pdf");
    }

    /// <summary>Null when any of them is unknown or withdrawn.</summary>
    private static async Task<List<Medication>?> MedicinesAsync(Guid[] ids, ClinicDb db, CancellationToken ct)
    {
        var found = await db.Medications.AsNoTracking().Where(m => ids.Contains(m.Id) && m.IsActive).ToListAsync(ct);
        return found.Count == ids.Distinct().Count() ? found : null;
    }

    private static async Task<SafetyReport> CheckAsync(
        Patient patient, List<Medication> medicines, Guid? except, ClinicDb db, Records records, IMedicationSafetyProvider safety, CancellationToken ct)
    {
        var current = (await Full(db).AsNoTracking().Where(p => p.PatientId == patient.Id && p.Id != except && p.CancelledAt == null).ToListAsync(ct))
            .Where(p => p.IsCurrent(records.Today)).SelectMany(p => p.Items).Select(i => i.MedicationId).Distinct().ToList();
        var taking = await db.Medications.AsNoTracking().Where(m => current.Contains(m.Id)).ToListAsync(ct);
        return await safety.CheckAsync(medicines, taking, [.. patient.Allergies.Where(a => a.EndedAt is null)], ct);
    }

    private static ValidationProblem Unknown() => Input.Invalid("items", "Choose medicines from the list.");

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}
