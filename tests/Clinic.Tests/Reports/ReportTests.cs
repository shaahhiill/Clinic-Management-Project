using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Organisation;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Reports;
using Clinic.Web.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Tests.Reports;

public sealed class ReportTableTests
{
    private static string Csv(params object?[] row) => new ReportTable(["A"], [row]).ToCsv().Split("\r\n")[1];

    [Theory]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+44", "\"'+44\"")]
    [InlineData("-cmd|x", "\"'-cmd|x\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("  =1", "\"'  =1\"")]
    [InlineData("\t=1", "\"'\t=1\"")]
    [InlineData("O'Brien, \"Kit\"", "\"O'Brien, \"\"Kit\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("Zoë", "Zoë")]
    [InlineData("", "")]
    public void Csv_text_is_quoted_and_never_a_formula(string text, string expected) => Assert.Equal(expected, Csv(text));

    [Fact]
    public void Csv_values_are_plain_for_other_programs()
    {
        Assert.Equal("1234,-1234.50,2027-01-05,09:30,", Csv(1234, -1234.5m, new DateOnly(2027, 1, 5), new TimeOnly(9, 30), null));
        Assert.Equal("1,234 -£1,234.50 5 Jan 2027 09:30 –", string.Join(' ', new object?[] { 1234, -1234.5m, new DateOnly(2027, 1, 5), new TimeOnly(9, 30), null }.Select(ReportTable.Show)));
    }
}

public sealed class ReportTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private string Url(string slug, Site site, string file = "", int from = -7, int to = 7) =>
        $"/api/reports/{slug}{file}?siteId={site.Id}&from={app.Today.AddDays(from):yyyy-MM-dd}&to={app.Today.AddDays(to):yyyy-MM-dd}";

    private static async Task<List<List<string>>> Rows(HttpClient client, string url) =>
        [.. (await client.GetFromJsonAsync<JsonElement>(url, Ct)).GetProperty("rows").EnumerateArray().Select(r => r.EnumerateArray().Select(c => c.GetString()!).ToList())];

    [Fact]
    public async Task Each_role_is_offered_only_its_own_reports()
    {
        var expected = new Dictionary<Role, string[]>
        {
            [Role.Admin] = ["appointments", "schedules", "attendance", "income", "outstanding", "stock"], [Role.Doctor] = ["activity"], [Role.Nurse] = ["activity"],
            [Role.Receptionist] = ["appointments", "schedules", "attendance"], [Role.Billing] = ["income", "outstanding"], [Role.Patient] = [],
        };
        foreach (var (role, slugs) in expected)
        {
            var list = await (await app.SignedInAsync(await app.AddUserAsync(role))).GetFromJsonAsync<JsonElement>("/api/reports", Ct);
            Assert.Equal(slugs, list.EnumerateArray().Select(r => r.GetProperty("slug").GetString()));
        }
    }

    [Fact]
    public async Task Every_report_works_in_every_form_and_stays_inside_the_site()
    {
        var (mine, other) = (await app.AddSiteAsync(), await app.AddSiteAsync());
        foreach (var report in Report.All)
        {
            var role = Enum.GetValues<Role>().First(r => r is not Role.Admin && PermissionMatrix.Allows(r, report.Permission) || r is Role.Admin && report.Permission is Permission.ReportsOperational);
            var client = await app.SignedInAsync(await app.AddStaffAsync(role, mine));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url(report.Slug, mine), Ct)).StatusCode);
            var csv = await client.GetByteArrayAsync(Url(report.Slug, mine, "/csv"), Ct);
            Assert.Equal(Encoding.UTF8.Preamble.ToArray(), csv[..3]);
            Assert.Equal("%PDF", Encoding.ASCII.GetString(await client.GetByteArrayAsync(Url(report.Slug, mine, "/pdf"), Ct), 0, 4));
            if (role is not Role.Admin)
                foreach (var file in new[] { "", "/csv", "/pdf" }) Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url(report.Slug, other, file), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url(report.Slug, mine, from: 1, to: 0), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url(report.Slug, mine, from: 0, to: 366), Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Appointments_and_attendance_count_what_happened_without_naming_anyone()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var noon = ClinicTime.Moment(app.Today.AddDays(-1), new(12, 0))!.Value;
        for (var i = 0; i < 4; i++) await app.AddAppointmentAsync(await app.AddPatientAsync(last: "Secretname"), doctor, site, noon.AddHours(i));
        await app.WithDbAsync(async db =>
        {
            var visits = await db.Appointments.Where(a => a.SiteId == site.Id).OrderBy(a => a.Start).ToListAsync(Ct);
            visits[0].MoveTo(AppointmentStatus.Arrived, doctor.Id, noon);
            visits[0].MoveTo(AppointmentStatus.InConsultation, doctor.Id, noon.AddMinutes(20));
            db.Add(new Consultation { AppointmentId = visits[0].Id, PatientId = visits[0].PatientId, ClinicianId = doctor.Id, StartedAt = noon.AddMinutes(20) });
            visits[1].MoveTo(AppointmentStatus.DidNotAttend, doctor.Id, noon.AddHours(2));
            visits[2].MoveTo(AppointmentStatus.Cancelled, doctor.Id, noon, "Ill");
            await db.SaveChangesAsync(Ct);
        });
        var client = await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site));
        Assert.Equal([doctor.DisplayName, "4", "1", "1", "1", "1", "50%", "20"], Assert.Single(await Rows(client, Url("attendance", site))));
        var csv = await client.GetStringAsync(Url("appointments", site, "/csv"), Ct);
        Assert.Equal(6, csv.Split("\r\n").Length); // A heading, four visits and the end.
        Assert.Contains("C-00", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("Secretname", csv, StringComparison.Ordinal);
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.Action == AuditActions.Exported && e.RecordId == site.Id && e.RecordType == "Report: appointments", Ct)));
    }

    [Fact]
    public async Task Schedules_leave_out_absences_and_show_how_full_a_shift_is()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        await app.AddShiftAsync(doctor, site, app.Today.AddDays(2));
        await app.AddShiftAsync(doctor, site, app.Today.AddDays(3));
        await app.AddAppointmentAsync(await app.AddPatientAsync(), doctor, site, ClinicTime.Moment(app.Today.AddDays(2), new(9, 0))!.Value);
        await app.AddAppointmentAsync(await app.AddPatientAsync(), doctor, site, ClinicTime.Moment(app.Today.AddDays(2), new(16, 30))!.Value);
        await app.WithDbAsync(async db =>
        {
            db.Add(new StaffAbsence { UserId = doctor.Id, From = app.Today.AddDays(3), To = app.Today.AddDays(3), Type = AbsenceType.Sickness });
            await db.SaveChangesAsync(Ct);
        });
        var row = Assert.Single(await Rows(await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site)), Url("schedules", site)));
        Assert.Equal(["09:00", "17:00", "2", "13%"], row[3..]);
    }

    [Fact]
    public async Task Money_reports_add_up()
    {
        var site = await app.AddSiteAsync();
        var billing = await app.AddStaffAsync(Role.Billing, site);
        var patient = await app.AddPatientAsync();
        await app.WithDbAsync(async db =>
        {
            var service = new Service { Code = $"{Guid.NewGuid():N}"[..8], Name = "Visit", Price = 100m, VatPercent = null };
            var invoice = new Invoice { PatientId = patient.Id, SiteId = site.Id, CreatedAt = app.Clock.GetUtcNow() };
            invoice.SetLines([(service, 1)]);
            db.AddRange(service, invoice);
            await db.SaveChangesAsync(Ct);
            invoice.Issue(Random.Shared.Next(1000, 900_000), billing.Id, app.Clock.GetUtcNow().AddDays(-40));
            Payment Money(decimal amount, bool isRefund, PaymentMethod method) => new()
            {
                InvoiceId = invoice.Id, PatientId = patient.Id, Amount = amount, IsRefund = isRefund, Method = method, Date = app.Today, RecordedBy = billing.Id, RecordedAt = app.Clock.GetUtcNow(), Reason = isRefund ? "x" : null,
            };
            Assert.Null(invoice.Pay(Money(60m, false, PaymentMethod.Card)));
            Assert.Null(invoice.Pay(Money(15.5m, false, PaymentMethod.Cash)));
            Assert.Null(invoice.Refund(Money(10m, true, PaymentMethod.Card)));
            await db.SaveChangesAsync(Ct);
        });
        var client = await app.SignedInAsync(billing);
        Assert.Equal(["£15.50", "£60.00", "£0.00", "£0.00", "£10.00", "£65.50"], Assert.Single(await Rows(client, Url("income", site)))[1..]);
        Assert.Equal(["10", "£100.00", "£65.50", "£34.50"], Assert.Single(await Rows(client, Url("outstanding", site)))[4..]);
    }

    [Fact]
    public async Task Doctors_see_their_own_activity_and_nurses_the_whole_site()
    {
        var site = await app.AddSiteAsync();
        var (one, two) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Doctor, site));
        await app.WithDbAsync(db => db.Users.Where(u => u.Id == one.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.DisplayName, "Dr One"), Ct));
        var now = app.Clock.GetUtcNow();
        foreach (var doctor in new[] { one, two })
        {
            var patient = await app.AddPatientAsync(doctor);
            await app.AddAppointmentAsync(patient, doctor, site, now.AddDays(-2));
            await app.WithDbAsync(async db =>
            {
                var visit = await db.Appointments.SingleAsync(a => a.PatientId == patient.Id, Ct);
                db.Add(new Consultation { AppointmentId = visit.Id, PatientId = patient.Id, ClinicianId = doctor.Id, StartedAt = visit.Start, CompletedAt = visit.End });
                await db.SaveChangesAsync(Ct);
            });
        }
        Assert.Equal(["Dr One", "1", "1", "0", "0", "0"], Assert.Single(await Rows(await app.SignedInAsync(one), Url("activity", site))));
        Assert.Equal(2, (await Rows(await app.SignedInAsync(await app.AddStaffAsync(Role.Nurse, site)), Url("activity", site))).Count);
    }

    [Fact]
    public async Task A_sent_report_is_a_link_to_someone_who_may_already_see_it()
    {
        var site = await app.AddSiteAsync();
        var (sender, colleague, doctor, elsewhere) = (await app.AddStaffAsync(Role.Billing, site), await app.AddStaffAsync(Role.Billing, site),
            await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Billing, await app.AddSiteAsync()));
        var client = await app.SignedInAsync(sender);
        var names = (await client.GetFromJsonAsync<JsonElement>($"/api/reports/income/recipients?siteId={site.Id}", Ct)).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(colleague.Id, names);
        Assert.DoesNotContain(names, id => id == doctor.Id || id == elsewhere.Id || id == sender.Id);

        async Task<HttpResponseMessage> Send(Guid to) => await client.PostAsJsonAsync("/api/reports/income/send", new SendReportRequest(site.Id, app.Today, app.Today, to), Ct);
        foreach (var wrong in new[] { doctor, elsewhere }) Assert.Equal(HttpStatusCode.BadRequest, (await Send(wrong.Id)).StatusCode);
        app.Mail.Answer = () => SendOutcome.NotConfigured;
        Assert.Contains("NotConfigured", await (await Send(colleague.Id)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        app.Mail.Answer = () => throw new IOException();
        Assert.Equal(HttpStatusCode.BadGateway, (await Send(colleague.Id)).StatusCode);
        app.Mail.Answer = () => SendOutcome.Sent;
        Assert.Equal(HttpStatusCode.OK, (await Send(colleague.Id)).StatusCode);
        var mail = Assert.Single(app.Mail.Sent);
        Assert.Equal(colleague.Email, mail.To);
        Assert.Contains($"/reports/income?site={site.Id}", mail.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("£", mail.Body, StringComparison.Ordinal);
    }
}
