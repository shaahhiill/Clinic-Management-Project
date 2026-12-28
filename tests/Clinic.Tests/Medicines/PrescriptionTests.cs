using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Medicines;
using Clinic.Domain.Patients;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Medicines;
using Clinic.Web.Features.Patients;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Medicines;

public sealed class PrescriptionRuleTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);

    private static Prescription Issued(int repeats, DateOnly? review, int used = 0, int? days = 28)
    {
        var p = new Prescription { PatientId = Guid.NewGuid(), PrescriberId = Guid.NewGuid(), IssuedAt = Now, RepeatsAllowed = repeats, ReviewDate = review };
        p.Items.Add(new PrescriptionItem
        {
            PrescriptionId = p.Id, PatientId = p.PatientId, MedicationId = Guid.NewGuid(), Medicine = "x", Dose = "1", Frequency = "daily", Route = "By mouth", Quantity = "28", DurationDays = days,
        });
        for (var i = 1; i <= used; i++) p.Repeats.Add(new RepeatIssue { PrescriptionId = p.Id, PatientId = p.PatientId, Number = i, IssuedBy = p.PrescriberId, At = Now });
        return p;
    }

    [Fact]
    public void Repeats_stop_at_the_number_or_the_review_date_whichever_comes_first()
    {
        Assert.Null(Issued(2, Today.AddDays(30), used: 1).WhyNoRepeat(Today));
        Assert.NotNull(Issued(2, Today.AddDays(30), used: 2).WhyNoRepeat(Today));
        Assert.Null(Issued(2, Today).WhyNoRepeat(Today)); // The review date itself still counts.
        Assert.NotNull(Issued(2, Today.AddDays(-1)).WhyNoRepeat(Today));
        Assert.NotNull(Issued(0, null).WhyNoRepeat(Today));
        var cancelled = Issued(2, Today.AddDays(30));
        Assert.Null(cancelled.Cancel("Wrong dose", Guid.NewGuid(), Now));
        Assert.NotNull(cancelled.WhyNoRepeat(Today));
        Assert.NotNull(cancelled.Cancel("Again", Guid.NewGuid(), Now));
    }

    [Fact]
    public void A_course_is_current_until_its_last_day()
    {
        Assert.True(Issued(0, null).IsCurrent(Today.AddDays(28)));
        Assert.False(Issued(0, null).IsCurrent(Today.AddDays(29)));
        Assert.True(Issued(0, null, days: null).IsCurrent(Today.AddDays(900)));
    }

    [Theory]
    [InlineData("Penicillin", 1)]
    [InlineData("penicillins (childhood rash)", 1)]
    [InlineData("Samplicillin", 1)]
    [InlineData("Latex", 0)]
    public async Task Sample_check_matches_loosely_and_says_what_it_could_not_check(string substance, int matches)
    {
        var medicine = new Medication { Name = "Samplicillin", Strength = "250 mg", Form = "capsules", AllergyGroups = ["penicillin"], IsSample = true };
        var allergy = new Allergy { PatientId = Guid.NewGuid(), Substance = substance, Reaction = "Rash", Severity = Severity.Mild, RecordedBy = Guid.NewGuid(), RecordedAt = Now };
        var report = await new SampleMedicationSafety().CheckAsync([medicine], [], [allergy], TestContext.Current.CancellationToken);
        Assert.Equal(matches, report.Allergies.Count);
        Assert.Equal(substance == "Latex", report.NotChecked.Contains("Latex"));
        Assert.Contains("not for clinical use", report.Source, StringComparison.Ordinal);
    }
}

