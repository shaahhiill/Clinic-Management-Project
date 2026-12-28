using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Labs;
using Clinic.Web.Features.Visits;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Labs;

public sealed class LabRuleTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly LabTest Number = new() { Name = "A", Unit = "g/L", Low = 10, High = 20, IsSample = true };
    private static readonly LabTest Words = new() { Name = "B", IsSample = true };

    private static LabOrder Placed() => LabOrder.Place(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Me, LabPriority.Routine, null, [Number, Words], Me, Now);

    private static NewResult A(LabOrder o, decimal? value, string? reason = null, string? text = null) => new(o.Items[0], Number, value, text, reason);
    private static NewResult B(LabOrder o, string? text, string? reason = null) => new(o.Items[1], Words, null, text, reason);

    [Theory]
    [InlineData(9.9999, LabFlag.Low)]
    [InlineData(10, LabFlag.InRange)]
    [InlineData(20, LabFlag.InRange)]
    [InlineData(20.0001, LabFlag.High)]
    [InlineData(-3, LabFlag.Low)]
    public void A_number_is_flagged_against_its_range(double value, LabFlag flag)
    {
        var order = Placed();
        order.Collect(Me, Now);
        Assert.Null(order.Enter([A(order, (decimal)value)], Me, Now));
        Assert.Equal(flag, order.Items[0].Current!.Flag);
    }

    [Fact]
    public void A_range_may_have_one_end_and_no_range_is_never_called_in_range()
    {
        LabFlag Flag(decimal? low, decimal? high) =>
            new LabResult { ItemId = Me, PatientId = Me, Number = 1, Value = 5, Low = low, High = high, EnteredBy = Me, EnteredAt = Now }.Flag;
        Assert.Equal([LabFlag.High, LabFlag.Low, LabFlag.InRange, LabFlag.NotChecked], [Flag(null, 4), Flag(6, null), Flag(null, 6), Flag(null, null)]);
    }

    [Fact]
    public void It_moves_one_step_at_a_time_and_keeps_every_step()
    {
        var order = Placed();
        Assert.NotNull(order.Enter([A(order, 15)], Me, Now)); // Not collected yet.
        Assert.NotNull(order.Review(null, Me, Now));
        Assert.Null(order.Collect(Me, Now));
        Assert.NotNull(order.Collect(Me, Now));
        Assert.Null(order.Enter([A(order, 15)], Me, Now));
        Assert.Equal(LabStatus.Collected, order.Status); // One of two is in.
        Assert.NotNull(order.Cancel("Not needed", Me, Now));
        Assert.Null(order.Enter([B(order, "Clear")], Me, Now));
        Assert.NotNull(order.Release(null, Me, Now)); // Not reviewed yet.
        Assert.Null(order.Review("Fine", Me, Now));
        Assert.Null(order.Release("All fine", Me, Now));
        Assert.Equal([LabStatus.Ordered, LabStatus.Collected, LabStatus.Resulted, LabStatus.Reviewed, LabStatus.Released], order.Steps.Select(s => s.Status));
    }

    [Fact]
    public void Correcting_needs_a_reason_keeps_the_original_and_needs_a_new_review()
    {
        var order = Placed();
        order.Collect(Me, Now);
        order.Enter([A(order, 15), B(order, "Clear")], Me, Now);
        order.Review(null, Me, Now);
        order.Release(null, Me, Now);
        // One of the two has no reason, so neither is taken.
        Assert.NotNull(order.Enter([A(order, 25, "Typed wrongly"), B(order, "Cloudy")], Me, Now));
        Assert.Equal(LabStatus.Released, order.Status);
        Assert.Null(order.Enter([A(order, 25, "Typed wrongly")], Me, Now));
        Assert.Equal((LabStatus.Resulted, 25m, 2), (order.Status, order.Items[0].Current!.Value, order.Items[0].Results.Count));
    }

    [Fact]
    public void A_result_is_a_number_or_words_and_words_are_never_flagged()
    {
        var order = Placed();
        order.Collect(Me, Now);
        Assert.NotNull(order.Enter([A(order, null)], Me, Now));
        Assert.NotNull(order.Enter([A(order, 15, null, "and words")], Me, Now));
        Assert.NotNull(order.Enter([new(order.Items[1], Words, 4, null, null)], Me, Now)); // Nothing to compare a number with.
        Assert.Null(order.Enter([A(order, null, null, "Sample damaged")], Me, Now));
        Assert.Equal(LabFlag.NotChecked, order.Items[0].Current!.Flag);
    }
}

