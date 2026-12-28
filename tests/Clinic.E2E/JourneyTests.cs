using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Medicines;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Clinic.E2E;

/// <summary>The real screens in a real browser, on a real server with a database of its own.
/// Build the screens first: npm run build, in the web folder.</summary>
public sealed class JourneyTests(ClinicApp app) : IClassFixture<ClinicApp>, IAsyncLifetime
{
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private readonly List<IPage> _pages = [];
    private readonly List<string> _errors = [];
    private string _url = "";

    public async ValueTask InitializeAsync()
    {
        // Ten in the morning tomorrow, so that the test works at any time of day.
        var ten = ClinicTime.Moment(ClinicTime.Date(DateTimeOffset.UtcNow).AddDays(1), new(10, 0))!.Value;
        app.Clock.Advance(ten - DateTimeOffset.UtcNow);
        app.UseKestrel(0);
        app.StartServer();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _url = $"http://localhost:{new Uri(address).Port}";
        _playwright = await Playwright.CreateAsync();
        // Uses the browser already on the machine. Set CLINIC_BROWSER to "chrome" to use another.
        _browser = await _playwright.Chromium.LaunchAsync(new() { Channel = Environment.GetEnvironmentVariable("CLINIC_BROWSER") ?? "msedge" });
    }

    public async ValueTask DisposeAsync()
    {
        if (TestContext.Current.TestState?.Result is TestResult.Failed)
            foreach (var (page, i) in _pages.Select((p, i) => (p, i)))
                await page.ScreenshotAsync(new() { Path = Path.Combine(AppContext.BaseDirectory, $"failed-{i}.png"), FullPage = true });
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }

    private async Task<IPage> SignInAsync(User user)
    {
        var context = await _browser.NewContextAsync(new()
        {
            BaseURL = _url, Locale = "en-GB", TimezoneId = "Europe/London", ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce,
        });
        context.SetDefaultTimeout(30_000);
        await context.Clock.InstallAsync(new() { TimeDate = app.Clock.GetUtcNow().UtcDateTime });
        var page = await context.NewPageAsync();
        _pages.Add(page);
        page.PageError += (_, e) => _errors.Add(e);
        await page.GotoAsync("/");
        await Follow(page, "Sign in");
        await page.GetByLabel("Email").FillAsync(user.Email!);
        await page.GetByLabel("Password").FillAsync(ClinicApp.Password);
        await Press(page, "Sign in");
        await Heading(page, "Home");
        return page;
    }

    private static Task Press(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).ClickAsync();

