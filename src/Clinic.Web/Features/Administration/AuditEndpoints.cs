using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Administration;

/// <param name="ClinicId">One patient's history, such as C-001001.</param>
public sealed record AuditSearch(DateOnly From, DateOnly To, Guid? UserId, [property: MaxLength(60)] string? Action, [property: MaxLength(12)] string? ClinicId, [property: Range(1, 100_000)] int Page);

/// <param name="Person">Null for the system itself, and for someone who was never identified.</param>
/// <param name="Subject">What kind of record it was, or which part of one.</param>
/// <param name="Staff">The member of staff whose access this gave, moved or took away.</param>
/// <param name="Fields">Names of what changed. The log never holds the values.</param>
public sealed record AuditItem(long Id, DateTimeOffset At, string? Person, Role? Role, string Action, string? Subject, string? Patient, string? ClinicId, string? Staff, IReadOnlyList<string> Fields);

public sealed record AuditPage(IReadOnlyList<AuditItem> Items, int Total, int PageSize);

public static class AuditEndpoints
{
    private const int PageSize = 50;
    private const int MostDays = 366;

    /// <summary>A POST, so that nothing about a patient appears in an address or an access log.</summary>
    public static void MapAudit(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/audit/search", Search).WithTags("Administration").Requires(Permission.AuditRead);

    private static async Task<Results<Ok<AuditPage>, ValidationProblem>> Search(AuditSearch request, ClinicDb db, CancellationToken ct)
    {
        if (request.To < request.From) return Input.Invalid("to", "The last day must not be before the first.");
        if (request.To.DayNumber - request.From.DayNumber >= MostDays) return Input.Invalid("to", "Choose a year or less.");
        Guid? patient = null;
        if (request.ClinicId.Clean() is { } id)
        {
            var digits = id.StartsWith("C-", StringComparison.OrdinalIgnoreCase) ? id[2..] : id;
            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || await db.Patients.Where(p => p.ClinicNumber == number).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct) is not { } found)
                return Input.Invalid("clinicId", "No patient has this clinic ID.");
            patient = found;
        }

        // Reading the log is itself logged, before anything is shown.
        db.Audit(AuditActions.Viewed, "Audit log", patient, patient);
        await db.SaveChangesAsync(ct);

        var (from, to, action) = (ClinicTime.StartOf(request.From), ClinicTime.StartOf(request.To.AddDays(1)), request.Action.Clean());
        var events = db.AuditEvents.AsNoTracking().Where(e => e.At >= from && e.At < to
            && (request.UserId == null || e.UserId == request.UserId) && (action == null || e.Action == action) && (patient == null || e.PatientId == patient));
        var total = await events.CountAsync(ct);
        var page = await (from e in events
                          join u in db.Users on e.UserId equals u.Id into users
                          from u in users.DefaultIfEmpty()
                          join p in db.Patients on e.PatientId equals p.Id into patients
                          from p in patients.DefaultIfEmpty()
                          orderby e.Id descending
                          select new { Event = e, Staff = db.Users.Where(s => s.Id == e.SubjectUserId).Select(s => s.DisplayName).FirstOrDefault(), Person = u == null ? null : u.DisplayName, First = p == null ? null : p.FirstName, Last = p == null ? null : p.LastName, Number = p == null ? (int?)null : p.ClinicNumber })
            .Skip((request.Page - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        return TypedResults.Ok(new AuditPage(
            [.. page.Select(x => new AuditItem(x.Event.Id, x.Event.At, x.Person, x.Event.Role, x.Event.Action, x.Event.RecordType,
                x.Last is null ? null : $"{x.Last}, {x.First}", x.Number is { } n ? $"C-{n:D6}" : null, x.Staff, x.Event.Fields))], total, PageSize));
    }
}
