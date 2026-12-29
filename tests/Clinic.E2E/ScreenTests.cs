using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Clinic.Domain.Billing;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Clinic.E2E;

/// <summary>Opens every screen as someone who uses it, with the demo data, and checks what a machine can check:
/// accessibility rules in light and dark, and nothing wider than the window from desktop down to 320 pixels.
/// Set CLINIC_SCREENSHOTS to a folder to keep a picture of each.</summary>
[Collection(Browser.OneAtATime)]
public sealed class ScreenTests(ClinicApp app) : IClassFixture<ClinicApp>, IAsyncLifetime
{
    private static readonly string? Pictures = Environment.GetEnvironmentVariable("CLINIC_SCREENSHOTS");
    private static readonly string[] AllRules = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"];
    // Only the colours differ in dark.
    private static readonly string[] ColourRules = ["color-contrast"];
    private readonly Browser _browser = new(app);
    private readonly ConcurrentQueue<string> _problems = [];
    private string _axe = "";

    public async ValueTask InitializeAsync()
    {
        app.Extra["Demo:Enabled"] = "true";
        await _browser.StartAsync();
        using (var scope = app.Services.CreateScope()) await DemoSeed.RunAsync(scope.ServiceProvider);
        _axe = await File.ReadAllTextAsync(Path.Combine(Root(), "web/node_modules/axe-core/axe.min.js"));
    }

