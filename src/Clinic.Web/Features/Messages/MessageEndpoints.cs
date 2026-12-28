using Clinic.Domain.Access;
using Clinic.Domain.Messages;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Messages;

/// <param name="By">Null when the system sent it by itself.</param>
public sealed record MessageItem(
    Guid Id, Guid PatientId, string Patient, string ClinicId, MessageKind Kind, string Recipient, string Subject, string Body, MessageStatus Status, string? Problem,
    string? By, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);

public sealed record MessagePage(IReadOnlyList<MessageItem> Items, int Total, int PageSize);

/// <param name="WhyNot">Why this patient cannot be emailed, or null.</param>
public sealed record PatientMessages(IReadOnlyList<MessageItem> Items, string? WhyNot);

/// <param name="Id">Made by the screen, so a repeated click cannot send it twice.</param>
public sealed record MessageRequest(Guid Id, Guid SiteId, MessageKind Kind);

public static class MessageEndpoints
{
    private const int PageSize = 25;

    public static void MapMessages(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/messages", List).WithTags("Messages").Requires(Permission.MessagesRead);
        var patient = app.MapGroup("/api/patients/{patientId:guid}/messages").WithTags("Messages");
        patient.MapGet("", ForPatient).Requires(Permission.MessagesRead);
        patient.MapPost("", Send).Requires(Permission.MessagesWrite);
        patient.MapPost("/{id:guid}/try-again", TryAgain).Requires(Permission.MessagesWrite);
    }

    private static async Task<Results<Ok<MessagePage>, NotFound, ValidationProblem>> List(
        Guid siteId, MessageStatus? status, int page, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (page is < 1 or > 10_000) return Input.Invalid("page", "Choose a page.");
        if (!await db.SitesFor(current).AnyAsync(s => s.Id == siteId, ct)) return TypedResults.NotFound();
        var patients = records.Visible();
        var found = db.Messages.Where(m => m.SiteId == siteId && (status == null || m.Status == status) && patients.Any(p => p.Id == m.PatientId));
        var total = await found.CountAsync(ct);
        var items = await Items(found.OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Id).Skip((page - 1) * PageSize).Take(PageSize), db, ct);
        db.AuditViews("Message list", items.Select(m => m.PatientId));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new MessagePage(items, total, PageSize));
    }

    private static async Task<Results<Ok<PatientMessages>, NotFound>> ForPatient(Guid patientId, ClinicDb db, Records records, CancellationToken ct) =>
        await records.OpenAsync(patientId, "Messages", ct) is not { } patient
            ? TypedResults.NotFound()
            : TypedResults.Ok(new PatientMessages(
                await Items(db.Messages.Where(m => m.PatientId == patientId).OrderByDescending(m => m.CreatedAt).Take(100), db, ct), WhyNot(patient)));

    private static async Task<List<MessageItem>> Items(IQueryable<Message> messages, ClinicDb db, CancellationToken ct) =>
        [.. (await messages.AsNoTracking().Select(m => new
            {
                m, Patient = db.Patients.Single(p => p.Id == m.PatientId), By = db.Users.Where(u => u.Id == m.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
            }).ToListAsync(ct))
            .Select(x => new MessageItem(x.m.Id, x.m.PatientId, $"{x.Patient.LastName}, {x.Patient.FirstName}", x.Patient.ClinicId, x.m.Kind, x.m.Recipient, x.m.Subject, x.m.Body,
                x.m.Status, x.m.Problem, x.By, x.m.CreatedAt, x.m.FinishedAt))];

    private static string? WhyNot(Domain.Patients.Patient patient) =>
        patient.Email is null ? "No email address is recorded for this patient."
        : !patient.AllowsEmail ? "This patient has not agreed to be emailed. Ask them, then change it in their details."
        : !patient.IsActive ? "This patient is inactive."
        : null;

    private static async Task<Results<Ok<Guid>, NotFound, ValidationProblem, ProblemHttpResult>> Send(
        Guid patientId, MessageRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is not { } patient) return TypedResults.NotFound();
        if (await db.Messages.AnyAsync(m => m.Id == request.Id && m.PatientId == patientId && m.CreatedBy == current.UserId, ct)) return TypedResults.Ok(request.Id);
        if (request.Kind is MessageKind.AppointmentReminder) return Input.Invalid("kind", "Appointment reminders are sent automatically.");
        if (await db.SitesFor(current).SingleOrDefaultAsync(s => s.Id == request.SiteId && s.IsActive, ct) is not { } site) return Input.Invalid("siteId", "Choose a site you work at.");
        if (WhyNot(patient) is { } problem) return Conflict(problem);

        var (subject, body) = Message.Compose(request.Kind, site.Name, site.Phone, null);
        db.Add(new Message
        {
            Id = request.Id, PatientId = patientId, SiteId = site.Id, Kind = request.Kind, Recipient = patient.Email!, Subject = subject, Body = body,
            CreatedBy = current.RequiredUserId, CreatedAt = records.Now,
        });
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(request.Id);
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> TryAgain(
        Guid patientId, Guid id, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var sites = db.SitesFor(current).Where(s => s.IsActive).Select(s => s.Id);
        if (await records.ForChangeAsync(patientId, ct) is null
            || await db.Messages.SingleOrDefaultAsync(m => m.Id == id && m.PatientId == patientId && sites.Contains(m.SiteId), ct) is not { } message) return TypedResults.NotFound();
        if (message.TryAgain(records.Now) is { } problem) return Conflict(problem);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}
