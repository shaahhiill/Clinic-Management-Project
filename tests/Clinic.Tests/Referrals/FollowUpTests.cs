using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Referrals;
using Clinic.Tests.Support;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Referrals;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Referrals;

/// <summary>Moves the clock, so each class has its own application and database.</summary>
public sealed class FollowUpTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<HttpStatusCode> Post(HttpClient client, string url, object body) => (await client.PostAsync(url, JsonContent.Create(body, body.GetType(), options: Json.Options), Ct)).StatusCode;

    [Fact]
    public async Task It_opens_the_record_to_the_person_responsible_when_it_is_due_and_shows_on_their_list_until_done()
    {
        var site = await app.AddSiteAsync();
        var (doctor, nurse) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Nurse, site));
        var patient = await app.AddPatientAsync(doctor);
        var url = $"/api/patients/{patient.Id}/follow-ups";
        var request = new FollowUpRequest(Guid.NewGuid(), site.Id, app.Today.AddDays(10), nurse.Id, "Repeat blood pressure");
        var client = await app.SignedInAsync(doctor);
        Assert.Equal(HttpStatusCode.OK, await Post(client, url, request));
        Assert.Equal(HttpStatusCode.OK, await Post(client, url, request)); // A second click adds nothing.
        Assert.Equal(1, await app.QueryAsync(db => db.FollowUps.CountAsync(f => f.PatientId == patient.Id, Ct)));

        async Task<JsonElement> Mine() => await (await app.SignedInAsync(nurse)).GetFromJsonAsync<JsonElement>("/api/follow-ups/mine", Ct);
        async Task<HttpStatusCode> Open() => (await (await app.SignedInAsync(nurse)).GetAsync(url, Ct)).StatusCode;
        Assert.Equal((0, HttpStatusCode.NotFound), ((await Mine()).GetArrayLength(), await Open()));
        app.Clock.Advance(TimeSpan.FromDays(12));
        var item = (await Mine())[0];
        Assert.Equal((true, HttpStatusCode.OK), (item.GetProperty("isOverdue").GetBoolean(), await Open()));

        var done = new OutcomeRequest("Done, all well", item.GetProperty("version").GetUInt32());
        var asNurse = await app.SignedInAsync(nurse);
        Assert.Equal(HttpStatusCode.BadRequest, await Post(asNurse, $"{url}/{request.Id}/done", done with { Outcome = " " }));
        Assert.Equal(HttpStatusCode.NoContent, await Post(asNurse, $"{url}/{request.Id}/done", done));
        Assert.Equal(HttpStatusCode.Conflict, await Post(asNurse, $"{url}/{request.Id}/cancel", done));
        Assert.Equal((0, HttpStatusCode.OK), ((await Mine()).GetArrayLength(), await Open()));
        app.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.NotFound, await Open());
    }

    [Fact]
    public async Task Emergency_access_cannot_be_turned_into_lasting_access()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var patient = await app.AddPatientAsync();
        var client = await app.SignedInAsync(doctor);
        Assert.Equal(HttpStatusCode.OK, await Post(client, $"/api/patients/{patient.Id}/emergency-access", new EmergencyRequest("Collapsed in the waiting room")));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(client, $"/api/patients/{patient.Id}/follow-ups", new FollowUpRequest(Guid.NewGuid(), site.Id, app.Today, null, "See again")));
    }

    [Fact]
    public async Task Wrong_dates_and_people_are_refused_and_a_change_needs_the_current_version()
    {
        var (site, other) = (await app.AddSiteAsync(), await app.AddSiteAsync());
        var (doctor, reception, elsewhere) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Receptionist, site), await app.AddStaffAsync(Role.Nurse, other));
        var patient = await app.AddPatientAsync(doctor);
        var url = $"/api/patients/{patient.Id}/follow-ups";
        var client = await app.SignedInAsync(doctor);
        var good = new FollowUpRequest(Guid.NewGuid(), site.Id, app.Today, null, "Call");
        foreach (var wrong in new[] { good with { DueOn = app.Today.AddDays(-1) }, good with { DueOn = app.Today.AddYears(6) }, good with { ResponsibleId = reception.Id },
            good with { ResponsibleId = elsewhere.Id }, good with { SiteId = other.Id }, good with { Reason = "" } })
            Assert.Equal(HttpStatusCode.BadRequest, await Post(client, url, wrong));
        Assert.Equal(HttpStatusCode.OK, await Post(client, url, good));

        var version = await app.QueryAsync(db => db.FollowUps.Where(f => f.Id == good.Id).Select(f => f.Version).SingleAsync(Ct));
        var change = new FollowUpChange(app.Today.AddDays(3), doctor.Id, version);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"{url}/{good.Id}", change, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"{url}/{good.Id}", change with { DueOn = app.Today.AddDays(9) }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Reception_sees_dates_and_nothing_clinical()
    {
        var site = await app.AddSiteAsync();
        var (doctor, reception) = (await app.AddStaffAsync(Role.Doctor, site), await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site)));
        var patient = await app.AddPatientAsync(doctor);
        var client = await app.SignedInAsync(doctor);
        Assert.Equal(HttpStatusCode.OK, await Post(client, $"/api/patients/{patient.Id}/follow-ups", new FollowUpRequest(Guid.NewGuid(), site.Id, app.Today, null, "SECRET reason")));
        Assert.Equal(HttpStatusCode.OK, await Post(client, $"/api/patients/{patient.Id}/referrals",
            new ReferralRequest(Guid.NewGuid(), site.Id, ReferralUrgency.Routine, "SECRET specialty", "SECRET clinic", "SECRET letter")));
        foreach (var url in new[] { $"/api/follow-ups?siteId={site.Id}&view=Due&page=1", $"/api/patients/{patient.Id}/follow-ups", $"/api/patients/{patient.Id}/referrals" })
        {
            var text = await reception.GetStringAsync(url, Ct);
            Assert.Contains("version", text, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
            Assert.Contains("SECRET", await client.GetStringAsync(url, Ct), StringComparison.Ordinal);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await reception.GetAsync($"/api/referrals?siteId={site.Id}&page=1", Ct)).StatusCode);
    }
}