public abstract class LabTestBase(ClinicApp app)
{
    protected static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    protected sealed record Setup(Site Site, User Doctor, User Nurse, Patient Patient, LabTest Test, HttpClient Client, HttpClient NurseClient)
    {
        public string Url => $"/api/patients/{Patient.Id}/labs";
        public LabOrderRequest Order(Guid? id = null) => new(id ?? Guid.NewGuid(), Site.Id, null, Doctor.Id, LabPriority.Routine, null, [Test.Id]);
    }

    protected async Task<Setup> Ready()
    {
        var site = await app.AddSiteAsync();
        var (doctor, nurse) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Nurse, site));
        var test = new LabTest { Name = $"Test {Guid.NewGuid():N}", Unit = "g/L", Low = 10, High = 20, IsSample = true };
        await app.WithDbAsync(async db =>
        {
            db.Add(test);
            await db.SaveChangesAsync(Ct);
        });
        return new(site, doctor, nurse, await app.AddPatientAsync(doctor), test, await app.SignedInAsync(doctor), await app.SignedInAsync(nurse));
    }

    protected async Task<LabOrder> Load(Guid id) =>
        await app.QueryAsync(db => db.LabOrders.AsNoTracking().Include(o => o.Items).ThenInclude(i => i.Results).Include(o => o.Steps).SingleAsync(o => o.Id == id, Ct));

    protected static Task<HttpResponseMessage> Post(HttpClient client, string url, object body) => client.PostAsync(url, JsonContent.Create(body, body.GetType(), options: Json.Options), Ct);

    protected static async Task<Guid> Placed(Setup s)
    {
        var order = s.Order();
        Assert.Equal(HttpStatusCode.OK, (await Post(s.Client, s.Url, order)).StatusCode);
        return order.Id;
    }

    protected async Task<HttpStatusCode> Step(Setup s, HttpClient client, Guid id, string step, string? note = null)
    {
        var version = (await Load(id)).Version;
        return (await Post(client, $"{s.Url}/{id}/{step}", step == "collect" ? new LabStepRequest(version) : new LabNoteRequest(note, version))).StatusCode;
    }

    protected async Task<HttpStatusCode> Enter(Setup s, HttpClient client, Guid id, decimal value, string? reason = null)
    {
        var order = await Load(id);
        return (await Post(client, $"{s.Url}/{id}/results", new LabResultsRequest([new(order.Items[0].Id, value, null, reason)], order.Version))).StatusCode;
    }
}

public sealed class LabTests(ClinicApp app) : LabTestBase(app), IClassFixture<ClinicApp>
{
    private readonly ClinicApp app = app;

    [Fact]
    public async Task From_order_to_release_and_correction()
    {
        var s = await Ready();
        var id = await Placed(s);
        Assert.Equal(HttpStatusCode.NoContent, await Step(s, s.NurseClient, id, "collect"));
        Assert.Equal(HttpStatusCode.NoContent, await Enter(s, s.NurseClient, id, 25.5m));
        Assert.Equal(HttpStatusCode.Forbidden, await Step(s, s.NurseClient, id, "review"));
        Assert.Equal(HttpStatusCode.NoContent, await Step(s, s.Client, id, "review", "Repeat in a month"));
        Assert.Equal(HttpStatusCode.Forbidden, await Step(s, s.NurseClient, id, "release"));
        Assert.Equal(HttpStatusCode.NoContent, await Step(s, s.Client, id, "release", "Please book a repeat test"));

        // The range on the result is the one from that day.
        await app.WithDbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE lab_test SET high = 30 WHERE id = {s.Test.Id}", Ct));
        var shown = (await s.Client.GetFromJsonAsync<JsonElement>(s.Url, Ct))[0];
        var result = shown.GetProperty("items")[0].GetProperty("results")[0];
        Assert.Equal(("Released", "High", 20m), (shown.GetProperty("status").GetString(), result.GetProperty("flag").GetString(), result.GetProperty("high").GetDecimal()));

        Assert.Equal(HttpStatusCode.Conflict, await Enter(s, s.Client, id, 15.5m)); // No reason.
        Assert.Equal(HttpStatusCode.NoContent, await Enter(s, s.Client, id, 15.5m, "Typed wrongly"));
        var after = await Load(id);
        Assert.Equal((LabStatus.Resulted, 2), (after.Status, after.Items[0].Results.Count));
    }

