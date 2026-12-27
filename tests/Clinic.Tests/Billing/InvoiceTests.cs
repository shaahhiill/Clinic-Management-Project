using System.Net;
using System.Net.Http.Json;
using System.Text;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Billing;
using Clinic.Web.Features.Patients;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Billing;

public sealed class InvoiceTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private sealed record Setup(Site Site, Patient Patient, HttpClient Billing);

    private async Task<Setup> Ready()
    {
        var site = await app.AddSiteAsync();
        return new(site, await app.AddPatientAsync(), await app.SignedInAsync(await app.AddStaffAsync(Role.Billing, site)));
    }

    private async Task<Service> Offer(decimal price, decimal? vat = null)
    {
        var service = new Service { Code = $"{Guid.NewGuid():N}"[..12], Name = "Something", Price = price, VatPercent = vat };
        await app.WithDbAsync(async db =>
        {
            db.Add(service);
            await db.SaveChangesAsync(Ct);
        });
        return service;
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string url, object body) => client.PostAsJsonAsync(url, body, Json, Ct);

    private static async Task<InvoiceDetails> Get(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<InvoiceDetails>($"/api/invoices/{id}", Json, Ct))!;

    private static async Task<Guid> Draft(Setup s, Service service, int quantity = 1, Guid? visit = null)
    {
        var response = await Post(s.Billing, $"/api/patients/{s.Patient.Id}/invoices", new NewInvoiceRequest(Guid.NewGuid(), s.Site.Id, visit, [new(service.Id, quantity)]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<Guid>(Ct);
    }

    private static async Task<HttpResponseMessage> Issue(Setup s, Guid id)
    {
        var draft = await Get(s.Billing, id);
        return await Post(s.Billing, $"/api/invoices/{id}/issue", new IssueInvoiceRequest(draft.Invoice.Total, draft.Version));
    }

    private async Task<Guid> Issued(Setup s, decimal price)
    {
        var id = await Draft(s, await Offer(price));
        Assert.Equal(HttpStatusCode.NoContent, (await Issue(s, id)).StatusCode);
        return id;
    }

    private PaymentRequest Cash(decimal amount) => new(Guid.NewGuid(), amount, PaymentMethod.Cash, null, app.Today);

    [Fact]
    public async Task An_invoice_goes_from_draft_to_paid()
    {
        var s = await Ready();
        var id = await Draft(s, await Offer(62.50m, 20), 2);
        Assert.Equal((InvoiceStatus.Draft, 150m, (string?)null), ((await Get(s.Billing, id)).Invoice.Status, (await Get(s.Billing, id)).Invoice.Total, (await Get(s.Billing, id)).Invoice.Reference));
        Assert.Equal(HttpStatusCode.Conflict, (await s.Billing.GetAsync($"/api/invoices/{id}/print", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Issue(s, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Issue(s, id)).StatusCode);

        // Reception can take the money, but cannot credit or refund it.
        var reception = await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, s.Site));
        Assert.Equal(HttpStatusCode.NoContent, (await Post(reception, $"/api/invoices/{id}/payments", Cash(50))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(reception, $"/api/invoices/{id}/refunds", new RefundRequest(Guid.NewGuid(), 50, PaymentMethod.Cash, "x"))).StatusCode);

        var page = (await s.Billing.GetFromJsonAsync<InvoicePage>($"/api/invoices?siteId={s.Site.Id}&view=Owed&page=1", Json, Ct))!;
        Assert.Equal((100m, 0m, InvoiceStatus.PartPaid), (page.Owed, page.Overdue, Assert.Single(page.Items).Status));
        Assert.Equal(100m, (await s.Billing.GetFromJsonAsync<PatientInvoices>($"/api/patients/{s.Patient.Id}/invoices", Json, Ct))!.Owed);

        await Post(s.Billing, $"/api/invoices/{id}/payments", Cash(100));
        Assert.Equal((InvoiceStatus.Paid, 0m), ((await Get(s.Billing, id)).Invoice.Status, (await Get(s.Billing, id)).Invoice.Balance));
        Assert.Empty((await s.Billing.GetFromJsonAsync<InvoicePage>($"/api/invoices?siteId={s.Site.Id}&view=Owed&page=1", Json, Ct))!.Items);
        var pdf = await s.Billing.GetByteArrayAsync($"/api/invoices/{id}/print", Ct);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf[..4]));
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.PatientId == s.Patient.Id && e.Action == AuditActions.Printed, Ct)));
    }

    [Fact]
    public async Task Prices_are_fixed_on_issue_and_never_change_without_being_seen()
    {
        var s = await Ready();
        var service = await Offer(80);
        var id = await Draft(s, service);
        var seen = await Get(s.Billing, id);
        Task Reprice(decimal price) => app.WithDbAsync(db => db.Services.Where(x => x.Id == service.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Price, price), Ct));

        await Reprice(95);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(s.Billing, $"/api/invoices/{id}/issue", new IssueInvoiceRequest(seen.Invoice.Total, seen.Version))).StatusCode);
        Assert.Equal(95, (await Get(s.Billing, id)).Invoice.Total);
        Assert.Equal(HttpStatusCode.NoContent, (await Issue(s, id)).StatusCode);
        await Reprice(200);
        Assert.Equal(95, (await Get(s.Billing, id)).Invoice.Total);
    }

    [Fact]
    public async Task Repeated_clicks_and_two_desks_take_the_money_once()
    {
        var s = await Ready();
        var id = await Issued(s, 100);
        var payment = Cash(60);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Billing, $"/api/invoices/{id}/payments", payment)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Billing, $"/api/invoices/{id}/payments", payment)).StatusCode);
        Assert.Equal(40, (await Get(s.Billing, id)).Invoice.Balance);

        var together = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Post(s.Billing, $"/api/invoices/{id}/payments", Cash(40))));
        Assert.Single(together, r => r.StatusCode is HttpStatusCode.NoContent);
        Assert.All(together, r => Assert.True(r.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Conflict));
        var after = await Get(s.Billing, id);
        Assert.Equal((0m, 2), (after.Invoice.Balance, after.Payments.Count));
    }

    [Fact]
    public async Task Invoices_issued_together_get_numbers_in_order_without_gaps()
    {
        var s = await Ready();
        var service = await Offer(10);
        var drafts = new List<Guid>();
        for (var i = 0; i < 5; i++) drafts.Add(await Draft(s, service));
        Assert.All(await Task.WhenAll(drafts.Select(d => Issue(s, d))), r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        var numbers = await app.QueryAsync(db => db.Invoices.Where(i => i.Number != null).Select(i => i.Number!.Value).OrderBy(n => n).ToListAsync(Ct));
        Assert.Equal(Enumerable.Range(1, numbers.Count), numbers);
    }

    [Fact]
    public async Task Credit_and_refund_need_a_reason_and_stay_within_the_invoice()
    {
        var s = await Ready();
        var id = await Issued(s, 100);
        await Post(s.Billing, $"/api/invoices/{id}/payments", Cash(100));
        var (credits, refunds) = ($"/api/invoices/{id}/credit-notes", $"/api/invoices/{id}/refunds");
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(s.Billing, credits, new CreditRequest(Guid.NewGuid(), 10, " "))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(s.Billing, credits, new CreditRequest(Guid.NewGuid(), 100.01m, "Wrong"))).StatusCode);
        var credit = new CreditRequest(Guid.NewGuid(), 30, "Wrong service");
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Billing, credits, credit)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Billing, credits, credit)).StatusCode);
        Assert.Equal((InvoiceStatus.RefundDue, -30m), ((await Get(s.Billing, id)).Invoice.Status, (await Get(s.Billing, id)).Invoice.Balance));
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Billing, refunds, new RefundRequest(Guid.NewGuid(), 30, PaymentMethod.Card, "Credited"))).StatusCode);
        var after = await Get(s.Billing, id);
        Assert.Equal((InvoiceStatus.Paid, 70m, 30m), (after.Invoice.Status, after.Paid, after.Credited));
        Assert.StartsWith("CN-", Assert.Single(after.CreditNotes).Reference, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, null, 0)]
    [InlineData(-5, null, 0)]
    [InlineData(1.005, null, 0)]
    [InlineData(5, "4929 1234 5678 9012", 0)] // Looks like a card number.
    [InlineData(5, null, 1)]
    [InlineData(5, null, -1)]
    public async Task Impossible_payments_are_refused(double amount, string? reference, int days)
    {
        var s = await Ready();
        var id = await Issued(s, 100);
        var request = new PaymentRequest(Guid.NewGuid(), (decimal)amount, PaymentMethod.Card, reference, app.Today.AddDays(days));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(s.Billing, $"/api/invoices/{id}/payments", request)).StatusCode);
    }

    [Fact]
    public async Task Staff_from_another_site_cannot_reach_an_invoice_and_still_see_debts_of_a_closed_one()
    {
        var s = await Ready();
        var id = await Issued(s, 100);
        var other = await app.SignedInAsync(await app.AddStaffAsync(Role.Billing, await app.AddSiteAsync()));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/invoices/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/invoices/{id}/print", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/invoices?siteId={s.Site.Id}&view=All&page=1", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(other, $"/api/invoices/{id}/payments", Cash(5))).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<PatientInvoices>($"/api/patients/{s.Patient.Id}/invoices", Json, Ct))!.Items);
        var draft = new NewInvoiceRequest(Guid.NewGuid(), s.Site.Id, null, [new((await Offer(1)).Id, 1)]);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(other, $"/api/patients/{s.Patient.Id}/invoices", draft)).StatusCode);

        await app.WithDbAsync(db => db.Sites.Where(x => x.Id == s.Site.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, false), Ct));
        Assert.Equal(100, (await Get(s.Billing, id)).Invoice.Balance);
    }

    [Fact]
    public async Task Drafts_can_be_edited_and_deleted_but_not_over_someone_elses_change()
    {
        var s = await Ready();
        var (one, two) = (await Offer(10), await Offer(10));
        var id = await Draft(s, one);
        var version = (await Get(s.Billing, id)).Version;
        Task<HttpResponseMessage> Edit(Service service) => s.Billing.PutAsJsonAsync($"/api/invoices/{id}", new DraftRequest([new(service.Id, 1)], version), Json, Ct);
        Assert.Equal(HttpStatusCode.NoContent, (await Edit(two)).StatusCode); // The same total, but still a change.
        Assert.Equal(HttpStatusCode.Conflict, (await Edit(one)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Billing.DeleteAsync($"/api/invoices/{id}?version={version}", Ct)).StatusCode);
        var now = await Get(s.Billing, id);
        Assert.Equal(two.Id, Assert.Single(now.Lines).ServiceId);
        Assert.Equal(HttpStatusCode.NoContent, (await s.Billing.DeleteAsync($"/api/invoices/{id}?version={now.Version}", Ct)).StatusCode);

        var issued = await Issued(s, 5);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Billing.DeleteAsync($"/api/invoices/{issued}?version={(await Get(s.Billing, issued)).Version}", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_finished_visit_waits_to_be_invoiced_once()
    {
        var s = await Ready();
        var doctor = await app.AddStaffAsync(Role.Doctor, s.Site);
        async Task<Guid> Visit(int hours)
        {
            var start = app.Clock.GetUtcNow().AddHours(hours);
            await app.AddAppointmentAsync(s.Patient, doctor, s.Site, start);
            return await app.QueryAsync(async db =>
            {
                var a = await db.Appointments.SingleAsync(x => x.PatientId == s.Patient.Id && x.Start == start, Ct);
                a.MoveTo(AppointmentStatus.Arrived, doctor.Id, start);
                a.MoveTo(AppointmentStatus.InConsultation, doctor.Id, start);
                a.MoveTo(AppointmentStatus.Completed, doctor.Id, start);
                await db.SaveChangesAsync(Ct);
                return a.Id;
            });
        }
        async Task<IEnumerable<Guid>> Waiting() =>
            (await s.Billing.GetFromJsonAsync<VisitsToInvoice>($"/api/invoices/visits?siteId={s.Site.Id}&page=1", Json, Ct))!.Items.Select(v => v.AppointmentId);

        var (first, second) = (await Visit(-5), await Visit(-3));
        Assert.Equal([first, second], await Waiting());
        var id = await Draft(s, await Offer(50), 1, first);
        Assert.Equal([second], await Waiting());
        var again = new NewInvoiceRequest(Guid.NewGuid(), s.Site.Id, first, [new((await Offer(1)).Id, 1)]);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(s.Billing, $"/api/patients/{s.Patient.Id}/invoices", again)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Billing, $"/api/invoices/visits/{second}/no-charge", new ReasonRequest("Staff member"))).StatusCode);
        Assert.Empty(await Waiting());

        // Once fully credited, the visit can be charged again.
        await Issue(s, id);
        await Post(s.Billing, $"/api/invoices/{id}/credit-notes", new CreditRequest(Guid.NewGuid(), 50, "Wrong service"));
        Assert.Equal([first], await Waiting());
        Assert.Equal(HttpStatusCode.OK, (await Post(s.Billing, $"/api/patients/{s.Patient.Id}/invoices", again)).StatusCode);

        var stranger = await app.AddPatientAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(s.Billing, $"/api/patients/{stranger.Id}/invoices", again with { Id = Guid.NewGuid() })).StatusCode);
    }

    [Theory]
    [InlineData("UPDATE invoice SET total = 1 WHERE id = '{0}'")]
    [InlineData("UPDATE invoice SET issued_at = NULL, number = NULL WHERE id = '{0}'")]
    [InlineData("DELETE FROM invoice WHERE id = '{0}'")]
    [InlineData("UPDATE invoice_line SET unit_price = 1 WHERE invoice_id = '{0}'")]
    [InlineData("DELETE FROM invoice_line WHERE invoice_id = '{0}'")]
    [InlineData("UPDATE invoice SET paid = 100.01 WHERE id = '{0}'")]
    [InlineData("UPDATE payment SET amount = 1 WHERE invoice_id = '{0}'")]
    [InlineData("DELETE FROM payment WHERE invoice_id = '{0}'")]
    [InlineData("UPDATE credit_note SET amount = 1 WHERE invoice_id = '{0}'")]
    public async Task The_database_refuses_to_rewrite_what_was_issued_even_for_its_owner(string sql)
    {
        var s = await Ready();
        var id = await Issued(s, 100);
        await Post(s.Billing, $"/api/invoices/{id}/payments", Cash(10));
        await Post(s.Billing, $"/api/invoices/{id}/credit-notes", new CreditRequest(Guid.NewGuid(), 10, "x"));
        await using var connection = new NpgsqlConnection(app.Connection("Owner"));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql.Replace("{0}", $"{id}", StringComparison.Ordinal), connection);
        await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
    }

    [Fact]
    public async Task Services_are_checked_and_codes_are_unique()
    {
        var s = await Ready();
        var request = new ServiceRequest($"a{Guid.NewGuid():N}"[..10], "Dressing", 12.50m, null, true, 0);
        Assert.Equal(HttpStatusCode.OK, (await Post(s.Billing, "/api/services", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(s.Billing, "/api/services", request with { Code = request.Code.ToUpperInvariant() })).StatusCode);
        foreach (var bad in new[] { request with { Price = -1 }, request with { Price = 1.999m }, request with { VatPercent = 101 }, request with { Name = "" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(s.Billing, "/api/services", bad with { Code = "NEW" })).StatusCode);
    }
}
