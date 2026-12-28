using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Visits;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Visits;

public sealed class ConsultationTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private sealed record Visit(Site Site, Patient Patient, User Doctor, HttpClient Client, Guid AppointmentId);

    /// <summary>A patient booked with a doctor now, and checked in unless told otherwise.</summary>
    private async Task<Visit> ArrivedAsync(bool isCheckedIn = true)
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var patient = await app.AddPatientAsync();
        await app.AddAppointmentAsync(patient, doctor, site, app.Clock.GetUtcNow());
        var id = await app.QueryAsync(db => db.Appointments.Where(a => a.PatientId == patient.Id).Select(a => a.Id).SingleAsync(Ct));
        var client = await app.SignedInAsync(doctor);
        if (isCheckedIn) Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/appointments/{id}/arrive", null, Ct)).StatusCode);
        return new(site, patient, doctor, client, id);
    }

    private static async Task<Guid> Start(Visit visit)
    {
        var response = await visit.Client.PostAsync($"/api/appointments/{visit.AppointmentId}/start", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<Guid>(Ct);
    }

    private static NoteRequest Text(string history, uint? version = null) => new(history, null, "Viral cough", "Rest and fluids", null, version);

    private static async Task<NoteSaved> Save(HttpClient client, Guid consultation, NoteRequest note, string kind = "medical")
    {
        var response = await client.PutAsJsonAsync($"/api/consultations/{consultation}/notes/{kind}", note, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<NoteSaved>(Ct))!;
    }

    /// <summary>Signs with the diagnoses as they are now, unless told which ones were on the screen.</summary>
    private async Task<HttpResponseMessage> Sign(HttpClient client, NoteSaved note, Guid[]? seen = null) =>
        await client.PostAsJsonAsync($"/api/notes/{note.Id}/sign", new SignRequest(note.Version, seen ?? await app.QueryAsync(db =>
            db.Diagnoses.Where(d => db.Notes.Any(n => n.Id == note.Id && n.ConsultationId == d.ConsultationId)).Select(d => d.Id).ToArrayAsync(Ct))), Ct);

    private static async Task<HttpStatusCode> Post(HttpClient client, string url, object? body = null) =>
        (await (body is null ? client.PostAsync(url, null, Ct) : client.PostAsJsonAsync(url, body, Ct))).StatusCode;

    [Fact]
    public async Task Whole_visit_from_check_in_to_finished()
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        Assert.Equal(HttpStatusCode.Conflict, await Post(visit.Client, $"/api/consultations/{id}/complete")); // No note yet.
        var draft = await Save(visit.Client, id, Text("Cough for two weeks"));
        Assert.Equal(HttpStatusCode.NoContent, await Post(visit.Client, $"/api/consultations/{id}/diagnoses", new DiagnosisRequest("Viral infection", null, Certainty.Suspected)));
        Assert.Equal(HttpStatusCode.Conflict, await Post(visit.Client, $"/api/consultations/{id}/complete")); // Still a draft.
        Assert.Equal(HttpStatusCode.NoContent, (await Sign(visit.Client, draft)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await Post(visit.Client, $"/api/consultations/{id}/complete"));

        Assert.Equal(AppointmentStatus.Completed, await app.QueryAsync(db => db.Appointments.Where(a => a.Id == visit.AppointmentId).Select(a => a.Status).SingleAsync(Ct)));
        var timeline = await visit.Client.GetStringAsync($"/api/patients/{visit.Patient.Id}/timeline", Ct);
        Assert.Contains("Diagnosis: Viral infection (suspected)", timeline, StringComparison.Ordinal);
        Assert.Contains("Plan: Rest and fluids", timeline, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Consultation_starts_once_and_only_after_check_in()
    {
        var early = await ArrivedAsync(isCheckedIn: false);
        Assert.Equal(HttpStatusCode.Conflict, await Post(early.Client, $"/api/appointments/{early.AppointmentId}/start"));

        var visit = await ArrivedAsync();
        var nurse = await app.SignedInAsync(await app.AddStaffAsync(Role.Nurse, visit.Site));
        Assert.Equal(HttpStatusCode.Conflict, await Post(nurse, $"/api/appointments/{visit.AppointmentId}/start")); // Not the person booked.
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Post(visit.Client, $"/api/appointments/{visit.AppointmentId}/start")));
        Assert.Single(answers, HttpStatusCode.OK);
        Assert.Equal(1, await app.QueryAsync(db => db.Consultations.CountAsync(c => c.AppointmentId == visit.AppointmentId, Ct)));
    }

    [Fact]
    public async Task Signed_note_is_locked_and_amendments_sit_beside_the_original()
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        var draft = await Save(visit.Client, id, Text("Original words"));
        await Post(visit.Client, $"/api/consultations/{id}/diagnoses", new DiagnosisRequest("Viral infection", null, Certainty.Suspected));
        Assert.Equal(HttpStatusCode.Conflict, await Post(visit.Client, $"/api/notes/{draft.Id}/amendments", new AmendmentRequest("x", "y")));
        await Sign(visit.Client, draft);

        Assert.Equal(HttpStatusCode.Conflict, (await visit.Client.PutAsJsonAsync($"/api/consultations/{id}/notes/medical", Text("Changed", draft.Version), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, await Post(visit.Client, $"/api/consultations/{id}/diagnoses", new DiagnosisRequest("Another", null, Certainty.Confirmed)));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(visit.Client, $"/api/notes/{draft.Id}/amendments", new AmendmentRequest("More", " ")));
        Assert.Equal(HttpStatusCode.NoContent, await Post(visit.Client, $"/api/notes/{draft.Id}/amendments", new AmendmentRequest("Cough was for three weeks", "Patient corrected the date")));

        var note = (await visit.Client.GetFromJsonAsync<JsonElement>($"/api/consultations/{id}", Ct)).GetProperty("notes")[0];
        Assert.Equal("Original words", note.GetProperty("history").GetString());
        var amendment = note.GetProperty("amendments")[0];
        Assert.Equal(("Cough was for three weeks", "Patient corrected the date"), (amendment.GetProperty("text").GetString(), amendment.GetProperty("reason").GetString()));
        Assert.Equal(visit.Doctor.DisplayName, amendment.GetProperty("author").GetString());
    }

    [Fact]
    public async Task Signing_covers_only_the_diagnoses_that_were_on_the_screen()
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        var draft = await Save(visit.Client, id, Text("Original words"));
        var cover = await app.AddStaffAsync(Role.Doctor, visit.Site);
        await app.WithDbAsync(async db =>
        {
            db.Add(new CareAssignment { PatientId = visit.Patient.Id, DoctorId = cover.Id, Role = CareRole.Cover, From = app.Today, To = app.Today });
            await db.SaveChangesAsync(Ct);
        });
        var other = await app.SignedInAsync(cover);
        await Post(visit.Client, $"/api/consultations/{id}/diagnoses", new DiagnosisRequest("Viral infection", null, Certainty.Suspected));
        var mine = await app.QueryAsync(db => db.Diagnoses.Where(d => d.ConsultationId == id).Select(d => d.Id).SingleAsync(Ct));
        Assert.Equal(HttpStatusCode.Conflict, (await other.DeleteAsync($"/api/consultations/{id}/diagnoses/{mine}", Ct)).StatusCode);
        await Post(other, $"/api/consultations/{id}/diagnoses", new DiagnosisRequest("Something else", null, Certainty.Confirmed));
        Assert.Equal(HttpStatusCode.Conflict, (await Sign(visit.Client, draft, [mine])).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Sign(visit.Client, draft)).StatusCode);
    }

    [Fact]
    public async Task A_medical_note_cannot_be_written_or_signed_as_a_nurse()
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        var draft = await Save(visit.Client, id, Text("Original words"));
        await app.WithDbAsync(db => db.Users.Where(u => u.Id == visit.Doctor.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.Role, Role.Nurse), Ct));
        Assert.Equal(HttpStatusCode.Conflict, (await visit.Client.PutAsJsonAsync($"/api/consultations/{id}/notes/nursing", Text("Changed", draft.Version), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Sign(visit.Client, draft)).StatusCode);
    }

    [Fact]
    public async Task A_diagnosis_never_slips_into_a_note_that_is_being_signed()
    {
        for (var round = 0; round < 4; round++)
        {
            var visit = await ArrivedAsync();
            var id = await Start(visit);
            var draft = await Save(visit.Client, id, Text("Original words"));
            var add = Post(visit.Client, $"/api/consultations/{id}/diagnoses", new DiagnosisRequest("Viral infection", null, Certainty.Suspected));
            var sign = Sign(visit.Client, draft, []);
            var (added, signed) = (await add, (await sign).StatusCode);
            // Whichever came first, the other one is told.
            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], new[] { added, signed }.Order());
        }
    }

    [Theory]
    [InlineData("App")]
    [InlineData("Owner")]
    public async Task Database_refuses_to_change_signed_notes_amendments_or_their_diagnoses(string user)
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        var draft = await Save(visit.Client, id, Text("Original words"));
        await Post(visit.Client, $"/api/consultations/{id}/diagnoses", new DiagnosisRequest("Viral infection", null, Certainty.Suspected));
        await Sign(visit.Client, draft);
        await Post(visit.Client, $"/api/notes/{draft.Id}/amendments", new AmendmentRequest("More", "Forgotten"));

        await using var connection = new NpgsqlConnection(app.Connection(user));
        await connection.OpenAsync(Ct);
        foreach (var sql in new[]
        {
            $"UPDATE clinical_note SET history = 'x' WHERE id = '{draft.Id}'",
            $"UPDATE clinical_note SET signed_at = NULL WHERE id = '{draft.Id}'",
            $"DELETE FROM clinical_note WHERE id = '{draft.Id}'",
            "UPDATE note_amendment SET text = 'x'",
            "DELETE FROM note_amendment",
            $"UPDATE diagnosis SET description = 'x' WHERE consultation_id = '{id}'",
            $"DELETE FROM diagnosis WHERE consultation_id = '{id}'",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        }
    }

    [Fact]
    public async Task Two_windows_cannot_overwrite_each_other_and_signing_covers_only_what_was_seen()
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        var first = await Save(visit.Client, id, Text("First"));
        var second = await Save(visit.Client, id, Text("Second", first.Version));
        Assert.NotEqual(first.Version, second.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await visit.Client.PutAsJsonAsync($"/api/consultations/{id}/notes/medical", Text("Old window", first.Version), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await visit.Client.PutAsJsonAsync($"/api/consultations/{id}/notes/medical", Text("New window"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Sign(visit.Client, first)).StatusCode);
    }

    [Fact]
    public async Task Only_the_author_signs_or_amends()
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        var draft = await Save(visit.Client, id, Text("Mine"));
        var nurse = await app.SignedInAsync(await app.AddStaffAsync(Role.Nurse, visit.Site)); // May read it: the patient is here today.
        Assert.Equal(HttpStatusCode.OK, (await nurse.GetAsync($"/api/consultations/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Sign(nurse, draft)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nurse.PutAsJsonAsync($"/api/consultations/{id}/notes/medical", Text("x"), Ct)).StatusCode);
        await Save(nurse, id, new("Dressing changed", null, null, null, null, null), "nursing");
        await Sign(visit.Client, draft);
        // The nurse's draft still holds the visit open.
        Assert.Equal(HttpStatusCode.Conflict, await Post(visit.Client, $"/api/consultations/{id}/complete"));
        Assert.Equal(HttpStatusCode.NotFound, await Post(nurse, $"/api/notes/{draft.Id}/amendments", new AmendmentRequest("x", "y")));
    }

    [Fact]
    public async Task Unrelated_clinicians_cannot_reach_a_consultation_or_its_notes()
    {
        var visit = await ArrivedAsync();
        var id = await Start(visit);
        var draft = await Save(visit.Client, id, Text("Private"));
        foreach (var role in new[] { Role.Doctor, Role.Nurse })
        {
            var other = await app.SignedInAsync(await app.AddStaffAsync(role, await app.AddSiteAsync()));
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/consultations/{id}", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, await Post(other, $"/api/consultations/{id}/complete"));
            Assert.Equal(HttpStatusCode.NotFound, (await Sign(other, draft)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, await Post(other, $"/api/appointments/{visit.AppointmentId}/start"));
            var kind = role is Role.Doctor ? "medical" : "nursing";
            Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/consultations/{id}/notes/{kind}", Text("x"), Ct)).StatusCode);
        }
        foreach (var role in new[] { Role.Admin, Role.Receptionist, Role.Billing, Role.Patient })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await app.SignedInAsync(await app.AddStaffAsync(role, visit.Site))).GetAsync($"/api/consultations/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Impossible_vitals_are_refused_as_typing_errors_and_a_wrong_set_is_withdrawn()
    {
        var visit = await ArrivedAsync();
        var url = $"/api/patients/{visit.Patient.Id}/vitals";
        var fine = new VitalsRequest(visit.AppointmentId, 128, 82, 71, 36.8m, 14, 98, 71.5m, 168);
        async Task<string> Wrong(VitalsRequest vitals)
        {
            var response = await visit.Client.PostAsJsonAsync(url, vitals, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").EnumerateObject().First().Name;
        }
        Assert.Equal("temperature", await Wrong(fine with { Temperature = 368 }));
        Assert.Equal("oxygenSaturation", await Wrong(fine with { OxygenSaturation = 980 }));
        Assert.Equal("diastolic", await Wrong(fine with { Diastolic = null }));
        Assert.Equal("systolic", await Wrong(fine with { Systolic = 80, Diastolic = 120 }));
        Assert.Equal("systolic", await Wrong(new(null, null, null, null, null, null, null, null, null)));

        Assert.Equal(HttpStatusCode.NoContent, await Post(visit.Client, url, fine));
        var id = (await visit.Client.GetFromJsonAsync<JsonElement>(url, Ct))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, await Post(visit.Client, $"{url}/{id}/withdraw", new ReasonRequest("Wrong patient")));
        Assert.Equal("Wrong patient", (await visit.Client.GetFromJsonAsync<JsonElement>(url, Ct))[0].GetProperty("withdrawnReason").GetString());
        Assert.DoesNotContain("128/82", await visit.Client.GetStringAsync($"/api/patients/{visit.Patient.Id}/timeline", Ct), StringComparison.Ordinal);
    }
}

/// <summary>Moves the clock, so it has its own application and database.</summary>
public sealed class UnsignedNoteTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    [Fact]
    public async Task Nurse_can_come_back_tomorrow_to_sign_and_then_loses_access()
    {
        var ct = TestContext.Current.CancellationToken;
        var site = await app.AddSiteAsync();
        var nurse = await app.AddStaffAsync(Role.Nurse, site);
        var patient = await app.AddPatientAsync();
        await app.AddAppointmentAsync(patient, nurse, site, app.Clock.GetUtcNow());
        var appointment = await app.QueryAsync(db => db.Appointments.Select(a => a.Id).SingleAsync(ct));
        var client = await app.SignedInAsync(nurse);
        await client.PostAsync($"/api/appointments/{appointment}/arrive", null, ct);
        var visit = await (await client.PostAsync($"/api/appointments/{appointment}/start", null, ct)).Content.ReadFromJsonAsync<Guid>(ct);
        var saved = await client.PutAsJsonAsync($"/api/consultations/{visit}/notes/nursing", new NoteRequest("Dressing changed", null, null, null, null, null), ct);
        var note = (await saved.Content.ReadFromJsonAsync<NoteSaved>(ct))!;

        app.Clock.Advance(TimeSpan.FromDays(1));
        client = await app.SignedInAsync(nurse);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/patients/{patient.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/api/notes/{note.Id}/sign", new SignRequest(note.Version, []), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/patients/{patient.Id}", ct)).StatusCode);
    }
}
