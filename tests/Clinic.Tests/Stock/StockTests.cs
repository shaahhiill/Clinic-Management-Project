using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Medicines;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Stock;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Stock;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Stock;

public sealed class StockRuleTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static readonly Guid Me = Guid.NewGuid();

    private static StockItem Item(int reorderAt = 10) => new() { SiteId = Me, MedicationId = Me, Unit = "tablets", ReorderAt = reorderAt };
    private static string? Receive(StockItem item, string number, DateOnly expires, int quantity) => item.Receive(Guid.NewGuid(), number, expires, quantity, "Delivery", Me, Now);

    [Fact]
    public void A_batch_can_be_used_on_its_last_day_and_not_after()
    {
        var item = Item();
        Assert.Null(Receive(item, "A", Today, 30));
        Assert.Null(item.Batches[0].Move(Guid.NewGuid(), MovementType.Issued, 1, "x", Me, Now));
        Assert.NotNull(item.Batches[0].Move(Guid.NewGuid(), MovementType.Issued, 1, "x", Me, Now.AddDays(1)));
        Assert.Null(item.Batches[0].Move(Guid.NewGuid(), MovementType.Disposed, 29, "Expired", Me, Now.AddDays(1)));
        Assert.NotNull(Receive(item, "B", Today.AddDays(-1), 30));
    }

    [Fact]
    public void Quantity_never_goes_below_zero_and_every_movement_keeps_the_balance()
    {
        var item = Item();
        Receive(item, "A", Today.AddDays(90), 30);
        var batch = item.Batches[0];
        Assert.NotNull(batch.Move(Guid.NewGuid(), MovementType.Issued, 31, "x", Me, Now));
        Assert.NotNull(batch.Move(Guid.NewGuid(), MovementType.Issued, 0, "x", Me, Now));
        Assert.Null(batch.Move(Guid.NewGuid(), MovementType.Issued, 12, "x", Me, Now));
        Assert.Null(batch.Move(Guid.NewGuid(), MovementType.Counted, 17, "One missing", Me, Now));
        Assert.Null(batch.Move(Guid.NewGuid(), MovementType.Counted, 0, "None there", Me, Now));
        Assert.Equal([(30, 30), (-12, 18), (-1, 17), (-17, 0)], batch.Movements.Select(m => (m.Change, m.Balance)));
        Assert.Equal(batch.Quantity, batch.Movements.Sum(m => m.Change));
    }

    [Fact]
    public void The_same_batch_is_added_to_and_a_different_date_is_questioned()
    {
        var item = Item();
        Receive(item, "ab1", Today.AddDays(90), 30);
        Assert.Null(Receive(item, "AB1", Today.AddDays(90), 5));
        Assert.Equal(35, Assert.Single(item.Batches).Quantity);
        Assert.NotNull(Receive(item, "AB1", Today.AddDays(91), 5));
    }

    [Fact]
    public void Low_counts_only_what_can_still_be_used()
    {
        var item = Item(reorderAt: 10);
        Assert.True(item.IsLow(Today));
        Receive(item, "A", Today.AddDays(5), 50);
        Receive(item, "B", Today.AddDays(400), 11);
        Assert.False(item.IsLow(Today));
        Assert.False(item.IsLow(Today.AddDays(6)));
        item.Batches[1].Move(Guid.NewGuid(), MovementType.Issued, 1, "x", Me, Now);
        Assert.True(item.IsLow(Today.AddDays(6)));
        Assert.Equal([true, false], item.Batches.Select(b => b.IsExpiringSoon(Today, 60)));
    }
}

