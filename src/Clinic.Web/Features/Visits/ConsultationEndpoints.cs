using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Visits;

public sealed record AmendmentItem(string Author, DateTimeOffset At, string Text, string Reason);

public sealed record NoteItem(
    Guid Id, NoteType Type, string Author, bool IsMine, string? History, string? Examination, string? Assessment, string? Plan, string? Advice,
    DateTimeOffset UpdatedAt, DateTimeOffset? SignedAt, IReadOnlyList<AmendmentItem> Amendments, uint Version);

/// <param name="CanRemove">Only the person who recorded it or who runs the visit can take it off.</param>
public sealed record DiagnosisItem(Guid Id, string Description, string? Code, Certainty Certainty, string RecordedBy, bool CanRemove);

public sealed record ConsultationResponse(
    Guid Id, Guid PatientId, Guid AppointmentId, string Clinician, bool IsMine, string? Reason, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt,
    IReadOnlyList<NoteItem> Notes, IReadOnlyList<DiagnosisItem> Diagnoses, bool CanChangeDiagnoses);

/// <param name="Version">Null for the first save.</param>
public sealed record NoteRequest(
    [property: MaxLength(ClinicalNote.MaxSection)] string? History,
    [property: MaxLength(ClinicalNote.MaxSection)] string? Examination,
    [property: MaxLength(ClinicalNote.MaxSection)] string? Assessment,
    [property: MaxLength(ClinicalNote.MaxSection)] string? Plan,
    [property: MaxLength(ClinicalNote.MaxSection)] string? Advice,
    uint? Version);

public sealed record NoteSaved(Guid Id, uint Version, DateTimeOffset UpdatedAt);

/// <param name="Diagnoses">The ones on the screen. Signing locks them, so the author must have seen exactly these.</param>
public sealed record SignRequest(uint Version, IReadOnlyList<Guid> Diagnoses);

public sealed record AmendmentRequest(
    [property: Required(ErrorMessage = "Enter the correction or addition."), MaxLength(4000)] string Text,
    [property: Required(ErrorMessage = "Enter why the note needs it."), MaxLength(200)] string Reason);

public sealed record DiagnosisRequest(
    [property: Required(ErrorMessage = "Enter a diagnosis."), MaxLength(200)] string Description,
    [property: MaxLength(30)] string? Code, Certainty Certainty);

