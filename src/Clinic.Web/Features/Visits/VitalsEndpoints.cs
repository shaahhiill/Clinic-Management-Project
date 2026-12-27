using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Features.Patients;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Visits;

public sealed record VitalsRequest(
    Guid? AppointmentId, int? Systolic, int? Diastolic, int? Pulse, decimal? Temperature, int? BreathingRate, int? OxygenSaturation,
    decimal? WeightKg, decimal? HeightCm) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        (string Field, decimal? Value)[] values =
        [
            (nameof(Systolic), Systolic), (nameof(Diastolic), Diastolic), (nameof(Pulse), Pulse), (nameof(Temperature), Temperature),
            (nameof(BreathingRate), BreathingRate), (nameof(OxygenSaturation), OxygenSaturation), (nameof(WeightKg), WeightKg), (nameof(HeightCm), HeightCm),
        ];
        if (values.All(v => v.Value is null)) yield return new("Enter at least one measurement.", [nameof(Systolic)]);
        foreach (var (field, value) in values)
            if (PossibleVitals.Problem(field, value) is { } problem) yield return new(problem, [field]);
        if (Systolic is null != Diastolic is null) yield return new("Blood pressure needs both numbers.", [Systolic is null ? nameof(Systolic) : nameof(Diastolic)]);
        else if (Systolic <= Diastolic) yield return new("The first number must be higher than the second.", [nameof(Systolic)]);
    }
}

public sealed record VitalsItem(
    Guid Id, int? Systolic, int? Diastolic, int? Pulse, decimal? Temperature, int? BreathingRate, int? OxygenSaturation, decimal? WeightKg,
    decimal? HeightCm, string TakenBy, DateTimeOffset TakenAt, string? WithdrawnReason);

public enum TimelineKind { Consultation, Vitals, Condition, Allergy, Document, Prescription, Labs, Referral, FollowUp }

/// <param name="Lines">What happened, in the words that were recorded.</param>
/// <param name="ConsultationId">Set when there is more to open.</param>
public sealed record TimelineItem(DateTimeOffset At, TimelineKind Kind, string Title, string By, IReadOnlyList<string> Lines, Guid? ConsultationId);

public static class VitalsEndpoints
{
    public static void MapVitalsAndTimeline(this IEndpointRouteBuilder app)
    {
        var patient = app.MapGroup("/api/patients/{patientId:guid}").WithTags("Vitals and timeline");
        patient.MapGet("/vitals", List).Requires(Permission.VitalsRead);
        patient.MapPost("/vitals", Add).Requires(Permission.VitalsWrite);
        patient.MapPost("/vitals/{id:guid}/withdraw", Withdraw).Requires(Permission.VitalsWrite);
        patient.MapGet("/timeline", Timeline).Requires(Permission.NotesRead);
    }

