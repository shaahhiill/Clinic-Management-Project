using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Labs;
using Clinic.Domain.Medicines;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Features.Portal;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Clinic.Tests.Portal;

/// <summary>One patient must never see another's record: not through the application, and not through its database user.</summary>
public sealed class PortalTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>Every piece of text in the record starts with this mark, so that a leak anywhere shows.</summary>
    private sealed record Someone(string Mark, Patient Patient, User Login, Guid InvoiceId, LabOrder Labs);

    private async Task<Someone> Add()
    {
        var mark = $"Zq{Guid.NewGuid():N}"[..14];
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var patient = await app.AddPatientAsync(doctor, mark);
        var login = await app.AddUserAsync(Role.Patient);
        var now = app.Clock.GetUtcNow();
        await app.AddAppointmentAsync(patient, doctor, site, now.AddDays(3));
        var test = new LabTest { Name = $"{mark} test", IsSample = true };
        var labs = LabOrder.Place(Guid.NewGuid(), patient.Id, site.Id, null, doctor.Id, LabPriority.Routine, $"STAFF {mark}", [test], doctor.Id, now);
        labs.Collect(doctor.Id, now);
        labs.Enter([new(labs.Items[0], test, null, $"{mark} result", null)], doctor.Id, now);
        labs.Review($"STAFF {mark}", doctor.Id, now);
        labs.Release($"{mark} message", doctor.Id, now);
        var medicine = new Medication { Name = $"{mark} medicine", Strength = "1 mg", Form = "tablets", AllergyGroups = [], IsSample = true };
        Prescription Prescribe(string dose)
        {
            var p = new Prescription { PatientId = patient.Id, PrescriberId = doctor.Id, IssuedAt = now, RepeatsAllowed = 0 };
            p.Items.Add(new PrescriptionItem { PrescriptionId = p.Id, PatientId = patient.Id, MedicationId = medicine.Id, Medicine = medicine.FullName, Dose = dose, Frequency = "Daily", Route = "By mouth", Quantity = "28", DurationDays = 28 });
            return p;
        }
        var wrong = Prescribe($"STAFF {mark}");
        wrong.Cancel($"STAFF {mark}", doctor.Id, now);
        var service = new Service { Code = mark[..10], Name = $"{mark} service", Price = 50m, VatPercent = null };
        Invoice Bill(string? _ = null)
        {
            var i = new Invoice { PatientId = patient.Id, SiteId = site.Id, CreatedAt = now };
            i.SetLines([(service, 1)]);
            return i;
        }
        var (issued, draft) = (Bill(), Bill());
        await app.WithDbAsync(async db =>
        {
            db.AddRange(test, labs, medicine, Prescribe("1"), wrong, service, issued, draft,
                new PatientAccount { PatientId = patient.Id, UserId = login.Id, IdentityCheck = IdentityCheck.Passport, InvitedBy = doctor.Id, InvitedAt = now },
                new Allergy { PatientId = patient.Id, Substance = $"{mark} allergy", Reaction = "Rash", Severity = Severity.Mild, RecordedBy = doctor.Id, RecordedAt = now });
            await db.Appointments.Where(a => a.PatientId == patient.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.Reason, $"STAFF {mark}"), Ct);
            await db.SaveChangesAsync(Ct);
            issued.Issue(Random.Shared.Next(1_000_000, 900_000_000), doctor.Id, now);
            await db.SaveChangesAsync(Ct);
        });
        return new(mark, patient, login, issued.Id, labs);
    }

    private static readonly string[] Pages = ["details", "appointments", "prescriptions", "results", "invoices"];

    [Fact]
    public async Task A_patient_sees_their_own_record_and_nothing_of_anyone_elses()
    {
        var (one, two) = (await Add(), await Add());
        var client = await app.SignedInAsync(one.Login);
        foreach (var page in Pages)
        {
            var text = await client.GetStringAsync($"/api/portal/{page}", Ct);
            if (page != "appointments") Assert.Contains(one.Mark, text, StringComparison.Ordinal);
            Assert.DoesNotContain(two.Mark, text, StringComparison.Ordinal);
            // What staff wrote for each other, cancelled prescriptions and draft invoices.
            Assert.DoesNotContain("STAFF", text, StringComparison.Ordinal);
            Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.PatientId == one.Patient.Id && e.UserId == one.Login.Id && e.RecordType == $"Portal: {page}", Ct)));
        }
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/portal/appointments", Ct)).GetArrayLength());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/portal/invoices", Ct)).GetArrayLength());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/portal/prescriptions", Ct)).GetArrayLength());

        Assert.Equal("%PDF", Encoding.ASCII.GetString(await client.GetByteArrayAsync($"/api/portal/invoices/{one.InvoiceId}/print", Ct), 0, 4));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/portal/invoices/{two.InvoiceId}/print", Ct)).StatusCode);
    }

    [Fact]
    public void No_portal_address_takes_a_patient()
    {
        var routes = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<RequiresPermissionAttribute>()?.Permission is Permission.PortalView).ToList();
        Assert.True(routes.Count >= 6);
        Assert.All(routes, r => Assert.StartsWith("/api/portal/", r.RoutePattern.RawText, StringComparison.Ordinal));
        var inputs = routes.SelectMany(r => r.Metadata.GetMetadata<MethodInfo>()!.GetParameters()).Select(p => p.Name!);
        Assert.DoesNotContain(inputs, name => name.Contains("patient", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Results_disappear_when_corrected_until_they_are_released_again()
    {
        var one = await Add();
        var client = await app.SignedInAsync(one.Login);
        async Task<int> Shown() => (await client.GetFromJsonAsync<JsonElement>("/api/portal/results", Ct)).GetArrayLength();
        Assert.Equal(1, await Shown());
        await app.WithDbAsync(async db =>
        {
            var order = await db.LabOrders.Include(o => o.Items).ThenInclude(i => i.Results).Include(o => o.Steps).SingleAsync(o => o.Id == one.Labs.Id, Ct);
            var test = await db.LabTests.SingleAsync(t => t.Id == order.Items[0].TestId, Ct);
            Assert.Null(order.Enter([new(order.Items[0], test, null, "Corrected", "Typed wrongly")], order.ReviewerId, app.Clock.GetUtcNow()));
            await db.SaveChangesAsync(Ct);
        });
        Assert.Equal(0, await Shown());
    }

    /// <summary>Goes behind the application, with the password its portal uses.</summary>
    private async Task<object?> AsPortal(Guid? session, string sql)
    {
        await using var connection = new NpgsqlConnection(app.Connection("Portal"));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT set_config('clinic.session', $1, false)", connection) { Parameters = { new() { Value = session?.ToString() ?? "" } } };
        await command.ExecuteNonQueryAsync(Ct);
        await using var query = new NpgsqlCommand(sql, connection);
        return await query.ExecuteScalarAsync(Ct);
    }

    private static readonly string[] Tables = ["patient", "allergy", "appointment", "prescription", "prescription_item", "lab_order", "lab_order_item", "lab_result", "lab_step", "invoice", "invoice_line"];

    [Fact]
    public async Task The_database_itself_shows_a_session_only_its_own_patient()
    {
        var (one, two) = (await Add(), await Add());
        await app.SignedInAsync(one.Login);
        var session = await app.QueryAsync(db => db.Sessions.Where(s => s.UserId == one.Login.Id).Select(s => s.Id).SingleAsync(Ct));
        foreach (var table in Tables)
        {
            Assert.Equal(1L, await AsPortal(session, $"SELECT count(*) FROM {table}"));
            Assert.Equal(0L, await AsPortal(null, $"SELECT count(*) FROM {table}"));
            Assert.Equal(0L, await AsPortal(Guid.NewGuid(), $"SELECT count(*) FROM {table}"));
        }
        Assert.Equal(0L, await AsPortal(session, $"SELECT count(*) FROM lab_order WHERE patient_id = '{two.Patient.Id}'"));
        // Patients' names are in the table of users too.
        Assert.Equal(0L, await AsPortal(session, $"SELECT count(*) FROM app_user WHERE id = '{two.Login.Id}'"));

        // Signing out ends it in the database as well. A staff session is worth nothing here.
        await app.WithDbAsync(db => db.Sessions.Where(s => s.Id == session).ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, app.Clock.GetUtcNow()), Ct));
        Assert.Equal(0L, await AsPortal(session, "SELECT count(*) FROM patient"));
        var nurse = await app.AddUserAsync(Role.Nurse);
        await app.SignedInAsync(nurse);
        Assert.Equal(0L, await AsPortal(await app.QueryAsync(db => db.Sessions.Where(s => s.UserId == nurse.Id).Select(s => s.Id).SingleAsync(Ct)), "SELECT count(*) FROM patient"));
    }

    [Fact]
    public async Task The_portal_database_user_cannot_reach_staff_tables_or_columns_or_write()
    {
        var one = await Add();
        await app.SignedInAsync(one.Login);
        var session = await app.QueryAsync(db => db.Sessions.Where(s => s.UserId == one.Login.Id).Select(s => s.Id).SingleAsync(Ct));
        var allowed = Tables.Append("repeat_issue").Append("app_user").Append("site").Append("medication").Append("lab_test").ToHashSet();
        var all = await app.QueryAsync(db => db.Database.SqlQuery<string>($"SELECT tablename AS \"Value\" FROM pg_tables WHERE schemaname = 'public'").ToListAsync(Ct));
        Assert.True(all.Count > 40);
        foreach (var table in all.Where(t => !allowed.Contains(t))) await Refused($"SELECT count(*) FROM \"{table}\"");
        foreach (var table in all) await Refused($"DELETE FROM \"{table}\"");
        foreach (var sql in new[]
        {
            "SELECT reason FROM appointment", "SELECT reason FROM lab_order", "SELECT password_hash FROM app_user", "SELECT email FROM app_user", "SELECT next_of_kin_name FROM patient",
            "UPDATE patient SET phone = '1'", "UPDATE prescription SET repeats_allowed = 12", "INSERT INTO invoice_line DEFAULT VALUES", "SET ROLE clinic_app", "SET ROLE clinic_owner",
        }) await Refused(sql);

        async Task Refused(string sql) => Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => AsPortal(session, sql))).SqlState);
    }

    private async Task<(HttpClient Reception, Patient Patient, string Url)> Invitable(string? email = null)
    {
        var patient = await app.AddPatientAsync();
        email ??= $"{patient.Id:N}@example.com";
        await app.WithDbAsync(db => db.Patients.Where(p => p.Id == patient.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Email, email), Ct));
        return (await app.SignedInAsync(await app.AddUserAsync(Role.Receptionist)), patient, $"/api/patients/{patient.Id}/portal");
    }

    private static Task<HttpResponseMessage> Invite(HttpClient client, string url) => client.PostAsJsonAsync(url, new InvitePatientRequest(IdentityCheck.Passport), Ct);

    /// <summary>The link is sent in the background, after the answer.</summary>
    private async Task<ResetPasswordRequest> Link(string email, int number)
    {
        for (var i = 0; i < 100 && app.Mail.Sent.Count(m => m.To == email) < number; i++) await Task.Delay(50, Ct);
        var link = new Uri(app.Mail.Sent.Where(m => m.To == email).ElementAt(number - 1).Body.Split('\n').First(l => l.StartsWith("https://", StringComparison.Ordinal)));
        var parts = link.Fragment[1..].Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        return new(Guid.Parse(parts["user"]), parts["token"], ClinicApp.Password);
    }

    [Fact]
    public async Task An_invitation_opens_one_account_and_closing_it_shuts_every_door()
    {
        var (reception, patient, url) = await Invitable();
        var email = $"{patient.Id:N}@example.com";
        Assert.Equal(HttpStatusCode.NoContent, (await Invite(reception, url)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(reception, url)).StatusCode);

        var visitor = app.NewClient();
        var first = await Link(email, 1);
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.PostAsJsonAsync("/api/auth/reset-password", first, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsJsonAsync("/api/auth/reset-password", first, Ct)).StatusCode); // Once only.
        async Task<HttpStatusCode> SignIn() => (await app.NewClient().PostAsJsonAsync("/api/auth/sign-in", new SignInRequest(email, ClinicApp.Password), Ct)).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await SignIn());

        var login = await app.QueryAsync(db => db.Users.SingleAsync(u => u.Email == email, Ct));
        var open = await app.SignedInAsync(login);
        Assert.Equal(HttpStatusCode.OK, (await open.GetAsync("/api/portal/details", Ct)).StatusCode);
        // Another link has to wait, so that nobody can fill a mailbox.
        Assert.Equal(HttpStatusCode.NoContent, (await reception.PostAsync($"{url}/send-link", null, Ct)).StatusCode);
        await Link(email, 2);
        Assert.Equal(HttpStatusCode.Conflict, (await reception.PostAsync($"{url}/send-link", null, Ct)).StatusCode);
        var unused = await Link(email, 2);

        Assert.Equal(HttpStatusCode.NoContent, (await reception.PostAsync($"{url}/end", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await open.GetAsync("/api/portal/details", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn());
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsJsonAsync("/api/auth/reset-password", unused, Ct)).StatusCode);

        // Coming back takes a new check and a new password.
        Assert.Equal(HttpStatusCode.NoContent, (await Invite(reception, url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn());
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsJsonAsync("/api/auth/reset-password", unused, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.PostAsJsonAsync("/api/auth/reset-password", await Link(email, 3), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await SignIn());
    }

    [Fact]
    public async Task An_address_opens_one_record_only()
    {
        var (reception, first, firstUrl) = await Invitable();
        Assert.Equal(HttpStatusCode.NoContent, (await Invite(reception, firstUrl)).StatusCode);
        var shared = $"{first.Id:N}@example.com";
        var (_, _, second) = await Invitable(shared);
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(reception, second)).StatusCode);
        // Not even after the first account is closed.
        await reception.PostAsync($"{firstUrl}/end", null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(reception, second)).StatusCode);

        var doctor = await app.AddUserAsync(Role.Doctor);
        var (_, _, asStaff) = await Invitable(doctor.Email);
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(reception, asStaff)).StatusCode);
        Assert.Equal(Role.Doctor, await app.QueryAsync(db => db.Users.Where(u => u.Id == doctor.Id).Select(u => u.Role).SingleAsync(Ct)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Invite(await app.SignedInAsync(doctor), asStaff)).StatusCode);
    }

    [Fact]
    public async Task A_patient_login_without_an_account_sees_nothing()
    {
        var client = await app.SignedInAsync(await app.AddUserAsync(Role.Patient));
        foreach (var page in Pages) Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/portal/{page}", Ct)).StatusCode);
    }
}