    public ValueTask DisposeAsync() => _browser.DisposeAsync();

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Clinic.sln"))) folder = folder.Parent!;
        return folder.FullName;
    }

    [Fact(Timeout = 900_000)]
    public async Task Every_screen_is_accessible_and_fits_every_window()
    {
        var ct = TestContext.Current.CancellationToken;
        var doctor = await app.QueryAsync(db => db.Users.SingleAsync(u => u.Email == "doctor@clinic.example", ct));
        // The doctor's own patient with the most to show, and one that is not theirs.
        var patient = await app.QueryAsync(db => db.Consultations.Where(c => db.CareAssignments.Any(a => a.PatientId == c.PatientId && a.DoctorId == doctor.Id && a.To == null)
                && c.ClinicianId == doctor.Id && c.Notes.Any(n => n.AuthorId == doctor.Id)
                // Someone who can still be invited to the portal.
                && !db.PatientAccounts.Any(a => a.PatientId == c.PatientId))
            .GroupBy(c => c.PatientId).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstAsync(ct));
        var stranger = (await app.AddPatientAsync(last: "Stranger")).Id;
        var emailed = await app.QueryAsync(db => db.Patients.Where(x => x.AllowsEmail && x.Email != null).Select(x => x.Id).FirstAsync(ct));
        var visit = await app.QueryAsync(db => db.Consultations.Where(c => c.PatientId == patient && c.ClinicianId == doctor.Id && c.Notes.Any(n => n.AuthorId == doctor.Id)).Select(c => c.Id).FirstAsync(ct));
        var invoices = await app.QueryAsync(db => db.Invoices.AsNoTracking().ToListAsync(ct));
        var (paid, owed) = (invoices.First(i => i.Status is InvoiceStatus.Paid), invoices.First(i => i.Status is InvoiceStatus.Issued));
        var stock = await app.QueryAsync(db => db.StockItems.Where(i => db.Sites.Any(s => s.Id == i.SiteId && s.Name == "Harbour Street")).Select(i => i.Id).FirstAsync(ct));
        var p = $"/patients/{patient}";

        var visits = new (string? Email, string[] Screens)[]
        {
            (null, ["/", "/sign-in", "/sign-in?reason=ended", "/sign-in > Show password", "/demo", "/forgot-password", "/reset-password?user=x&token=y"]),
            ("reception@clinic.example",
            [
                "/", "/appointments", "/appointments > Week", "/appointments > List", "/appointments > Book appointment", "/queue", "/patients", "/patients/new",
                p, $"{p} > Edit details", $"{p} > Change care team", $"{p} > Invite patient", $"{p}/appointments", $"{p}/documents", $"{p}/messages", $"/patients/{emailed}/messages > Send message", $"{p}/follow-up", $"{p}/billing",
                $"/patients/{owed.PatientId}/billing/{owed.Id} > Record payment",
                "/follow-ups", "/messages", "/reports/appointments", "/reports/schedules", "/reports/attendance", "/rota", "/staff", "/sites", "/invoices", "/account", "/account > Change email", "/account > Change password", "/account > Set up", "/nothing-here", "/settings",
            ]),
            ("doctor@clinic.example",
            [
                "/", "/queue", "/patients", p, $"{p}/timeline", $"{p}/history", $"{p}/history > Add allergy", $"{p}/history > Add condition",
                $"{p}/medicines", $"{p}/medicines/new", $"{p}/labs", $"{p}/labs > Order tests", $"{p}/follow-up", $"{p}/documents", $"/patients/{stranger}",
                $"/consultations/{visit}", $"/consultations/{visit} > Add amendment", "/labs", "/stock", "/follow-ups", "/messages", "/reports/activity", "/reports/unknown",
            ]),
            ("nurse@clinic.example", ["/", "/labs", "/stock", "/stock > Add medicine", $"/stock/{stock}", "/queue", "/reports/stock"]),
            ("billing@clinic.example",
            [
                "/", "/invoices", "/services", "/services > Add service", $"/patients/{paid.PatientId}/billing", $"/patients/{paid.PatientId}/billing/{paid.Id}",
                $"/patients/{paid.PatientId}/billing/{paid.Id} > Refund", $"/patients/{owed.PatientId}/billing/{owed.Id} > Credit note", $"/patients/{paid.PatientId}/billing/new", "/reports/income", "/reports/income > Send to a colleague", "/reports/outstanding",
            ]),
            ("admin@clinic.example",
                ["/", "/staff", "/staff > Add staff", "/sites", "/sites > Add site", "/sites > Add room", "/rota", "/rota > Add shifts", "/rota > Add absence", "/services", "/settings", "/audit", "/emergency-access", "/invoices", "/reports"]),
            ("patient@clinic.example", ["/", "/my/appointments", "/my/medicines", "/my/results", "/my/invoices", "/my/details", "/account"]),
        };
        // Three at a time keeps a small machine responsive.
        await Parallel.ForEachAsync(visits, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, async (visitor, token) =>
        {
            var user = visitor.Email is null ? null : await app.QueryAsync(db => db.Users.SingleAsync(u => u.Email == visitor.Email, token));
            var page = user is null ? await _browser.OpenAsync() : await _browser.OpenAsAsync(user);
            var who = visitor.Email?.Split('@')[0] ?? "public";
            foreach (var (screen, i) in visitor.Screens.Select((s, i) => (s, i)))
                try { await CheckAsync(page, screen, $"{who} {Regex.Replace(screen, "[0-9a-f]{8}-[0-9a-f-]{27}", "id")}", $"{who}-{i:00}"); }
                catch (Exception e) when (e is PlaywrightException or TimeoutException) { _problems.Enqueue($"{who} {screen}: {e.Message.Split('\n')[0]}"); }
        });
        Assert.True(_problems.IsEmpty, string.Join(Environment.NewLine, _problems.Order()));
        Assert.Empty(_browser.Errors);
    }

    private async Task CheckAsync(IPage page, string screen, string name, string file)
    {
        var (path, button) = screen.Split(" > ") is [var a, var b] ? (a, b) : (screen, null);
        await page.SetViewportSizeAsync(1440, 900);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await page.GotoAsync(path);
        await page.GetByRole(AriaRole.Heading).First.WaitForAsync();
        await SettledAsync(page);
        if (button is not null)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).Or(page.GetByRole(AriaRole.Radio, new() { Name = button, Exact = true })).First.ClickAsync();
            await SettledAsync(page);
        }
        await page.EvaluateAsync(_axe);
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await page.EmulateMediaAsync(new() { ColorScheme = scheme });
            // Some colours fade from one to the other.
            await page.WaitForTimeoutAsync(500);
            foreach (var problem in await page.EvaluateAsync<string[]>("""
                async rules => (await axe.run(document, { runOnly: rules }))
                    .violations.flatMap(v => v.nodes.slice(0, 3).map(n => `${v.id} ${n.target.join(' ')} ${n.any[0]?.message ?? ''}`))
                """, scheme is ColorScheme.Light ? AllRules : ColourRules))
                _problems.Enqueue($"{name} ({scheme}): {problem}");
            await PictureAsync(page, $"{file}-1440-{scheme}");
        }
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        foreach (var width in new[] { 820, 390, 320 })
        {
            await page.SetViewportSizeAsync(width, 900);
            await page.WaitForTimeoutAsync(150);
            var extra = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            if (extra > 0) _problems.Enqueue($"{name} at {width}: {extra} px too wide");
            if (width > 320) await PictureAsync(page, $"{file}-{width}");
        }
    }

    private static async Task SettledAsync(IPage page)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.WaitForFunctionAsync("() => !document.querySelector('[aria-busy=true]')");
    }

    private static Task PictureAsync(IPage page, string file) =>
        Pictures is null ? Task.CompletedTask : page.ScreenshotAsync(new() { Path = Path.Combine(Pictures, $"{file}.jpg"), Type = ScreenshotType.Jpeg, Quality = 70 });
}
