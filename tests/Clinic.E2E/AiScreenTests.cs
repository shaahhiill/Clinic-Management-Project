using System.Net;
using System.Text.Json;
using Clinic.Domain.Labs;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Clinic.E2E;

/// <summary>The three AI helpers in a real browser, with a server on this computer that stands in for the AI service.</summary>
[Collection(Browser.OneAtATime)]
public sealed class AiScreenTests(ClinicApp app) : IClassFixture<ClinicApp>, IAsyncLifetime
{
    private static readonly string? Pictures = Environment.GetEnvironmentVariable("CLINIC_SCREENSHOTS");
    private readonly Browser _browser = new(app);
    private readonly HttpListener _ai = new();
    private string _axe = "";

    public async ValueTask InitializeAsync()
    {
        using (var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            var url = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}/";
            free.Stop();
            _ai.Prefixes.Add(url);
            (app.Extra["Ai:Key"], app.Extra["Ai:Url"]) = ("test", url);
        }
        _ai.Start();
        _ = AnswerAsync();
        await _browser.StartAsync();
        using (var scope = app.Services.CreateScope()) await DemoSeed.RunAsync(scope.ServiceProvider);
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Clinic.sln"))) folder = folder.Parent!;
        _axe = await File.ReadAllTextAsync(Path.Combine(folder.FullName, "web/node_modules/axe-core/axe.min.js"));
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        _ai.Close();
    }

    private async Task AnswerAsync()
    {
        while (_ai.IsListening)
        {
            HttpListenerContext call;
            try { call = await _ai.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            using var reader = new StreamReader(call.Request.InputStream);
            var asked = await reader.ReadToEndAsync();
            var answer = asked.Contains("prepare for a visit", StringComparison.Ordinal)
                ? """{"problems":[{"text":"The first entry in the record.","sources":[1]},{"text":"Invented, 98765.","sources":[1]}],"recent":[{"text":"The second entry in the record.","sources":[1,2]}],"outstanding":[]}"""
                : asked.Contains("rough notes", StringComparison.Ordinal)
                ? """{"pieces":[{"number":1,"section":"history"},{"number":2,"section":"examination"},{"number":3,"section":"unsure"}]}"""
                : """{"message":"Please have the same test again in 3 months.","tests":[]}""";
            await using var writer = new StreamWriter(call.Response.OutputStream);
            await writer.WriteAsync(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = answer } } } }));
        }
    }

    private static Task Press(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).First.ClickAsync();

    private async Task CheckAsync(IPage page, string picture)
    {
        await page.EvaluateAsync(_axe);
        Assert.Empty(await page.EvaluateAsync<string[]>("async () => (await axe.run()).violations.flatMap(v => v.nodes.map(n => `${v.id} ${n.target.join(' ')}`))"));
        if (Pictures is not null) await page.ScreenshotAsync(new() { Path = Path.Combine(Pictures, $"ai-{picture}.png"), FullPage = true });
        await page.SetViewportSizeAsync(320, 900);
        await page.WaitForTimeoutAsync(150);
        Assert.Equal(0, await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
        await page.SetViewportSizeAsync(1440, 900);
    }

    [Fact(Timeout = 240_000)]
    public async Task A_doctor_summarises_a_record_sorts_a_note_and_sends_a_checked_message()
    {
        var ct = TestContext.Current.CancellationToken;
        var order = await app.QueryAsync(db => db.LabOrders.AsNoTracking().Where(o => o.Status == LabStatus.Reviewed).OrderBy(o => o.OrderedAt).FirstAsync(ct));
        var doctor = await app.QueryAsync(db => db.Users.SingleAsync(u => u.Id == order.ReviewerId, ct));
        var page = await _browser.OpenAsAsync(doctor);

        await page.GotoAsync($"/patients/{order.PatientId}");
        await Press(page, "Summarise record");
        await page.GetByText("The first entry in the record.").WaitForAsync();
        await page.GetByText("1 line was left out").WaitForAsync();
        Assert.Equal(0, await page.GetByText("98765").CountAsync());
        await CheckAsync(page, "summary");

        await page.GotoAsync($"/patients/{order.PatientId}/labs");
        await Press(page, "Release to patient");
        var drawer = page.GetByRole(AriaRole.Dialog);
        await drawer.GetByLabel("Your points for the patient").FillAsync("repeat test 3 months");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Draft message with AI" }).ClickAsync();
        await drawer.GetByText("The draft is below").WaitForAsync();
        Assert.Contains("Please have the same test again in 3 months.", await drawer.GetByLabel("Message to patient").InputValueAsync(), StringComparison.Ordinal);
        await CheckAsync(page, "message");
        var release = drawer.GetByRole(AriaRole.Button, new() { Name = "Release", Exact = true });
        await release.ClickAsync();
        await drawer.GetByText("tick the box").WaitForAsync();
        Assert.Equal(LabStatus.Reviewed, await app.QueryAsync(db => db.LabOrders.Where(o => o.Id == order.Id).Select(o => o.Status).SingleAsync(ct)));
        await drawer.GetByLabel("I have checked every word of this message").CheckAsync();
        await release.ClickAsync();
        await page.GetByText("Results released").First.WaitForAsync();
        Assert.Equal(LabStatus.Released, await app.QueryAsync(db => db.LabOrders.Where(o => o.Id == order.Id).Select(o => o.Status).SingleAsync(ct)));

        var visit = Guid.Empty;
        await app.WithDbAsync(async db =>
        {
            // Far ahead, so that it cannot clash with a booking in the sample data.
            var start = app.Clock.GetUtcNow().AddDays(90);
            var booking = new Appointment { PatientId = order.PatientId, ClinicianId = doctor.Id, SiteId = order.SiteId, Start = start, End = start.AddMinutes(30), Type = AppointmentType.Consultation };
            var consultation = new Consultation { AppointmentId = booking.Id, PatientId = order.PatientId, ClinicianId = doctor.Id, StartedAt = app.Clock.GetUtcNow() };
            db.AddRange(booking, consultation);
            await db.SaveChangesAsync(ct);
            visit = consultation.Id;
        });
        await page.GotoAsync($"/consultations/{visit}");
        await page.GetByLabel("History", new() { Exact = true }).FillAsync("Already here.");
        await page.GetByLabel("Rough notes").FillAsync("c/o cough 3/7. Chest clear. Odd one.");
        await Press(page, "Sort into sections");
        await page.GetByText("Move what is left yourself").WaitForAsync();
        Assert.Equal(
            ["Already here.\nc/o cough 3/7.", "Chest clear.", "Odd one."],
            [await page.GetByLabel("History", new() { Exact = true }).InputValueAsync(), await page.GetByLabel("Examination").InputValueAsync(), await page.GetByLabel("Rough notes").InputValueAsync()]);
        await page.GetByText("Draft saved").WaitForAsync();
        await CheckAsync(page, "note");
        Assert.Empty(_browser.Errors);
    }
}