    private static async Task<Results<Ok<List<VitalsItem>>, NotFound>> List(Guid patientId, ClinicDb db, Records records, CancellationToken ct) =>
        await records.OpenAsync(patientId, "Vitals", ct) is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await (from v in db.Vitals
                                     where v.PatientId == patientId
                                     join u in db.Users on v.TakenBy equals u.Id
                                     orderby v.TakenAt descending
                                     select new VitalsItem(v.Id, v.Systolic, v.Diastolic, v.Pulse, v.Temperature, v.BreathingRate, v.OxygenSaturation,
                                         v.WeightKg, v.HeightCm, u.DisplayName, v.TakenAt, v.WithdrawnReason)).Take(100).ToListAsync(ct));

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> Add(
        Guid patientId, VitalsRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        if (request.AppointmentId is { } visit && !await db.Appointments.AnyAsync(a => a.Id == visit && a.PatientId == patientId, ct))
            return Input.Invalid("appointmentId", "This appointment belongs to someone else.");
        db.Add(new VitalSet
        {
            PatientId = patientId, AppointmentId = request.AppointmentId, Systolic = request.Systolic, Diastolic = request.Diastolic, Pulse = request.Pulse,
            Temperature = request.Temperature, BreathingRate = request.BreathingRate, OxygenSaturation = request.OxygenSaturation,
            WeightKg = request.WeightKg, HeightCm = request.HeightCm, TakenBy = current.RequiredUserId, TakenAt = records.Now,
        });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> Withdraw(
        Guid patientId, Guid id, ReasonRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null
            || await db.Vitals.SingleOrDefaultAsync(v => v.Id == id && v.PatientId == patientId && v.WithdrawnAt == null, ct) is not { } vitals)
            return TypedResults.NotFound();
        (vitals.WithdrawnAt, vitals.WithdrawnBy, vitals.WithdrawnReason) = (records.Now, current.RequiredUserId, request.Reason.Trim());
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Everything clinical in one list, newest first. Drafts are named as drafts, and their text is left out.</summary>
    private static async Task<Results<Ok<List<TimelineItem>>, NotFound>> Timeline(Guid patientId, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Timeline", ct) is null) return TypedResults.NotFound();
        var visits = await db.Consultations.AsNoTracking().AsSplitQuery().Where(c => c.PatientId == patientId)
            .Include(c => c.Notes).Include(c => c.Diagnoses).ToListAsync(ct);
        var vitals = await db.Vitals.AsNoTracking().Where(v => v.PatientId == patientId && v.WithdrawnAt == null).ToListAsync(ct);
        var conditions = await db.MedicalHistory.AsNoTracking().Where(h => h.PatientId == patientId).ToListAsync(ct);
        var allergies = await db.Set<Allergy>().AsNoTracking().Where(a => a.PatientId == patientId).ToListAsync(ct);
        var documents = await db.Documents.Where(d => d.PatientId == patientId && d.Category == DocumentCategory.Clinical)
            .Select(d => new { d.FileName, d.UploadedAt, d.UploadedBy }).ToListAsync(ct);

        var prescriptions = await db.Prescriptions.AsNoTracking().Include(p => p.Items).Where(p => p.PatientId == patientId).ToListAsync(ct);
        var labs = await db.LabOrders.AsNoTracking().AsSplitQuery().Include(o => o.Items).ThenInclude(i => i.Results).Include(o => o.Steps)
            .Where(o => o.PatientId == patientId).ToListAsync(ct);

        var referrals = await db.Referrals.AsNoTracking().Where(r => r.PatientId == patientId).ToListAsync(ct);
        var followUps = await db.FollowUps.AsNoTracking().Where(f => f.PatientId == patientId).ToListAsync(ct);

        List<(DateTimeOffset At, TimelineKind Kind, string Title, Guid By, List<string> Lines, Guid? Visit)> items =
        [
            .. visits.Select(c => (c.StartedAt, TimelineKind.Consultation, c.CompletedAt is null ? "Consultation, in progress" : "Consultation", c.ClinicianId, Lines(c), (Guid?)c.Id)),
            .. vitals.Select(v => (v.TakenAt, TimelineKind.Vitals, "Vitals", v.TakenBy, Lines(v), (Guid?)null)),
            .. conditions.Select(h => (h.RecordedAt, TimelineKind.Condition, $"Condition added: {h.Condition}", h.RecordedBy,
                new List<string> { h.OnsetYear is { } year ? $"{h.Status}, since {year}" : $"{h.Status}" }, (Guid?)null)),
            .. allergies.Select(a => (a.RecordedAt, TimelineKind.Allergy, $"Allergy added: {a.Substance}", a.RecordedBy, new List<string> { $"{a.Reaction}, {a.Severity.ToString().ToLowerInvariant()}" }, (Guid?)null)),
            .. allergies.Where(a => a.EndedAt is not null).Select(a => (a.EndedAt!.Value, TimelineKind.Allergy, $"Allergy ended: {a.Substance}", a.EndedBy!.Value, new List<string> { a.EndReason! }, (Guid?)null)),
            .. prescriptions.Select(p => (p.IssuedAt, TimelineKind.Prescription, p.CancelledAt is null ? "Prescription" : "Prescription, later cancelled", p.PrescriberId,
                p.Items.Select(i => $"{i.Medicine}: {i.Dose}, {i.Frequency}").Order().ToList(), (Guid?)null)),
            .. labs.Select(o => (o.OrderedAt, TimelineKind.Labs, o.Status switch
                {
                    LabStatus.Cancelled => "Lab tests, cancelled", LabStatus.Ordered or LabStatus.Collected => "Lab tests, waiting for results",
                    LabStatus.Resulted => "Lab tests, not reviewed yet", _ => "Lab tests",
                }, o.Steps.MinBy(s => s.Number)!.By, o.Items.OrderBy(i => i.Test).Select(Line).ToList(), (Guid?)null)),
            .. referrals.Select(r => (r.WrittenAt, TimelineKind.Referral, r.Status is ReferralStatus.Cancelled ? "Referral, later cancelled" : "Referral", r.AuthorId,
                new List<string> { $"{r.Specialty}, {r.Destination}" }, (Guid?)null)),
            .. followUps.Select(f => (f.CreatedAt, TimelineKind.FollowUp, "Follow-up planned", f.CreatedBy, new List<string> { $"{f.Reason} (due {f.DueOn:dd/MM/yyyy})" }, (Guid?)null)),
            .. followUps.Where(f => f.ClosedAt is not null).Select(f => (f.ClosedAt!.Value, TimelineKind.FollowUp, f.Status is FollowUpStatus.Done ? "Follow-up done" : "Follow-up cancelled",
                f.ClosedBy!.Value, new List<string> { f.Reason, f.Outcome! }, (Guid?)null)),
            .. documents.Select(d => (d.UploadedAt, TimelineKind.Document, $"Document added: {d.FileName}", d.UploadedBy, new List<string>(), (Guid?)null)),
        ];
        var people = items.Select(i => i.By).Distinct().ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        // ponytail: the newest 300 entries. Add paging when a real record outgrows that.
        return TypedResults.Ok(items.OrderByDescending(i => i.At).Take(300)
            .Select(i => new TimelineItem(i.At, i.Kind, i.Title, names[i.By], i.Lines, i.Visit)).ToList());
    }

    private static List<string> Lines(Consultation visit)
    {
        List<string> lines = [.. visit.Diagnoses.OrderBy(d => d.RecordedAt).Select(d => $"Diagnosis: {d.Description} ({d.Certainty.ToString().ToLowerInvariant()})")];
        foreach (var note in visit.Notes.Where(n => n.SignedAt is not null))
        {
            if ((note.Assessment ?? note.History) is { } summary) lines.Add(summary);
            if (note.Plan is { } plan) lines.Add($"Plan: {plan}");
        }
        if (visit.Notes.Any(n => n.SignedAt is null)) lines.Add("Has an unsigned draft note.");
        return lines;
    }

    private static string Line(LabOrderItem item) => item.Current switch
    {
        null => item.Test,
        { Value: { } value } r => string.Create(CultureInfo.InvariantCulture, $"{item.Test}: {value:0.####} {r.Unit}{(r.Flag is LabFlag.Low or LabFlag.High ? $", {r.Flag.ToString().ToLowerInvariant()}" : "")}"),
        var r => $"{item.Test}: {r.Text}",
    };

    private static List<string> Lines(VitalSet v)
    {
        string?[] parts =
        [
            v.Systolic is null ? null : $"BP {v.Systolic}/{v.Diastolic} mmHg", v.Pulse is null ? null : $"pulse {v.Pulse}/min",
            v.Temperature is null ? null : string.Create(CultureInfo.InvariantCulture, $"temperature {v.Temperature:0.0} °C"),
            v.BreathingRate is null ? null : $"breathing {v.BreathingRate}/min", v.OxygenSaturation is null ? null : $"oxygen {v.OxygenSaturation}%",
            v.WeightKg is null ? null : string.Create(CultureInfo.InvariantCulture, $"weight {v.WeightKg:0.0} kg"),
            v.HeightCm is null ? null : string.Create(CultureInfo.InvariantCulture, $"height {v.HeightCm:0.#} cm"),
        ];
        return [string.Join(", ", parts.Where(p => p is not null))];
    }
}
