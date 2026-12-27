using System.Globalization;
using System.Text;
using Clinic.Domain.Access;
using Clinic.Web.Data;
using Clinic.Web.Messaging;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Reports;

public sealed record ReportListItem(string Slug, string Title, string Description, bool HasPeriod, bool CanSend);

public sealed record ReportColumn(string Name, bool IsNumber);

/// <param name="Rows">Ready to show. Only the first ones: the files have them all.</param>
/// <param name="CanPrint">False when a PDF would be too long to be useful.</param>
public sealed record ReportResponse(IReadOnlyList<ReportColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<string>? Totals, int TotalRows, bool CanPrint);

public sealed record Recipient(Guid Id, string Name);

public sealed record SendReportRequest(Guid SiteId, DateOnly From, DateOnly To, Guid RecipientId);

public sealed record SendReportResponse(SendOutcome Outcome);

public static class ReportEndpoints
{
    private const int RowsOnScreen = 500;
    private const int RowsInPdf = 2000;
    private const int MostDays = 366;

    public static void MapReports(this IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/api/reports").WithTags("Reports");
        reports.MapGet("", (CurrentUser current) => TypedResults.Ok(
                Report.All.Where(r => PermissionMatrix.Allows(current.Role!.Value, r.Permission)).Select(r => new ReportListItem(r.Slug, r.Title, r.Description, r.HasPeriod, r.CanSend)).ToList()))
            .RequiresStage(SessionStage.Active);
        // Each report has its own addresses, so that each declares its own permission.
        foreach (var report in Report.All)
        {
            var one = reports.MapGroup(report.Slug);
            one.MapGet("", (Guid siteId, DateOnly from, DateOnly to, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
                Get(report, siteId, from, to, db, records, current, ct)).Requires(report.Permission);
            one.MapGet("/csv", (Guid siteId, DateOnly from, DateOnly to, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
                Export(report, false, siteId, from, to, db, records, current, ct)).Requires(report.Permission);
            one.MapGet("/pdf", (Guid siteId, DateOnly from, DateOnly to, ClinicDb db, Records records, CurrentUser current, CancellationToken ct) =>
                Export(report, true, siteId, from, to, db, records, current, ct)).Requires(report.Permission);
            if (!report.CanSend) continue;
            one.MapGet("/recipients", async (Guid siteId, ClinicDb db, CurrentUser current, CancellationToken ct) => TypedResults.Ok(
                await Recipients(report, siteId, db, current).OrderBy(u => u.DisplayName).Select(u => new Recipient(u.Id, u.DisplayName)).ToListAsync(ct))).Requires(report.Permission);
            one.MapPost("/send", (SendReportRequest request, ClinicDb db, CurrentUser current, IMessageSender mail, IConfiguration config, ILoggerFactory logs, CancellationToken ct) =>
                Send(report, request, db, current, mail, config, logs, ct)).Requires(report.Permission);
        }
    }

    /// <summary>Null when the period or the site is not allowed.</summary>
    private static async Task<(ReportTable? Table, string Site, ValidationProblem? Problem)> BuildAsync(
        Report report, string action, Guid siteId, DateOnly from, DateOnly to, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await db.SitesFor(current).Where(s => s.Id == siteId).Select(s => s.Name).SingleOrDefaultAsync(ct) is not { } site) return (null, "", null);
        if (WrongPeriod(from, to) is { } problem) return (null, site, problem);
        // Written before anything is read, like every other view.
        db.Audit(action, $"Report: {report.Slug}", siteId);
        await db.SaveChangesAsync(ct);
        var only = current.Role is Role.Doctor ? current.UserId : null;
        return (await report.Build(new ReportScope(db, siteId, from, to, records.Today, only, current.Settings.StockExpiringDays), ct), site, null);
    }

    private static ValidationProblem? WrongPeriod(DateOnly from, DateOnly to) =>
        to < from ? Input.Invalid("to", "The last day must not be before the first.")
        : to.DayNumber - from.DayNumber >= MostDays ? Input.Invalid("to", "Choose a year or less.")
        : null;

    private static async Task<Results<Ok<ReportResponse>, NotFound, ValidationProblem>> Get(
        Report report, Guid siteId, DateOnly from, DateOnly to, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var (table, _, problem) = await BuildAsync(report, AuditActions.Viewed, siteId, from, to, db, records, current, ct);
        if (problem is not null) return problem;
        if (table is null) return TypedResults.NotFound();
        return TypedResults.Ok(new ReportResponse(
            [.. table.Columns.Select((name, i) => new ReportColumn(name, table.Rows.Any(r => ReportTable.IsNumber(r[i]))))],
            [.. table.Rows.Take(RowsOnScreen).Select(r => (IReadOnlyList<string>)[.. r.Select(ReportTable.Show)])],
            table.Totals is null ? null : [.. table.Totals.Select(v => v is null ? "" : ReportTable.Show(v))], table.Rows.Count, table.Rows.Count <= RowsInPdf));
    }

    private static async Task<Results<FileContentHttpResult, NotFound, ValidationProblem>> Export(
        Report report, bool isPdf, Guid siteId, DateOnly from, DateOnly to, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        var (table, site, problem) = await BuildAsync(report, AuditActions.Exported, siteId, from, to, db, records, current, ct);
        if (problem is not null) return problem;
        if (table is null) return TypedResults.NotFound();
        var name = report.HasPeriod ? $"{report.Slug}-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}" : $"{report.Slug}-{records.Today:yyyy-MM-dd}";
        // The mark at the start tells Excel that the file is UTF-8, so that names keep their accents.
        if (!isPdf) return TypedResults.File([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(table.ToCsv())], "text/csv", $"{name}.csv");
        if (table.Rows.Count > RowsInPdf) return Input.Invalid("to", "This is too long for a PDF. Choose a shorter period, or use CSV.");
        var maker = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        string Day(DateOnly date) => ReportTable.Show(date);
        return TypedResults.File(ReportPdf.Create(report.Title, report.HasPeriod ? $"{site}, {Day(from)} to {Day(to)}" : $"{site}, as it was on {Day(records.Today)}",
            $"Made by {maker} on {Day(records.Today)}. Confidential.", table), "application/pdf", $"{name}.pdf");
    }

    /// <summary>Staff who could open this report for this site themselves.</summary>
    private static IQueryable<User> Recipients(Report report, Guid siteId, ClinicDb db, CurrentUser current)
    {
        var roles = Enum.GetValues<Role>().Where(r => PermissionMatrix.Allows(r, report.Permission)).ToList();
        var sites = db.SitesFor(current).Select(s => s.Id);
        return db.Users.Where(u => u.IsActive && u.Id != current.UserId && roles.Contains(u.Role) && sites.Contains(siteId)
            && (u.Role == Role.Admin || u.Sites.Any(s => s.SiteId == siteId)));
    }

    /// <summary>Sends a link, never the figures. The reader signs in and sees what their own role allows.</summary>
    private static async Task<Results<Ok<SendReportResponse>, ValidationProblem, ProblemHttpResult>> Send(
        Report report, SendReportRequest request, ClinicDb db, CurrentUser current, IMessageSender mail, IConfiguration config, ILoggerFactory logs, CancellationToken ct)
    {
        if (WrongPeriod(request.From, request.To) is { } problem) return problem;
        if (await Recipients(report, request.SiteId, db, current).SingleOrDefaultAsync(u => u.Id == request.RecipientId, ct) is not { } reader)
            return Input.Invalid("recipientId", "Choose someone from the list.");
        var sender = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        db.Audit(AuditActions.Shared, $"Report: {report.Slug}", request.RecipientId);
        await db.SaveChangesAsync(ct);

        var link = string.Create(CultureInfo.InvariantCulture, $"{config["PublicUrl"]}/reports/{report.Slug}?site={request.SiteId}&from={request.From:yyyy-MM-dd}&to={request.To:yyyy-MM-dd}");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            return TypedResults.Ok(new SendReportResponse(await mail.SendAsync(reader.Email!, $"Report: {report.Title}",
                $"{sender} has shared a report with you: {report.Title}.\n\nSign in to open it:\n{link}\n\nPlease do not reply to this email. Nobody reads the replies.", limit.Token)));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            SendFailed(logs.CreateLogger(typeof(ReportEndpoints)), ex.GetType().Name, null);
            return TypedResults.Problem("The mail server could not be reached or refused it. Nothing was sent.", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    private static readonly Action<ILogger, string, Exception?> SendFailed = LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1, "ReportNotSent"), "A report link could not be sent: {Kind}.");
}