    private static Task Follow(IPage page, string name) => page.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).First.ClickAsync();

    private static Task Heading(IPage page, string name) => page.GetByRole(AriaRole.Heading, new() { Name = name }).First.WaitForAsync();

    private static Task Says(IPage page, string text) => page.GetByText(text).First.WaitForAsync();

    private static Task Choose(IPage page, string label, string option) => Choose(page.Locator("body"), label, option);

    /// <summary>The label names both the button and its list, and the button comes first.</summary>
    private static async Task Choose(ILocator within, string label, string option)
    {
        await within.GetByLabel(label, new() { Exact = true }).First.ClickAsync();
        await within.Page.GetByRole(AriaRole.Option, new() { Name = option }).First.ClickAsync();
    }

    /// <summary>Takes about 40 seconds. The limit makes a stuck browser fail instead of waiting for ever.</summary>
    [Fact(Timeout = 240_000)]
    public async Task Register_book_check_in_consult_prescribe_invoice_and_pay()
    {
        var ct = TestContext.Current.CancellationToken;
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        await app.AddShiftAsync(doctor, site, app.Today);
        await app.WithDbAsync(async db =>
        {
            db.Add(new Medication { Name = "Testamol", Strength = "500 mg", Form = "tablets", AllergyGroups = [], IsSample = true });
            db.Add(new Service { Code = "CONS", Name = "Consultation", Price = 85m, VatPercent = null });
            db.Add(new Service { Code = "REP", Name = "Report", Price = 62.50m, VatPercent = 20m });
            await db.SaveChangesAsync(ct);
        });

        // Reception registers the patient, books them for today and checks them in.
        var reception = await SignInAsync(await app.AddStaffAsync(Role.Receptionist, site));
        await Follow(reception, "Patients");
        await Follow(reception, "Register patient");
        await reception.GetByLabel("First name").FillAsync("Journey");
        await reception.GetByLabel("Last name").FillAsync("Patient");
        await reception.GetByLabel("Date of birth").FillAsync("3/4/1980");
        await reception.GetByLabel("Date of birth").PressAsync("Tab");
        await Choose(reception, "Sex", "Female");
        await reception.GetByLabel("Phone", new() { Exact = true }).FillAsync("0117 496 0999");
        await Press(reception, "Register patient");
        await Says(reception, "3 Apr 1980");
        var patient = await app.QueryAsync(db => db.Patients.SingleAsync(p => p.LastName == "Patient", ct));
        await reception.GotoAsync($"/patients/{patient.Id}/appointments");
        await Press(reception, "Book appointment");
        var drawer = reception.GetByRole(AriaRole.Dialog);
        await Choose(drawer, "Clinician", doctor.DisplayName);
        await Choose(drawer, "Time", "11:00");
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Book appointment" }).ClickAsync();
        await Says(reception, "Booked for");
        await Follow(reception, "Waiting queue");
        await Press(reception, "Check in Patient, Journey");
        await Heading(reception, "Waiting (1)");

        // The doctor sees them, records that there are no allergies, prescribes, and signs.
        var clinic = await SignInAsync(doctor);
        await clinic.GotoAsync($"/patients/{patient.Id}/history");
        await Press(clinic, "No known allergies");
        await Press(clinic, "Yes, no known allergies");
        await clinic.GetByRole(AriaRole.Button, new() { Name = "No known allergies", Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await Follow(clinic, "Waiting queue");
        await Press(clinic, "Start consultation, Patient, Journey");
        await Heading(clinic, "Your note");
        await clinic.GetByLabel("History", new() { Exact = true }).FillAsync("Test note.");
        await Press(clinic, "Sign note");
        await clinic.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Sign note" }).ClickAsync();
        await Heading(clinic, "Medical note");
        await Follow(clinic, "Prescribe");
        await Choose(clinic, "Medicine", "Testamol");
        await clinic.GetByLabel("Dose").FillAsync("1 tablet");
        await clinic.GetByLabel("How often").FillAsync("Twice a day");
        await clinic.GetByLabel("Quantity").FillAsync("28 tablets");
        await Press(clinic, "Issue prescription");
        await Heading(clinic, "Testamol 500 mg tablets");
        await Press(clinic, "Finish consultation");
        await Says(clinic, "Consultation finished");

        // Billing finds the visit waiting, and invoices it.
        var billing = await SignInAsync(await app.AddStaffAsync(Role.Billing, site));
        await Follow(billing, "Invoices");
        await Says(billing, "1 finished visit has no invoice.");
        await billing.GetByRole(AriaRole.Link, new() { Name = "Create invoice for Patient, Journey" }).ClickAsync();
        await Choose(billing, "Service", "Consultation");
        await Press(billing, "Add another service");
        await Choose(billing, "Service 2", "Report");
        await Press(billing, "Save draft");
        await Press(billing, "Issue for £160.00");
        await Heading(billing, "Invoice INV-000001");
        await Says(billing, "Not paid");

        // Reception takes the money.
        await reception.GotoAsync(new Uri(billing.Url).PathAndQuery);
        await Press(reception, "Record payment");
        await reception.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Record payment" }).ClickAsync();
        await Says(reception, "£160.00 recorded");
        await reception.GetByText("Paid", new() { Exact = true }).First.WaitForAsync();

        var invoice = await app.QueryAsync(db => db.Invoices.Include(i => i.Payments).SingleAsync(i => i.PatientId == patient.Id, ct));
        Assert.Equal((InvoiceStatus.Paid, 160m), (invoice.Status, Assert.Single(invoice.Payments).Amount));
        var visit = await app.QueryAsync(db => db.Appointments.SingleAsync(a => a.Id == invoice.AppointmentId, ct));
        Assert.Equal(AppointmentStatus.Completed, visit.Status);
        Assert.True(await app.QueryAsync(db => db.Prescriptions.AnyAsync(p => p.PatientId == patient.Id && p.PrescriberId == doctor.Id, ct)));
        Assert.Empty(_errors);
    }
}
