using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Tests.Support;
using Clinic.Web.Features.Administration;
using Clinic.Web.Features.Patients;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Administration;

/// <summary>Changes rules that every other test relies on, so it has its own application and database.</summary>
public sealed class SettingsTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private async Task<(HttpClient Admin, SettingsModel Now)> Load()
    {
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        return (admin, (await admin.GetFromJsonAsync<SettingsModel>("/api/settings", Ct))!);
    }

    private static async Task<HttpStatusCode> Save(HttpClient admin, SettingsModel settings) => (await admin.PutAsJsonAsync("/api/settings", settings, Ct)).StatusCode;

    [Fact]
    public async Task A_change_decides_at_once_who_can_open_a_record()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var patient = await app.AddPatientAsync();
        await app.AddAppointmentAsync(patient, doctor, site, app.Clock.GetUtcNow().AddDays(5));
        var client = await app.SignedInAsync(doctor);
        async Task<HttpStatusCode> Open() => (await client.GetAsync($"/api/patients/{patient.Id}", Ct)).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await Open());

        var (admin, now) = await Load();
        Assert.Equal(HttpStatusCode.NoContent, await Save(admin, now with { BookingDaysBefore = 3, EmergencyHours = 2 }));
        Assert.Equal(HttpStatusCode.NotFound, await Open());
        var until = await (await client.PostAsJsonAsync($"/api/patients/{patient.Id}/emergency-access", new EmergencyRequest("Collapsed in the waiting room"), Ct)).Content.ReadFromJsonAsync<DateTimeOffset>(Ct);
        Assert.InRange(until - app.Clock.GetUtcNow(), TimeSpan.FromMinutes(118), TimeSpan.FromHours(2));

        // An old screen must not undo what someone else has just decided.
        Assert.Equal(HttpStatusCode.Conflict, await Save(admin, now));
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.RecordType == "Settings" && e.Action == AuditActions.Updated && e.Fields.Contains("EmergencyHours"), Ct)));
    }

    [Fact]
    public async Task Values_outside_the_limits_are_refused_here_and_in_the_database()
    {
        var (admin, now) = await Load();
        foreach (var wrong in new[] { now with { BookingDaysBefore = 15 }, now with { BookingDaysAfter = 0 }, now with { EmergencyHours = 13 }, now with { FollowUpDaysAhead = 0 },
            now with { InvoiceDaysToPay = -1 }, now with { StockExpiringDays = 6 }, now with { ReminderHoursBefore = 169 }, now with { OrganisationName = " " } })
            Assert.Equal(HttpStatusCode.BadRequest, await Save(admin, wrong));
        await using var connection = new NpgsqlConnection(app.Connection("App"));
        await connection.OpenAsync(Ct);
        foreach (var sql in new[] { "UPDATE settings SET emergency_hours = 900", "DELETE FROM settings", "INSERT INTO settings SELECT * FROM settings" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        }
    }
}

public sealed class AuditSearchTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_log_can_be_searched_by_patient_person_and_action_and_reading_it_is_logged()
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var (one, two) = (await app.AddPatientAsync(doctor), await app.AddPatientAsync(doctor));
        var client = await app.SignedInAsync(doctor);
        foreach (var url in new[] { $"/api/patients/{one.Id}", $"/api/patients/{one.Id}/history", $"/api/patients/{two.Id}" }) await client.GetAsync(url, Ct);

        var admin = await app.AddUserAsync(Role.Admin);
        var reader = await app.SignedInAsync(admin);
        var clinicId = await app.QueryAsync(db => db.Patients.Where(p => p.Id == one.Id).Select(p => p.ClinicId).SingleAsync(Ct));
        var all = new AuditSearch(app.Today, app.Today, null, null, null, 1);
        async Task<List<JsonElement>> Find(AuditSearch search) =>
            [.. (await (await reader.PostAsJsonAsync("/api/audit/search", search, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray()];

        var found = await Find(all with { UserId = doctor.Id, ClinicId = clinicId, Action = AuditActions.Viewed });
        Assert.Equal(["History", "Record"], found.Select(e => e.GetProperty("subject").GetString()));
        Assert.All(found, e => Assert.Equal((doctor.DisplayName, clinicId), (e.GetProperty("person").GetString(), e.GetProperty("clinicId").GetString())));
        Assert.Equal(3, (await Find(all with { UserId = doctor.Id, Action = AuditActions.Viewed })).Count);
        Assert.Empty(await Find(all with { From = app.Today.AddDays(-9), To = app.Today.AddDays(-8) }));
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.UserId == admin.Id && e.RecordType == "Audit log" && e.PatientId == one.Id, Ct)));

        foreach (var wrong in new[] { all with { To = app.Today.AddDays(-1) }, all with { From = app.Today.AddDays(-400) }, all with { ClinicId = "C-999999" }, all with { ClinicId = "nobody" }, all with { Page = 0 } })
            Assert.Equal(HttpStatusCode.BadRequest, (await reader.PostAsJsonAsync("/api/audit/search", wrong, Ct)).StatusCode);
    }
}