public static class ConsultationEndpoints
{
    public static void MapConsultations(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/appointments/{id:guid}/start", Start).WithTags("Consultations").Requires(Permission.NotesRead);

        var visits = app.MapGroup("/api/consultations/{id:guid}").WithTags("Consultations");
        visits.MapGet("", Get).Requires(Permission.NotesRead);
        visits.MapPost("/complete", Complete).Requires(Permission.NotesRead);
        visits.MapPost("/diagnoses", AddDiagnosis).Requires(Permission.MedicalNotesWrite);
        visits.MapDelete("/diagnoses/{diagnosisId:guid}", RemoveDiagnosis).Requires(Permission.MedicalNotesWrite);
        // Separate addresses, because each role may write only its own kind of note.
        visits.MapPut("/notes/medical", (Guid id, NoteRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            SaveDraft(NoteType.Medical, id, request, db, records, current, ct)).Requires(Permission.MedicalNotesWrite);
        visits.MapPut("/notes/nursing", (Guid id, NoteRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
            SaveDraft(NoteType.Nursing, id, request, db, records, current, ct)).Requires(Permission.NursingNotesWrite);

        // Only the author can do these, which is stricter than any permission.
        var notes = app.MapGroup("/api/notes/{id:guid}").WithTags("Consultations");
        notes.MapPost("/sign", Sign).Requires(Permission.NotesRead);
        notes.MapPost("/amendments", Amend).Requires(Permission.NotesRead);
    }

    private static async Task<Results<Ok<Guid>, NotFound, ProblemHttpResult>> Start(
        Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var sites = db.SitesFor(current).Select(s => s.Id);
        var patients = records.Visible().Select(p => p.Id);
        if (await db.Appointments.SingleOrDefaultAsync(a => a.Id == id && sites.Contains(a.SiteId) && patients.Contains(a.PatientId), ct) is not { } appointment)
        {
            if (await db.Appointments.Where(a => a.Id == id).Select(a => (Guid?)a.PatientId).SingleOrDefaultAsync(ct) is { } refused) await records.RefusedAsync(refused, "Change", ct);
            return TypedResults.NotFound();
        }
        if (appointment.ClinicianId != current.UserId && current.Role is not Role.Doctor)
            return Conflict("Only the clinician who is booked, or a doctor, can start this consultation.");
        if (appointment.MoveTo(AppointmentStatus.InConsultation, current.RequiredUserId, records.Now) is { } problem)
            return Conflict(appointment.Status is AppointmentStatus.Scheduled ? "Check the patient in first." : problem);

        var consultation = new Consultation
        {
            AppointmentId = id, PatientId = appointment.PatientId, ClinicianId = current.RequiredUserId, StartedAt = records.Now,
        };
        db.Add(consultation);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(consultation.Id);
    }

    private static async Task<Results<Ok<ConsultationResponse>, NotFound>> Get(
        Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var visit = await db.Consultations.AsNoTracking().AsSplitQuery()
            .Include(c => c.Notes).ThenInclude(n => n.Amendments).Include(c => c.Diagnoses).SingleOrDefaultAsync(c => c.Id == id, ct);
        if (visit is null || await records.OpenAsync(visit.PatientId, nameof(Consultation), ct) is null) return TypedResults.NotFound();

        var reason = await db.Appointments.Where(a => a.Id == visit.AppointmentId).Select(a => a.Reason).SingleAsync(ct);
        Guid[] people = [visit.ClinicianId, .. visit.Notes.Select(n => n.AuthorId), .. visit.Diagnoses.Select(d => d.RecordedBy)];
        var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return TypedResults.Ok(new ConsultationResponse(
            visit.Id, visit.PatientId, visit.AppointmentId, names[visit.ClinicianId], visit.ClinicianId == current.UserId, reason, visit.StartedAt, visit.CompletedAt,
            [.. visit.Notes.OrderBy(n => n.Type).ThenBy(n => n.UpdatedAt).Select(n => new NoteItem(
                n.Id, n.Type, names[n.AuthorId], n.AuthorId == current.UserId, n.History, n.Examination, n.Assessment, n.Plan, n.Advice, n.UpdatedAt, n.SignedAt,
                // Only an author can amend, so the author's name is always known here.
                [.. n.Amendments.OrderBy(a => a.At).Select(a => new AmendmentItem(names[n.AuthorId], a.At, a.Text, a.Reason))], n.Version))],
            [.. visit.Diagnoses.OrderBy(d => d.RecordedAt).Select(d => new DiagnosisItem(d.Id, d.Description, d.Code, d.Certainty, names[d.RecordedBy], CanRemove(visit, d, current)))],
            CanChangeDiagnoses(visit)));
    }

    private static async Task<Results<Ok<NoteSaved>, NotFound, ProblemHttpResult>> SaveDraft(
        NoteType type, Guid id, NoteRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await ForChangeAsync(id, db, records, ct) is not { } visit) return TypedResults.NotFound();
        if (visit.CompletedAt is not null) return Conflict("This consultation is finished. Add an amendment to a signed note instead.");

        var note = visit.Notes.Find(n => n.AuthorId == current.UserId);
        if (note is { SignedAt: not null }) return Conflict("This note is signed. Add an amendment instead.");
        if (note is not null && note.Type != type) return Conflict("This note was started in another role, so it can no longer be changed.");
        if (note is null)
        {
            note = new ClinicalNote
            {
                ConsultationId = id, PatientId = visit.PatientId, AuthorId = current.RequiredUserId, Type = type, UpdatedAt = records.Now,
                KeepsRecordOpen = await records.IsLastingAsync(visit.PatientId, ct),
            };
            db.Add(note);
        }
        // A first save without a version must not overwrite a draft written in another window.
        else db.Expect(note, request.Version ?? 0);

        (note.History, note.Examination, note.Assessment, note.Plan, note.Advice, note.UpdatedAt) =
            (request.History.Clean(), request.Examination.Clean(), request.Assessment.Clean(), request.Plan.Clean(), request.Advice.Clean(), records.Now);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.Ok(new NoteSaved(note.Id, note.Version, note.UpdatedAt));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Sign(
        Guid id, SignRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await MineAsync(id, db, records, current, ct) is not { } note) return TypedResults.NotFound();
        // Signs exactly the text the author was looking at.
        db.Expect(note, request.Version);
        var diagnoses = await db.Diagnoses.Where(d => d.ConsultationId == note.ConsultationId).Select(d => d.Id).ToListAsync(ct);
        if (note.Type is NoteType.Medical && !diagnoses.ToHashSet().SetEquals(request.Diagnoses))
            return Conflict("The diagnoses have just been changed. Check them and sign again.");
        if (note.Sign(records.Now) is { } problem) return Conflict(problem);
        db.Audit(AuditActions.NoteSigned, nameof(ClinicalNote), id, note.PatientId);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Amend(
        Guid id, AmendmentRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await MineAsync(id, db, records, current, ct) is not { } note) return TypedResults.NotFound();
        if (note.SignedAt is null) return Conflict("This note is still a draft. Edit it instead.");
        db.Add(new NoteAmendment
        {
            NoteId = id, PatientId = note.PatientId, AuthorId = current.RequiredUserId, At = records.Now,
            Text = request.Text.Trim(), Reason = request.Reason.Trim(),
        });
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Complete(
        Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await ForChangeAsync(id, db, records, ct) is not { } visit) return TypedResults.NotFound();
        if (visit.ClinicianId != current.UserId) return Conflict("Only the clinician who started this consultation can finish it.");
        if (visit.WhyNotComplete() is { } problem) return Conflict(problem);
        var appointment = await db.Appointments.SingleAsync(a => a.Id == visit.AppointmentId, ct);
        if (appointment.MoveTo(AppointmentStatus.Completed, current.RequiredUserId, records.Now) is { } moved) return Conflict(moved);
        visit.CompletedAt = records.Now;
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> AddDiagnosis(
        Guid id, DiagnosisRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await ForChangeAsync(id, db, records, ct) is not { } visit) return TypedResults.NotFound();
        if (!CanChangeDiagnoses(visit)) return Conflict(DiagnosesLocked);
        db.Add(new Diagnosis
        {
            ConsultationId = id, PatientId = visit.PatientId, Description = request.Description.Trim(), Code = request.Code.Clean(),
            Certainty = request.Certainty, RecordedBy = current.RequiredUserId, RecordedAt = records.Now,
        });
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> RemoveDiagnosis(
        Guid id, Guid diagnosisId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await ForChangeAsync(id, db, records, ct) is not { } visit || visit.Diagnoses.Find(d => d.Id == diagnosisId) is not { } diagnosis)
            return TypedResults.NotFound();
        if (!CanChangeDiagnoses(visit)) return Conflict(DiagnosesLocked);
        if (!CanRemove(visit, diagnosis, current)) return Conflict("Only the person who recorded this diagnosis, or who runs the visit, can remove it.");
        db.Remove(diagnosis);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private const string DiagnosesLocked = "The medical note is signed, so its diagnoses cannot change. Add an amendment to the note.";

    private static bool CanChangeDiagnoses(Consultation visit) =>
        visit.CompletedAt is null && !visit.Notes.Any(n => n is { Type: NoteType.Medical, SignedAt: not null });

    private static bool CanRemove(Consultation visit, Diagnosis diagnosis, CurrentUser current) =>
        diagnosis.RecordedBy == current.UserId || visit.ClinicianId == current.UserId;

    /// <summary>Nobody else can change the notes or diagnoses of this visit until <see cref="ClinicDb.SaveAndCommitAsync"/>.</summary>
    private static async Task<Consultation?> ForChangeAsync(Guid id, ClinicDb db, Records records, CancellationToken ct)
    {
        await db.LockConsultationAsync(id, ct);
        if (await db.Consultations.Include(c => c.Notes).Include(c => c.Diagnoses).AsSplitQuery().SingleOrDefaultAsync(c => c.Id == id, ct) is not { } visit) return null;
        if (await records.Visible().AnyAsync(p => p.Id == visit.PatientId, ct)) return visit;
        await records.RefusedAsync(visit.PatientId, "Change", ct);
        return null;
    }

    /// <summary>The caller's own note, if their role may still write that kind. Locks the visit as <see cref="ForChangeAsync"/> does.</summary>
    private static async Task<ClinicalNote?> MineAsync(Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await db.Notes.AsNoTracking().Where(n => n.Id == id).Select(n => new { n.ConsultationId, n.PatientId, n.AuthorId, n.Type }).SingleOrDefaultAsync(ct) is not { } found) return null;
        var mayWrite = PermissionMatrix.Allows(current.Role!.Value, found.Type is NoteType.Medical ? Permission.MedicalNotesWrite : Permission.NursingNotesWrite);
        if (!mayWrite || found.AuthorId != current.UserId || !await records.Visible().AnyAsync(p => p.Id == found.PatientId, ct))
        {
            await records.RefusedAsync(found.PatientId, "Change", ct);
            return null;
        }
        await db.LockConsultationAsync(found.ConsultationId, ct);
        return await db.Notes.SingleAsync(n => n.Id == id, ct);
    }

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}
