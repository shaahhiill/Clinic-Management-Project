using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Medicines;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Clinic.E2E;

/// <summary>The real screens in a real browser, on a real server with a database of its own.
/// Build the screens first: npm run build, in the web folder.
/// Everything is done with the keyboard alone, so a control that Tab cannot reach fails the test.</summary>
[Collection(Browser.OneAtATime)]
public sealed class JourneyTests(ClinicApp app) : IClassFixture<ClinicApp>, IAsyncLifetime
{
    private readonly Browser _browser = new(app);

    public async ValueTask InitializeAsync()
    {
        // Ten in the morning tomorrow, so that the test works at any time of day.
        var ten = ClinicTime.Moment(ClinicTime.Date(DateTimeOffset.UtcNow).AddDays(1), new(10, 0))!.Value;
        app.Clock.Advance(ten - DateTimeOffset.UtcNow);
        await _browser.StartAsync();
    }

    public ValueTask DisposeAsync() => _browser.DisposeAsync();

    private async Task<IPage> SignInAsync(User user)
    {
        var page = await _browser.OpenAsync();
        await page.Context.Clock.InstallAsync(new() { TimeDate = app.Clock.GetUtcNow().UtcDateTime });
        await page.GotoAsync("/");
        await Follow(page, "Sign in");
        await Type(page.GetByLabel("Email"), user.Email!);
        await Type(page.GetByLabel("Password", new() { Exact = true }), ClinicApp.Password);
        await Press(page, "Continue");
        await Heading(page, "Home");
        return page;
    }

    /// <summary>Moves with Tab, as someone without a mouse would, until the control has the focus.</summary>
    private static async Task Reach(ILocator target)
    {
        await target.WaitForAsync();
        var control = await target.ElementHandleAsync();
        for (var i = 0; i < 250; i++)
        {
            var state = await control.EvaluateAsync<string>("e => !e.isConnected ? 'gone' : e === document.activeElement ? 'here' : ''");
            if (state is "here") return;
            if (state is "gone") control = await target.ElementHandleAsync();
            await target.Page.Keyboard.PressAsync("Tab");
        }
        Assert.Fail($"Tab never reached {target}.");
    }

    private static async Task Enter(ILocator target)
    {
        await Reach(target);
        await target.Page.Keyboard.PressAsync("Enter");
    }

    private static async Task Type(ILocator target, string text)
    {
        await Reach(target);
        await target.Page.Keyboard.TypeAsync(text);
    }

    private static Task Press(IPage page, string name) => Enter(page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).First);

    private static Task Follow(IPage page, string name) => Enter(page.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).First);

    private static Task Heading(IPage page, string name) => page.GetByRole(AriaRole.Heading, new() { Name = name }).First.WaitForAsync();

    private static Task Says(IPage page, string text) => page.GetByText(text).First.WaitForAsync();

    private static Task Choose(IPage page, string label, string option) => Choose(page.Locator("body"), label, option);

    /// <summary>The label names both the button and its list, and the button comes first.</summary>
    private static async Task Choose(ILocator within, string label, string option)
    {
        await Enter(within.GetByLabel(label, new() { Exact = true }).First);
        var wanted = within.Page.GetByRole(AriaRole.Option, new() { Name = option }).First;
        await wanted.WaitForAsync();
        // The highlighted choice is named by the control, so that a screen reader hears it.
        for (var i = 0; i < 60 && !await wanted.EvaluateAsync<bool>("e => e === document.activeElement || document.activeElement.getAttribute('aria-activedescendant') === e.id"); i++)
            await within.Page.Keyboard.PressAsync("ArrowDown");
        await within.Page.Keyboard.PressAsync("Enter");
    }

    /// <summary>Takes about a minute. The limit makes a stuck browser fail instead of waiting for ever.</summary>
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
        await Type(reception.GetByLabel("First name"), "Journey");
        await Type(reception.GetByLabel("Last name"), "Patient");
        await Type(reception.GetByLabel("Date of birth"), "3/4/1980");
        await Choose(reception, "Sex", "Female");
        await Type(reception.GetByLabel("Phone", new() { Exact = true }), "0117 496 0999");
        await Press(reception, "Register patient");
        await Says(reception, "3 Apr 1980");
        var patient = await app.QueryAsync(db => db.Patients.SingleAsync(p => p.LastName == "Patient", ct));
        await reception.GotoAsync($"/patients/{patient.Id}/appointments");
        await Press(reception, "Book appointment");
        var drawer = reception.GetByRole(AriaRole.Dialog);
        await Choose(drawer, "Clinician", doctor.DisplayName);
        await Choose(drawer, "Time", "11:00");
        await Enter(drawer.GetByRole(AriaRole.Button, new() { Name = "Book appointment" }));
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
        await Type(clinic.GetByLabel("History", new() { Exact = true }), "Test note.");
        await Press(clinic, "Sign note");
        await Enter(clinic.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Sign note" }));
        await Heading(clinic, "Medical note");
        await Follow(clinic, "Prescribe");
        await Choose(clinic, "Medicine", "Testamol");
        await Type(clinic.GetByLabel("Dose"), "1 tablet");
        await Type(clinic.GetByLabel("How often"), "Twice a day");
        await Type(clinic.GetByLabel("Quantity"), "28 tablets");
        await Press(clinic, "Issue prescription");
        await Heading(clinic, "Testamol 500 mg tablets");
        await Press(clinic, "Finish consultation");
        await Says(clinic, "Consultation finished");

        // Billing finds the visit waiting, and invoices it.
        var billing = await SignInAsync(await app.AddStaffAsync(Role.Billing, site));
        await Follow(billing, "Invoices");
        await Says(billing, "1 finished visit has no invoice.");
        await Enter(billing.GetByRole(AriaRole.Link, new() { Name = "Create invoice for Patient, Journey" }));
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
        await Enter(reception.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Record payment" }));
        await Says(reception, "£160.00 recorded");
        await reception.GetByText("Paid", new() { Exact = true }).First.WaitForAsync();

        var invoice = await app.QueryAsync(db => db.Invoices.Include(i => i.Payments).SingleAsync(i => i.PatientId == patient.Id, ct));
        Assert.Equal((InvoiceStatus.Paid, 160m), (invoice.Status, Assert.Single(invoice.Payments).Amount));
        var visit = await app.QueryAsync(db => db.Appointments.SingleAsync(a => a.Id == invoice.AppointmentId, ct));
        Assert.Equal(AppointmentStatus.Completed, visit.Status);
        Assert.True(await app.QueryAsync(db => db.Prescriptions.AnyAsync(p => p.PatientId == patient.Id && p.PrescriberId == doctor.Id, ct)));
        Assert.Empty(_browser.Errors);
    }
}
