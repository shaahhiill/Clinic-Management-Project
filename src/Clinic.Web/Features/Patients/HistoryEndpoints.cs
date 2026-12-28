using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Clinic.Domain.Access;
using Clinic.Domain.Patients;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Patients;

public sealed record AllergyRequest(
    [property: Required(ErrorMessage = "Enter what the patient is allergic to."), MaxLength(100)] string Substance,
    [property: Required(ErrorMessage = "Enter what happens."), MaxLength(200)] string Reaction,
    Severity Severity);

public sealed record ReasonRequest([property: Required(ErrorMessage = "Enter a reason."), MaxLength(200)] string Reason);

/// <summary>What the entry said before it was changed.</summary>
public sealed record HistoryEarlier(ConditionStatus Status, string? Notes, string By, DateTimeOffset At);

/// <param name="UpdatedBy">Who wrote it as it is now. Null while it is as first recorded.</param>
/// <param name="Earlier">Newest first.</param>
public sealed record HistoryItem(
    Guid Id, string Condition, int? OnsetYear, ConditionStatus Status, string? Notes, string RecordedBy, DateTimeOffset RecordedAt,
    string? UpdatedBy, DateTimeOffset? UpdatedAt, IReadOnlyList<HistoryEarlier> Earlier, uint Version);

public sealed record HistoryRequest(
    [property: Required(ErrorMessage = "Enter the condition."), MaxLength(200)] string Condition,
    [property: Range(1900, 2100, ErrorMessage = "Enter a year.")] int? OnsetYear,
    ConditionStatus Status,
    [property: MaxLength(2000)] string? Notes);

public sealed record HistoryUpdate(ConditionStatus Status, [property: MaxLength(2000)] string? Notes, uint Version);

public sealed record DocumentItem(Guid Id, string FileName, int Size, string UploadedBy, DateTimeOffset UploadedAt);

