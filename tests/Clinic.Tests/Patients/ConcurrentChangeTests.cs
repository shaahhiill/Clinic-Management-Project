using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Medicines;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Medicines;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Visits;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Tests.Patients;

/// <summary>Two people, or two windows, at the same moment. One of them wins and nothing is lost without a word.</summary>
public sealed class ConcurrentChangeTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<HttpStatusCode> Post(HttpClient client, string url, object? body = null) =>
        (await client.PostAsync(url, body is null ? null : JsonContent.Create(body, body.GetType(), options: Json.Options), Ct)).StatusCode;

    private async Task<(User Doctor, Patient Patient, HttpClient Client, string Url)> Ready()
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var patient = await app.AddPatientAsync(doctor);
        return (doctor, patient, await app.SignedInAsync(doctor), $"/api/patients/{patient.Id}");
    }

    [Fact]
    public async Task Allergy_status_always_matches_the_list()
    {
        for (var round = 0; round < 5; round++)
        {
            var (_, patient, client, url) = await Ready();
            await Post(client, $"{url}/allergies", new AllergyRequest("Latex", "Rash", Severity.Mild));
            var first = await app.QueryAsync(db => db.Set<Allergy>().Where(a => a.PatientId == patient.Id).Select(a => a.Id).SingleAsync(Ct));
            await Task.WhenAll(
                Post(client, $"{url}/allergies/{first}/end", new ReasonRequest("Wrong")), Post(client, $"{url}/allergies/{first}/end", new ReasonRequest("Again")),
                Post(client, $"{url}/allergies", new AllergyRequest("Penicillin", "Rash", Severity.Severe)), Post(client, $"{url}/allergies/none-known"));
            var (status, active) = await app.QueryAsync(async db => (await db.Patients.Where(p => p.Id == patient.Id).Select(p => p.AllergyStatus).SingleAsync(Ct),
                await db.Set<Allergy>().CountAsync(a => a.PatientId == patient.Id && a.EndedAt == null, Ct)));
            Assert.Equal((AllergyStatus.Recorded, 1), (status, active));
        }
    }

    private async Task<Medication> Medicine(string name)
    {
        var medicine = new Medication { Name = name, Strength = $"{Guid.NewGuid():N}"[..8], Form = "tablets", AllergyGroups = [], IsSample = true };
        await app.WithDbAsync(async db =>
        {
            db.Add(medicine);
            await db.SaveChangesAsync(Ct);
        });
        return medicine;
    }

    private IssueRequest Of(Medication medicine, int repeats = 0) => new(Guid.NewGuid(), null, [new(medicine.Id, "1 tablet", "Once a day", "By mouth", 28, "28 tablets", null)],
        repeats, repeats > 0 ? app.Today.AddDays(90) : null, [], []);

    [Fact]
    public async Task Two_prescriptions_at_once_cannot_hide_their_interaction()
    {
        var (first, second) = (await Medicine("Demoprofen"), await Medicine("Fictapine"));
        for (var round = 0; round < 3; round++)
        {
            var (_, _, client, url) = await Ready();
            await Post(client, $"{url}/allergies/none-known");
            var answers = await Task.WhenAll(Post(client, $"{url}/prescriptions", Of(first)), Post(client, $"{url}/prescriptions", Of(second)));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], answers.Order());
        }
    }

    [Fact]
    public async Task A_prescription_is_cancelled_once_and_never_repeated_afterwards()
    {
        var medicine = await Medicine("Placebolol");
        for (var round = 0; round < 3; round++)
        {
            var (_, _, client, url) = await Ready();
            await Post(client, $"{url}/allergies/none-known");
            var issued = Of(medicine, repeats: 3);
            Assert.Equal(HttpStatusCode.OK, await Post(client, $"{url}/prescriptions", issued));
            var cancel = $"{url}/prescriptions/{issued.Id}/cancel";
            var answers = await Task.WhenAll(Post(client, cancel, new ReasonRequest("First")), Post(client, cancel, new ReasonRequest("Second")), Post(client, $"{url}/prescriptions/{issued.Id}/repeats", new RepeatRequest(1)));
            Assert.Single(answers[..2], HttpStatusCode.NoContent);
            var saved = await app.QueryAsync(db => db.Prescriptions.AsNoTracking().Include(p => p.Repeats).SingleAsync(p => p.Id == issued.Id, Ct));
            Assert.All(saved.Repeats, r => Assert.True(r.At <= saved.CancelledAt));
        }
    }

    [Fact]
    public async Task Measurements_are_withdrawn_once()
    {
        var (_, patient, client, url) = await Ready();
        await Post(client, $"{url}/vitals", new VitalsRequest(null, 120, 80, null, null, null, null, null, null));
        var id = await app.QueryAsync(db => db.Vitals.Where(v => v.PatientId == patient.Id).Select(v => v.Id).SingleAsync(Ct));
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Post(client, $"{url}/vitals/{id}/withdraw", new ReasonRequest($"Reason {i}"))));
        Assert.Single(answers, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_changed_history_entry_keeps_what_it_said_and_who_said_it()
    {
        var (doctor, patient, client, url) = await Ready();
        await Post(client, $"{url}/history", new HistoryRequest("Asthma", 1999, ConditionStatus.Active, "First words"));
        var cover = await app.AddUserAsync(Role.Doctor);
        await app.WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == cover.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.DisplayName, "Covering Doctor"), Ct);
            db.Add(new CareAssignment { PatientId = patient.Id, DoctorId = cover.Id, Role = CareRole.Cover, From = app.Today, To = app.Today });
            await db.SaveChangesAsync(Ct);
        });
        var entry = await app.QueryAsync(db => db.MedicalHistory.AsNoTracking().SingleAsync(h => h.PatientId == patient.Id, Ct));
        Assert.Equal(HttpStatusCode.NoContent, (await (await app.SignedInAsync(cover)).PutAsJsonAsync($"{url}/history/{entry.Id}", new HistoryUpdate(ConditionStatus.Resolved, "Other words", entry.Version), Ct)).StatusCode);

        var shown = (await client.GetFromJsonAsync<JsonElement>($"{url}/history", Ct))[0];
        Assert.Equal(("Other words", "Covering Doctor", doctor.DisplayName), (shown.GetProperty("notes").GetString(), shown.GetProperty("updatedBy").GetString(), shown.GetProperty("recordedBy").GetString()));
        var earlier = Assert.Single(shown.GetProperty("earlier").EnumerateArray());
        Assert.Equal(("First words", "Active", doctor.DisplayName), (earlier.GetProperty("notes").GetString(), earlier.GetProperty("status").GetString(), earlier.GetProperty("by").GetString()));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => app.WithDbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE history_revision SET notes = 'x'", Ct)));
    }

    [Theory]
    [InlineData("report.html", "report.pdf")]
    [InlineData("report.pdf.exe", "report.pdf.pdf")]
    [InlineData("C:\\letters\\report.PDF", "report.pdf")]
    public void A_document_is_named_after_what_it_is(string sent, string kept) =>
        Assert.EndsWith(kept, PatientDocument.SafeName(sent, "application/pdf"), StringComparison.Ordinal);

    [Fact]
    public void Stock_is_given_only_for_a_course_that_was_issued()
    {
        var at = new DateTimeOffset(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);
        var today = new DateOnly(2027, 1, 12);
        Prescription Issued(int? days, DateOnly? review, int repeats)
        {
            var p = new Prescription { PatientId = Guid.NewGuid(), PrescriberId = Guid.NewGuid(), IssuedAt = at, RepeatsAllowed = repeats, ReviewDate = review };
            p.Items.Add(new PrescriptionItem { PrescriptionId = p.Id, PatientId = p.PatientId, MedicationId = Guid.NewGuid(), Medicine = "x", Dose = "1", Frequency = "daily", Route = "By mouth", Quantity = "28", DurationDays = days });
            return p;
        }
        var repeating = Issued(28, today.AddDays(180), 3);
        Assert.Null(repeating.WhyNoSupply(today.AddDays(28)));
        Assert.NotNull(repeating.WhyNoSupply(today.AddDays(29))); // Repeats are left, but a doctor has to issue one.
        repeating.Repeats.Add(new RepeatIssue { PrescriptionId = repeating.Id, PatientId = repeating.PatientId, Number = 1, IssuedBy = repeating.PrescriberId, At = at.AddDays(29) });
        Assert.Null(repeating.WhyNoSupply(today.AddDays(29)));
        Assert.Null(Issued(null, today.AddDays(10), 1).WhyNoSupply(today.AddDays(10)));
        Assert.NotNull(Issued(null, today.AddDays(10), 1).WhyNoSupply(today.AddDays(11)));
    }
}