public sealed class StockTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private sealed record Setup(Site Site, User Nurse, HttpClient Client, Medication Medicine, Guid ItemId);

    private async Task<Setup> Ready(params string[] groups)
    {
        var site = await app.AddSiteAsync();
        var nurse = await app.AddStaffAsync(Role.Nurse, site);
        var medicine = new Medication { Name = $"M{Guid.NewGuid():N}"[..12], Strength = "1 mg", Form = "tablets", AllergyGroups = groups, IsSample = true };
        await app.WithDbAsync(async db =>
        {
            db.Add(medicine);
            await db.SaveChangesAsync(Ct);
        });
        var client = await app.SignedInAsync(nurse);
        var added = await Post(client, "/api/stock", new NewStockRequest(site.Id, medicine.Id, "tablets", 10));
        return new(site, nurse, client, medicine, await added.Content.ReadFromJsonAsync<Guid>(Ct));
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string url, object body) => client.PostAsync(url, JsonContent.Create(body, body.GetType(), options: Json.Options), Ct);

    private async Task<StockBatch> Deliver(Setup s, int quantity, int days = 200)
    {
        var number = $"B{Guid.NewGuid():N}"[..10];
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Client, $"/api/stock/{s.ItemId}/receipts", new ReceiptRequest(Guid.NewGuid(), number, app.Today.AddDays(days), quantity, "Delivery 1"))).StatusCode);
        return await app.QueryAsync(db => db.Set<StockBatch>().AsNoTracking().SingleAsync(b => b.Number == number, Ct));
    }

    private Task<int> Left(StockBatch batch) => app.QueryAsync(db => db.Set<StockBatch>().Where(b => b.Id == batch.Id).Select(b => b.Quantity).SingleAsync(Ct));

    private static async Task<HttpStatusCode> Move(Setup s, StockBatch batch, MovementType type, int quantity, string reason = "Used in clinic", Guid? id = null) =>
        (await Post(s.Client, $"/api/stock/batches/{batch.Id}/movements", new MovementRequest(id ?? Guid.NewGuid(), type, quantity, reason, batch.Version))).StatusCode;

    [Fact]
    public async Task Movements_need_a_reason_happen_once_and_stop_at_zero()
    {
        var s = await Ready();
        var batch = await Deliver(s, 20);
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent, await Move(s, batch, MovementType.Issued, 5, id: id));
        Assert.Equal(HttpStatusCode.NoContent, await Move(s, batch, MovementType.Issued, 5, id: id));
        Assert.Equal(15, await Left(batch));
        Assert.Equal(HttpStatusCode.BadRequest, await Move(s, batch, MovementType.Issued, 1, " "));
        Assert.Equal(HttpStatusCode.BadRequest, await Move(s, batch, MovementType.Received, 1));
        Assert.Equal(HttpStatusCode.Conflict, await Move(s, batch, MovementType.Disposed, 16));
        // Counted against an old screen: someone has taken five since.
        Assert.Equal(HttpStatusCode.Conflict, await Move(s, batch, MovementType.Counted, 20));
        Assert.Equal(15, await Left(batch));

        // Ten people take two each at the same moment. What is recorded always adds up.
        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Move(s, batch, MovementType.Issued, 2)));
        Assert.Equal(15 - 2 * answers.Count(a => a is HttpStatusCode.NoContent), await Left(batch));
        Assert.All(answers, a => Assert.True(a is HttpStatusCode.NoContent or HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Stock_belongs_to_a_site_and_only_nurses_change_it()
    {
        var (here, there) = (await Ready(), await Ready());
        var batch = await Deliver(there, 20);
        Assert.Equal(HttpStatusCode.NotFound, await Move(here, batch, MovementType.Issued, 1));
        Assert.Equal(HttpStatusCode.NotFound, (await here.Client.GetAsync($"/api/stock?siteId={there.Site.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await here.Client.GetAsync($"/api/stock/{there.ItemId}/movements", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(here.Client, "/api/stock", new NewStockRequest(there.Site.Id, here.Medicine.Id, "tablets", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(here.Client, "/api/stock", new NewStockRequest(here.Site.Id, here.Medicine.Id, "tablets", 1))).StatusCode);
        var doctor = await app.SignedInAsync(await app.AddStaffAsync(Role.Doctor, there.Site));
        Assert.Equal(HttpStatusCode.OK, (await doctor.GetAsync($"/api/stock?siteId={there.Site.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(doctor, $"/api/stock/batches/{batch.Id}/movements", new MovementRequest(Guid.NewGuid(), MovementType.Issued, 1, "x", batch.Version))).StatusCode);
    }

    [Fact]
    public async Task List_warns_about_low_and_expiring_stock_with_the_soonest_first()
    {
        var s = await Ready();
        await Deliver(s, 8, days: 300);
        var soon = await Deliver(s, 2, days: 10);
        var item = Assert.Single((await s.Client.GetFromJsonAsync<JsonElement>($"/api/stock?siteId={s.Site.Id}", Ct)).EnumerateArray());
        Assert.Equal((10, true), (item.GetProperty("usable").GetInt32(), item.GetProperty("isLow").GetBoolean()));
        var first = item.GetProperty("batches")[0];
        Assert.Equal((soon.Number, true), (first.GetProperty("number").GetString(), first.GetProperty("isExpiringSoon").GetBoolean()));
    }

    private async Task<(Patient Patient, Guid Prescription, string Url)> Prescribed(Setup s, params Medication[] medicines)
    {
        var doctor = await app.AddStaffAsync(Role.Doctor, s.Site);
        var patient = await app.AddPatientAsync(doctor);
        await app.AddAppointmentAsync(patient, doctor, s.Site, app.Clock.GetUtcNow());
        var prescription = new Prescription { PatientId = patient.Id, PrescriberId = doctor.Id, IssuedAt = app.Clock.GetUtcNow(), RepeatsAllowed = 0 };
        foreach (var m in medicines)
            prescription.Items.Add(new PrescriptionItem
            {
                PrescriptionId = prescription.Id, PatientId = patient.Id, MedicationId = m.Id, Medicine = m.FullName, Dose = "1", Frequency = "Daily", Route = "By mouth", Quantity = "28 tablets", DurationDays = 28,
            });
        await app.WithDbAsync(async db =>
        {
            db.Add(prescription);
            await db.Patients.Where(p => p.Id == patient.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.AllergyStatus, AllergyStatus.NoneKnown), Ct);
            await db.SaveChangesAsync(Ct);
        });
        return (patient, prescription.Id, $"/api/patients/{patient.Id}/prescriptions/{prescription.Id}/stock");
    }

    [Fact]
    public async Task Giving_stock_to_a_patient_needs_a_current_prescription_for_that_medicine()
    {
        var s = await Ready();
        var batch = await Deliver(s, 60);
        var (patient, prescription, url) = await Prescribed(s, s.Medicine);
        var request = new SupplyRequest(Guid.NewGuid(), batch.Id, 28);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Client, url, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Client, url, request)).StatusCode);
        Assert.Equal(32, await Left(batch));
        var option = (await s.Client.GetFromJsonAsync<JsonElement>($"{url}?siteId={s.Site.Id}", Ct))[0];
        Assert.Equal(28, option.GetProperty("issuedBefore").GetInt32());
        // The batch is in the patient's record, so that a recall can reach them.
        var supply = (await s.Client.GetFromJsonAsync<JsonElement>($"/api/patients/{patient.Id}/prescriptions", Ct))[0].GetProperty("supplies")[0];
        Assert.Equal(batch.Number, supply.GetProperty("batch").GetString());

        var other = new Medication { Name = $"M{Guid.NewGuid():N}"[..12], Strength = "1 mg", Form = "tablets", AllergyGroups = [], IsSample = true };
        await app.WithDbAsync(async db =>
        {
            db.Add(other);
            await db.SaveChangesAsync(Ct);
        });
        var (_, _, wrong) = await Prescribed(s, other);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(s.Client, wrong, request with { Id = Guid.NewGuid() })).StatusCode);

        await app.WithDbAsync(async db =>
        {
            (await db.Prescriptions.SingleAsync(p => p.Id == prescription, Ct)).Cancel("Wrong", s.Nurse.Id, app.Clock.GetUtcNow());
            await db.SaveChangesAsync(Ct);
        });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(s.Client, url, request with { Id = Guid.NewGuid() })).StatusCode);
        Assert.Equal(32, await Left(batch));
    }

    [Fact]
    public async Task An_allergy_recorded_after_prescribing_stops_it()
    {
        var s = await Ready("penicillin");
        var batch = await Deliver(s, 60);
        var (patient, _, url) = await Prescribed(s, s.Medicine);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(s.Client, $"/api/patients/{patient.Id}/allergies", new AllergyRequest("Penicillin", "Rash", Severity.Severe))).StatusCode);
        var refused = await Post(s.Client, url, new SupplyRequest(Guid.NewGuid(), batch.Id, 1));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("allergy", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task History_names_patients_only_to_those_who_may_open_them()
    {
        var s = await Ready();
        var batch = await Deliver(s, 60);
        var (_, _, url) = await Prescribed(s, s.Medicine);
        await Post(s.Client, url, new SupplyRequest(Guid.NewGuid(), batch.Id, 28));
        async Task<JsonElement> Seen(User user) => (await (await app.SignedInAsync(user)).GetFromJsonAsync<JsonElement>($"/api/stock/{s.ItemId}/movements", Ct)).EnumerateArray().First(m => m.GetProperty("isForPatient").GetBoolean());
        Assert.Equal(JsonValueKind.String, (await Seen(s.Nurse)).GetProperty("patient").ValueKind);
        foreach (var user in new[] { await app.AddUserAsync(Role.Admin), await app.AddStaffAsync(Role.Doctor, s.Site) })
            Assert.Equal(JsonValueKind.Null, (await Seen(user)).GetProperty("patient").ValueKind);
    }

    [Fact]
    public async Task Database_refuses_changes_that_do_not_come_from_a_movement()
    {
        var s = await Ready();
        await Deliver(s, 60);
        foreach (var login in new[] { "App", "Owner" })
        {
            await using var connection = new NpgsqlConnection(app.Connection(login));
            await connection.OpenAsync(Ct);
            foreach (var sql in new[] { "UPDATE stock_batch SET quantity = quantity + 1", "UPDATE stock_batch SET quantity = -1", "UPDATE stock_batch SET expires_on = expires_on + 900",
                "UPDATE stock_item SET unit = 'boxes'", "DELETE FROM stock_batch", "UPDATE stock_movement SET change = 1", "DELETE FROM stock_movement", "TRUNCATE stock_item CASCADE" })
            {
                await using var command = new NpgsqlCommand(sql, connection);
                await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            }
        }
    }
}