public sealed class PrescriptionTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private sealed record Setup(Patient Patient, HttpClient Client, string Url);

    private async Task<Medication> Medicine(string name, params string[] groups)
    {
        var medicine = new Medication { Name = name, Strength = $"{Guid.NewGuid():N}"[..8], Form = "tablets", AllergyGroups = groups, IsSample = true };
        await app.WithDbAsync(async db =>
        {
            db.Add(medicine);
            await db.SaveChangesAsync(Ct);
        });
        return medicine;
    }

    private async Task<Setup> Ready(bool isAsked = true)
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var patient = await app.AddPatientAsync(doctor);
        var client = await app.SignedInAsync(doctor);
        if (isAsked) await client.PostAsync($"/api/patients/{patient.Id}/allergies/none-known", null, Ct);
        return new(patient, client, $"/api/patients/{patient.Id}/prescriptions");
    }

    private static Task<HttpResponseMessage> AddAllergy(Setup s, string substance) =>
        s.Client.PostAsJsonAsync($"/api/patients/{s.Patient.Id}/allergies", new AllergyRequest(substance, "Rash", Severity.Moderate), Ct);

    private IssueRequest Of(Medication medicine, int repeats = 0) => new(
        Guid.NewGuid(), null, [new(medicine.Id, "1 tablet", "Once a day", "By mouth", 28, "28 tablets", null)], repeats, repeats > 0 ? app.Today.AddDays(90) : null, [], []);

    private static async Task<string> RefusedField(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").EnumerateObject().First().Name;
    }

    private static Task<HttpResponseMessage> Issue(Setup s, IssueRequest request) => s.Client.PostAsJsonAsync(s.Url, request, Ct);

    [Fact]
    public async Task Matching_allergy_blocks_issue_until_a_reason_is_given_and_the_reason_is_kept()
    {
        var s = await Ready(isAsked: false);
        await AddAllergy(s, "Penicillin");
        var medicine = await Medicine("Samplicillin", "penicillin");
        var request = Of(medicine);
        Assert.Equal("overrides", await RefusedField(await Issue(s, request)));

        var allergy = await app.QueryAsync(db => db.Set<Allergy>().Where(a => a.PatientId == s.Patient.Id).Select(a => a.Id).SingleAsync(Ct));
        Assert.Equal("overrides", await RefusedField(await Issue(s, request with { Overrides = [new(medicine.Id, allergy, "  ")] })));
        Assert.Equal(HttpStatusCode.OK, (await Issue(s, request with { Overrides = [new(medicine.Id, allergy, "Tolerated it last year")] })).StatusCode);

        var saved = await app.QueryAsync(db => db.Set<AllergyOverride>().SingleAsync(o => o.PatientId == s.Patient.Id, Ct));
        Assert.Equal("Tolerated it last year", saved.Reason);
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.PatientId == s.Patient.Id && e.RecordType == nameof(AllergyOverride), Ct)));
        Assert.Contains("Tolerated it last year", await s.Client.GetStringAsync(s.Url, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_is_issued_while_allergies_have_not_been_asked_about()
    {
        var s = await Ready(isAsked: false);
        Assert.Equal(HttpStatusCode.Conflict, (await Issue(s, Of(await Medicine("Placebolol")))).StatusCode);
        Assert.False(await app.QueryAsync(db => db.Prescriptions.AnyAsync(p => p.PatientId == s.Patient.Id, Ct)));
    }

    [Fact]
    public async Task Interaction_with_a_medicine_already_taken_must_be_read_first()
    {
        var s = await Ready();
        Assert.Equal(HttpStatusCode.OK, (await Issue(s, Of(await Medicine("Fictapine")))).StatusCode);
        var second = Of(await Medicine("Demoprofen", "ibuprofen"));
        Assert.Equal("acceptedInteractions", await RefusedField(await Issue(s, second)));
        // Accepting another warning is not accepting this one.
        Assert.Equal("acceptedInteractions", await RefusedField(await Issue(s, second with { AcceptedInteractions = [new("A", "B", "Something else")] })));
        var check = await (await s.Client.PostAsJsonAsync($"{s.Url}/check", new SafetyCheckRequest([second.Items[0].MedicationId]), Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var shown = check.GetProperty("report").GetProperty("interactions").EnumerateArray()
            .Select(i => new InteractionWarning(i.GetProperty("first").GetString()!, i.GetProperty("second").GetString()!, i.GetProperty("text").GetString()!)).ToList();
        Assert.Equal(HttpStatusCode.OK, (await Issue(s, second with { AcceptedInteractions = shown })).StatusCode);
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.PatientId == s.Patient.Id && e.Action == AuditActions.InteractionAccepted, Ct)));
    }

    [Fact]
    public async Task Every_part_of_every_medicine_is_checked_by_the_server()
    {
        var s = await Ready();
        var good = Of(await Medicine("Placebolol"));
        async Task Refuses(IssueRequest request, string field) => Assert.Equal(field, await RefusedField(await Issue(s, request)));
        await Refuses(good with { Items = [good.Items[0] with { Dose = " " }] }, "items[0].dose");
        await Refuses(good with { Items = [good.Items[0] with { Frequency = "" }] }, "items[0].frequency");
        await Refuses(good with { Items = [good.Items[0] with { DurationDays = 9999 }] }, "items[0].durationDays");
        await Refuses(good with { Items = [good.Items[0] with { Instructions = new string('x', 301) }] }, "items[0].instructions");
        await Refuses(good with { Items = [] }, "items");
        await Refuses(good with { Items = [good.Items[0], good.Items[0]] }, "items");
        await Refuses(good with { RepeatsAllowed = 50, ReviewDate = app.Today.AddDays(9) }, "repeatsAllowed");
        await Refuses(good with { RepeatsAllowed = 1 }, "reviewDate");
    }

    [Fact]
    public async Task Repeated_clicks_issue_once()
    {
        var s = await Ready();
        var request = Of(await Medicine("Placebolol"), repeats: 3);
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Issue(s, request)));
        Assert.All(answers, a => Assert.True(a.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.OK, (await Issue(s, request)).StatusCode);
        Assert.Equal(1, await app.QueryAsync(db => db.Prescriptions.CountAsync(p => p.PatientId == s.Patient.Id, Ct)));

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => s.Client.PostAsJsonAsync($"{s.Url}/{request.Id}/repeats", new RepeatRequest(1), Ct)));
        Assert.Equal(1, await app.QueryAsync(db => db.Set<RepeatIssue>().CountAsync(r => r.PrescriptionId == request.Id, Ct)));
    }

    [Fact]
    public async Task Allergy_added_later_stops_the_next_repeat()
    {
        var s = await Ready();
        var request = Of(await Medicine("Samplicillin", "penicillin"), repeats: 3);
        await Issue(s, request);
        Assert.Equal(HttpStatusCode.NoContent, (await s.Client.PostAsJsonAsync($"{s.Url}/{request.Id}/repeats", new RepeatRequest(1), Ct)).StatusCode);
        await AddAllergy(s, "Penicillin");
        Assert.Equal(HttpStatusCode.Conflict, (await s.Client.PostAsJsonAsync($"{s.Url}/{request.Id}/repeats", new RepeatRequest(2), Ct)).StatusCode);
    }

    [Fact]
    public async Task Only_doctors_prescribe()
    {
        var s = await Ready();
        var body = Of(await Medicine("Placebolol"));
        foreach (var role in Enum.GetValues<Role>().Where(r => r is not Role.Doctor))
            Assert.Equal(HttpStatusCode.Forbidden, (await (await app.SignedInAsync(await app.AddUserAsync(role))).PostAsJsonAsync(s.Url, body, Ct)).StatusCode);
    }

    [Fact]
    public async Task Printed_copy_is_a_pdf_and_is_logged()
    {
        var s = await Ready();
        var request = Of(await Medicine("Placebolol"), repeats: 1);
        await Issue(s, request);
        await s.Client.PostAsJsonAsync($"{s.Url}/{request.Id}/cancel", new ReasonRequest("Wrong dose"), Ct);
        var response = await s.Client.GetAsync($"{s.Url}/{request.Id}/print", Ct);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString((await response.Content.ReadAsByteArrayAsync(Ct))[..5]));
        Assert.DoesNotContain("Example", response.Content.Headers.ContentDisposition?.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.RecordId == request.Id && e.Action == AuditActions.Printed, Ct)));
    }

    [Theory]
    [InlineData("UPDATE prescription_item SET dose = 'x'")]
    [InlineData("DELETE FROM prescription_item")]
    [InlineData("UPDATE allergy_override SET reason = 'x'")]
    [InlineData("DELETE FROM repeat_issue")]
    [InlineData("DELETE FROM prescription")]
    public async Task Database_refuses_to_change_what_was_issued(string sql)
    {
        var s = await Ready();
        await Issue(s, Of(await Medicine("Placebolol")));
        await using var connection = new NpgsqlConnection(app.Connection("App"));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
    }
}