public sealed class ReferralTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void It_moves_forward_and_keeps_every_step()
    {
        var me = Guid.NewGuid();
        Referral New() => new Referral
        {
            PatientId = me, SiteId = me, AuthorId = me, Specialty = "x", Destination = "x", Urgency = ReferralUrgency.Routine, Letter = "x", WrittenAt = Now,
        }.Begin();
        var referral = New();
        Assert.NotNull(referral.Book(new(2027, 2, 1), me, Now));
        Assert.NotNull(referral.Close("Seen", me, Now));
        Assert.Null(referral.Send(null, me, Now));
        Assert.NotNull(referral.Send(null, me, Now));
        Assert.Null(referral.Book(new(2027, 2, 1), me, Now));
        Assert.Null(referral.Book(new(2027, 3, 1), me, Now)); // The hospital moved it.
        Assert.Null(referral.Close("Seen", me, Now));
        Assert.NotNull(referral.Cancel("Late", me, Now));
        Assert.Equal([null, null, new(2027, 2, 1), new(2027, 3, 1), null], referral.Steps.Select(s => s.AppointmentOn));
        Assert.Null(New().Cancel("Wrong patient", me, Now));
    }

    [Fact]
    public async Task Letter_is_written_sent_printed_and_locked()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var patient = await app.AddPatientAsync(doctor);
        var client = await app.SignedInAsync(doctor);
        var url = $"/api/patients/{patient.Id}/referrals";
        var request = new ReferralRequest(Guid.NewGuid(), site.Id, ReferralUrgency.Urgent, "Cardiology", "Example Hospital", "Dear colleague");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(url, request, Ct)).StatusCode);
        async Task<uint> Version() => await app.QueryAsync(db => db.Referrals.Where(r => r.Id == request.Id).Select(r => r.Version).SingleAsync(Ct));

        var sent = new SentRequest("By post", await Version());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"{url}/{request.Id}/sent", sent, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{url}/{request.Id}/sent", sent, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{url}/{request.Id}/booked", new BookedRequest(app.Today.AddYears(20), await Version()), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"{url}/{request.Id}/booked", new BookedRequest(app.Today.AddDays(9), await Version()), Ct)).StatusCode);

        var pdf = await client.GetByteArrayAsync($"{url}/{request.Id}/print", Ct);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.PatientId == patient.Id && e.Action == AuditActions.Printed, Ct)));
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>($"/api/referrals?siteId={site.Id}&page=1", Ct)).GetProperty("total").GetInt32());

        foreach (var login in new[] { "App", "Owner" })
        {
            await using var connection = new NpgsqlConnection(app.Connection(login));
            await connection.OpenAsync(Ct);
            foreach (var sql in new[] { "UPDATE referral SET letter = 'x'", "DELETE FROM referral", "UPDATE referral_step SET note = 'x'", "DELETE FROM referral_step", "TRUNCATE referral CASCADE" })
            {
                await using var command = new NpgsqlCommand(sql, connection);
                await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            }
        }
    }
}