public static class HistoryEndpoints
{
    public static void MapPatientHistory(this IEndpointRouteBuilder app)
    {
        var patient = app.MapGroup("/api/patients/{patientId:guid}").WithTags("Patient history");
        patient.MapPost("/allergies", AddAllergy).Requires(Permission.AllergiesWrite);
        patient.MapPost("/allergies/none-known", RecordNoneKnown).Requires(Permission.AllergiesWrite);
        patient.MapPost("/allergies/{id:guid}/end", EndAllergy).Requires(Permission.AllergiesWrite);
        patient.MapGet("/history", GetHistory).Requires(Permission.ClinicalHistoryRead);
        patient.MapPost("/history", AddHistory).Requires(Permission.ClinicalHistoryWrite);
        patient.MapPut("/history/{id:guid}", EditHistory).Requires(Permission.ClinicalHistoryWrite);

        MapDocuments("clinical", DocumentCategory.Clinical, Permission.ClinicalHistoryRead, Permission.ClinicalHistoryWrite);
        MapDocuments("administrative", DocumentCategory.Administrative, Permission.AdminDocumentsRead, Permission.AdminDocumentsWrite);

        // Separate addresses, because different roles may see each kind.
        void MapDocuments(string name, DocumentCategory category, Permission read, Permission write)
        {
            patient.MapGet($"/documents/{name}", (Guid patientId, ClinicDb db, Records records, CancellationToken ct) =>
                ListDocuments(category, patientId, db, records, ct)).Requires(read);
            patient.MapGet($"/documents/{name}/{{id:guid}}", (Guid patientId, Guid id, ClinicDb db, Records records, CancellationToken ct) =>
                Download(category, patientId, id, db, records, ct)).Requires(read);
            patient.MapPost($"/documents/{name}", (Guid patientId, IFormFile file, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
                    Upload(category, patientId, file, db, records, current, ct))
                .Requires(write)
                .WithMetadata(new RequestSizeLimitAttribute(PatientDocument.MaxSize + 100_000))
                .DisableAntiforgery(); // Replaced by the X-Clinic-Request header. See RequestProtection.
        }
    }

    private static async Task<Results<NoContent, NotFound>> AddAllergy(
        Guid patientId, AllergyRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct, isLocked: true) is not { } patient) return TypedResults.NotFound();
        var allergy = new Allergy
        {
            PatientId = patientId, Substance = request.Substance.Trim(), Reaction = request.Reaction.Trim(), Severity = request.Severity,
            RecordedBy = current.RequiredUserId, RecordedAt = records.Now,
        };
        db.Add(allergy);
        patient.Add(allergy);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> RecordNoneKnown(
        Guid patientId, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct, isLocked: true) is not { } patient) return TypedResults.NotFound();
        if (patient.RecordNoKnownAllergies() is { } problem)
            return TypedResults.Problem(problem, statusCode: StatusCodes.Status409Conflict);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> EndAllergy(
        Guid patientId, Guid id, ReasonRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct, isLocked: true) is not { } patient
            || patient.Allergies.SingleOrDefault(a => a.Id == id && a.EndedAt is null) is not { } allergy) return TypedResults.NotFound();
        patient.End(allergy, request.Reason.Trim(), current.RequiredUserId, records.Now);
        await db.SaveAndCommitAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<List<HistoryItem>>, NotFound>> GetHistory(
        Guid patientId, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "History", ct) is null) return TypedResults.NotFound();
        var entries = await db.MedicalHistory.AsNoTracking().Include(h => h.Revisions).Where(h => h.PatientId == patientId)
            .OrderBy(h => h.Status).ThenByDescending(h => h.OnsetYear).ThenByDescending(h => h.RecordedAt).ToListAsync(ct);
        var people = entries.SelectMany(h => (IEnumerable<Guid>)[h.RecordedBy, h.UpdatedBy ?? h.RecordedBy]).Distinct().ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id) || db.Set<HistoryRevision>().Any(r => r.PatientId == patientId && r.By == u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return TypedResults.Ok(entries.Select(h => new HistoryItem(
            h.Id, h.Condition, h.OnsetYear, h.Status, h.Notes, names[h.RecordedBy], h.RecordedAt, h.UpdatedBy is { } by ? names[by] : null, h.UpdatedAt,
            [.. h.Revisions.OrderByDescending(r => r.At).Select(r => new HistoryEarlier(r.Status, r.Notes, names[r.By], r.At))], h.Version)).ToList());
    }

    private static async Task<Results<NoContent, NotFound>> AddHistory(
        Guid patientId, HistoryRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        db.Add(new MedicalHistoryEntry
        {
            PatientId = patientId, Condition = request.Condition.Trim(), OnsetYear = request.OnsetYear, Status = request.Status,
            Notes = request.Notes.Clean(), RecordedBy = current.RequiredUserId, RecordedAt = records.Now,
        });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> EditHistory(
        Guid patientId, Guid id, HistoryUpdate request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null
            || await db.MedicalHistory.SingleOrDefaultAsync(h => h.Id == id && h.PatientId == patientId, ct) is not { } entry)
            return TypedResults.NotFound();
        db.Expect(entry, request.Version);
        if ((entry.Status, entry.Notes) != (request.Status, request.Notes.Clean()))
            entry.Change(request.Status, request.Notes.Clean(), current.RequiredUserId, records.Now);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<List<DocumentItem>>, NotFound>> ListDocuments(
        DocumentCategory category, Guid patientId, ClinicDb db, Records records, CancellationToken ct) =>
        await records.OpenAsync(patientId, $"{category} documents", ct) is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await (from d in db.Documents
                                     where d.PatientId == patientId && d.Category == category
                                     join u in db.Users on d.UploadedBy equals u.Id
                                     orderby d.UploadedAt descending
                                     select new DocumentItem(d.Id, d.FileName, d.Size, u.DisplayName, d.UploadedAt)).ToListAsync(ct));

    private static async Task<Results<FileContentHttpResult, NotFound>> Download(
        DocumentCategory category, Guid patientId, Guid id, ClinicDb db, Records records, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, $"{category} document", ct) is null
            || await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id && d.PatientId == patientId && d.Category == category, ct)
                is not { } document) return TypedResults.NotFound();
        // A file name makes the browser download it. Uploaded content is never shown inside the application.
        return TypedResults.File(document.Content, document.ContentType, PatientDocument.SafeName(document.FileName, document.ContentType));
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> Upload(
        DocumentCategory category, Guid patientId, IFormFile file, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is null) return TypedResults.NotFound();
        if (file.Length is 0 or > PatientDocument.MaxSize) return Input.Invalid("file", "Choose a file of up to 10 MB.");
        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        var content = buffer.ToArray();
        if (PatientDocument.DetectType(content) is not { } type) return Input.Invalid("file", "Only PDF, PNG and JPEG files can be added.");

        db.Add(new PatientDocument
        {
            PatientId = patientId, Category = category, FileName = PatientDocument.SafeName(file.FileName, type), ContentType = type,
            Size = content.Length, Sha256 = SHA256.HashData(content), Content = content,
            UploadedBy = current.RequiredUserId, UploadedAt = records.Now,
        });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}