    [Fact]
    public async Task Ordering_twice_orders_once_and_wrong_choices_are_refused()
    {
        var s = await Ready();
        var order = s.Order();
        Assert.Equal(HttpStatusCode.OK, (await Post(s.Client, s.Url, order)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(s.Client, s.Url, order)).StatusCode);
        // Left empty, it means the doctor ordering. A nurse has to choose one.
        var mine = s.Order() with { ReviewerId = null };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(s.NurseClient, s.Url, mine)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(s.Client, s.Url, mine)).StatusCode);
        Assert.Equal(s.Doctor.Id, (await Load(mine.Id)).ReviewerId);
        Assert.Equal(2, await app.QueryAsync(db => db.LabOrders.CountAsync(o => o.PatientId == s.Patient.Id, Ct)));

        var elsewhere = await Ready();
        foreach (var wrong in new[]
        {
            s.Order() with { SiteId = elsewhere.Site.Id }, s.Order() with { ReviewerId = s.Nurse.Id }, s.Order() with { ReviewerId = elsewhere.Doctor.Id },
            s.Order() with { TestIds = [] }, s.Order() with { TestIds = [s.Test.Id, s.Test.Id] }, s.Order() with { ConsultationId = Guid.NewGuid() },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(s.Client, s.Url, wrong)).StatusCode);
    }

    [Fact]
    public async Task Nobody_acts_on_something_they_have_not_seen()
    {
        var s = await Ready();
        var id = await Placed(s);
        await Step(s, s.Client, id, "collect");
        await Enter(s, s.Client, id, 15);
        var seen = (await Load(id)).Version;
        await Enter(s, s.Client, id, 95, "Typed wrongly");
        Assert.Equal(HttpStatusCode.Conflict, (await Post(s.Client, $"{s.Url}/{id}/review", new LabNoteRequest("Normal", seen))).StatusCode);

        // Two people entering the same result: one is told.
        var order = await Load(id);
        var body = new LabResultsRequest([new(order.Items[0].Id, 16, null, "Checked again")], order.Version);
        var both = await Task.WhenAll(Post(s.Client, $"{s.Url}/{id}/results", body), Post(s.Client, $"{s.Url}/{id}/results", body));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());
    }

    [Theory]
    [InlineData("{\"itemId\":\"ITEM\",\"value\":1.23456,\"text\":null,\"correctionReason\":null}", HttpStatusCode.BadRequest)]
    [InlineData("{\"itemId\":\"ITEM\",\"value\":100000000,\"text\":null,\"correctionReason\":null}", HttpStatusCode.BadRequest)]
    [InlineData("{\"itemId\":\"9f0b5f0e-0000-4000-8000-000000000000\",\"value\":1,\"text\":null,\"correctionReason\":null}", HttpStatusCode.Conflict)]
    public async Task Impossible_results_are_refused(string result, HttpStatusCode expected)
    {
        var s = await Ready();
        var id = await Placed(s);
        await Step(s, s.Client, id, "collect");
        var order = await Load(id);
        var json = $"{{\"version\":{order.Version},\"results\":[{result.Replace("ITEM", $"{order.Items[0].Id}", StringComparison.Ordinal)}]}}";
        Assert.Equal(expected, (await s.Client.PostAsync($"{s.Url}/{id}/results", new StringContent(json, System.Text.Encoding.UTF8, "application/json"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Worklist_shows_urgent_first_only_this_site_and_logs_the_view()
    {
        var s = await Ready();
        var routine = await Placed(s);
        var urgent = s.Order() with { Priority = LabPriority.Urgent };
        await Post(s.Client, s.Url, urgent);
        var elsewhere = await Ready();
        await Placed(elsewhere);

        var list = await s.NurseClient.GetFromJsonAsync<JsonElement>($"/api/labs?siteId={s.Site.Id}&view=ToCollect&page=1", Ct);
        Assert.Equal([urgent.Id, routine], list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.NotFound, (await s.NurseClient.GetAsync($"/api/labs?siteId={elsewhere.Site.Id}&view=ToCollect&page=1", Ct)).StatusCode);
        Assert.Equal(1, await app.QueryAsync(db => db.AuditEvents.CountAsync(e => e.PatientId == s.Patient.Id && e.UserId == s.Nurse.Id && e.RecordType == "Lab list", Ct)));

        var stranger = await app.SignedInAsync(await app.AddStaffAsync(Role.Doctor, s.Site));
        Assert.Equal(0, (await stranger.GetFromJsonAsync<JsonElement>($"/api/labs?siteId={s.Site.Id}&view=ToCollect&page=1", Ct)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Previous_result_and_timeline_come_from_the_record()
    {
        var s = await Ready();
        foreach (var value in new[] { 12m, 25m })
        {
            var id = await Placed(s);
            await Step(s, s.Client, id, "collect");
            await Enter(s, s.Client, id, value);
        }
        var orders = await s.Client.GetFromJsonAsync<JsonElement>(s.Url, Ct);
        Assert.Equal(12m, orders[0].GetProperty("items")[0].GetProperty("previous").GetProperty("value").GetDecimal());
        Assert.Equal(JsonValueKind.Null, orders[1].GetProperty("items")[0].GetProperty("previous").ValueKind);
        var line = (await s.Client.GetFromJsonAsync<JsonElement>($"/api/patients/{s.Patient.Id}/timeline", Ct)).EnumerateArray()
            .First(i => i.GetProperty("kind").GetString() == nameof(TimelineKind.Labs)).GetProperty("lines")[0].GetString();
        Assert.Equal($"{s.Test.Name}: 25 g/L, high", line);
    }

    [Theory]
    [InlineData("App")]
    [InlineData("Owner")]
    public async Task Database_refuses_to_rewrite_results_and_steps(string login)
    {
        var s = await Ready();
        var id = await Placed(s);
        await Step(s, s.Client, id, "collect");
        await Enter(s, s.Client, id, 15);
        await using var connection = new NpgsqlConnection(app.Connection(login));
        await connection.OpenAsync(Ct);
        foreach (var sql in new[]
        {
            "UPDATE lab_result SET value = 1", "DELETE FROM lab_result", "UPDATE lab_step SET note = 'x'", "DELETE FROM lab_step", "UPDATE lab_order_item SET test = 'x'",
            "DELETE FROM lab_order_item", "DELETE FROM lab_order", "UPDATE lab_order SET patient_id = gen_random_uuid()", "TRUNCATE lab_order CASCADE",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        }
    }
}

/// <summary>Moves the clock, so it has its own application and database.</summary>
public sealed class LabAccessTests(ClinicApp app) : LabTestBase(app), IClassFixture<ClinicApp>
{
    private readonly ClinicApp app = app;

    [Fact]
    public async Task An_open_order_keeps_the_record_open_to_those_who_must_act_and_no_longer()
    {
        var s = await Ready();
        var reviewer = await app.AddStaffAsync(Role.Doctor, s.Site);
        var other = await app.SignedInAsync(await app.AddStaffAsync(Role.Nurse, await app.AddSiteAsync()));
        var asked = await app.SignedInAsync(reviewer);
        async Task<HttpStatusCode> Open(HttpClient client) => (await client.GetAsync(s.Url, Ct)).StatusCode;
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (await Open(s.NurseClient), await Open(asked)));

        var order = s.Order() with { ReviewerId = reviewer.Id };
        await Post(s.Client, s.Url, order);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NotFound), (await Open(s.NurseClient), await Open(asked), await Open(other)));
        // It is a reason to open the record, not to book the patient in and so keep it open for good.
        await app.AddShiftAsync(reviewer, s.Site, app.Today.AddDays(1));
        var booking = new BookingRequest(s.Patient.Id, s.Site.Id, new(reviewer.Id, null, app.Today.AddDays(1), new(10, 0), 15, null), AppointmentType.FollowUp, null);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(asked, "/api/appointments", booking)).StatusCode);

        await Step(s, s.NurseClient, order.Id, "collect");
        await Enter(s, s.NurseClient, order.Id, 15);
        // The rest of the day is left for putting a slip right.
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (await Open(s.NurseClient), await Open(asked)));
        app.Clock.Advance(TimeSpan.FromDays(1));
        var (nurse, doctor) = (await app.SignedInAsync(s.Nurse), await app.SignedInAsync(reviewer));
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.OK), (await Open(nurse), await Open(doctor)));
        Assert.Equal(HttpStatusCode.NoContent, await Step(s, doctor, order.Id, "review"));
        Assert.Equal(HttpStatusCode.NoContent, await Step(s, doctor, order.Id, "release"));
        app.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.NotFound, await Open(await app.SignedInAsync(reviewer)));
    }
}
