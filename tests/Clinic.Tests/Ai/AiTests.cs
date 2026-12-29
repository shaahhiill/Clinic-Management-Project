using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Labs;
using Clinic.Tests.Support;
using Clinic.Web.Features.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.Tests.Ai;

public sealed class AiTextTests
{
    [Fact]
    public void Everything_the_record_knows_about_who_it_is_is_removed()
    {
        var patient = new Patient
        {
            FirstName = "Amara", LastName = "Okafor-Hill", DateOfBirth = new(1980, 5, 17), Sex = Sex.Female, NhsNumber = "9990000018", Phone = "07700 900100", Email = "a.okafor@example.com",
            Address = "3 Quay Road, Bristol", NextOfKinName = "Owen Okafor", NextOfKinPhone = "07700 900200", RegisteredAt = DateTimeOffset.UnixEpoch, ClinicNumber = 1001,
        };
        var sent = AiText.Redact("AMARA (Mrs Hill, C-001001, NHS 999 000 0018) lives at 3 Quay Road, Bristol. Call 07700900100 or a.okafor@example.com, or Owen on 07700 900 200. Has a cough.", patient);
        foreach (var secret in new[] { "amara", "hill", "okafor", "owen", "999", "0018", "07700", "Quay", "001001", "example.com" })
            Assert.DoesNotContain(secret, sent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Has a cough.", sent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Took 20 mg on 3 May", "3 May: 20.0 mg", true)]
    [InlineData("Took 200 mg", "Took 20 mg", false)]
    [InlineData("No numbers", "", true)]
    public void A_number_must_come_from_the_source(string text, string source, bool isKnown) => Assert.Equal(isKnown, AiText.HasOnlyNumbersFrom(text, source));

    [Theory]
    [InlineData("Everything looks normal.", "", true)]
    [InlineData("Everything looks normal.", "all ok", false)]
    [InlineData("There is no need to worry.", "repeat in 3 months", true)]
    [InlineData("Your doctor is not concerned about this.", "not worried", false)]
    [InlineData("You don't need to worry.", "no concerns", false)]
    [InlineData("There is no cause for concern.", "", true)]
    [InlineData("This is a worrying result.", "not worried", true)]
    [InlineData("You do not need to worry.", "I am worried, see me", true)]
    [InlineData("Your results are listed below.", "", false)]
    [InlineData("One result is shown below the usual range.", "", true)]
    [InlineData("This may mean an infection.", "slightly raised", true)]
    [InlineData("Please keep taking your tablets.", "", true)]
    [InlineData("Please keep taking your tablets.", "carry on meds", false)]
    [InlineData("Please book another test in 6 months.", "repeat in 3 months", true)]
    [InlineData("Please book another test in 3 months.", "repeat in 3 months", false)]
    [InlineData("One result is a little high.", "", true)]
    [InlineData("Your doctor has checked your results.", "", false)]
    public void A_message_says_only_what_the_doctor_said(string text, string points, bool goesBeyond) =>
        Assert.Equal(goesBeyond, AiText.GoesBeyond(text, points, [LabFlag.InRange]));

    [Theory]
    [InlineData("carry on w/ meds, rv 6/12", "carry on with  medicines, review 6 months")]
    [InlineData("cough 3/7, rpt bloods 1/52", "cough 3 days, repeat blood tests 1 week")]
    [InlineData("VA 6/12", "VA 6/12")]
    [InlineData("bp 120/70 on 5/12/2026", "blood pressure 120/70 on 5/12/2026")]
    public void Shorthand_is_written_out(string points, string expected) => Assert.Equal(expected, AiText.Expand(points));

    [Fact]
    public void A_misread_or_missing_point_is_noticed()
    {
        var points = AiText.Expand("carry on w/ meds, rv 6/12");
        // What the AI really wrote.
        Assert.True(AiText.Loses("You should continue with your medication. Your visual acuity is 6/12.", points));
        Assert.True(AiText.GoesBeyond("Your visual acuity is 6/12.", points, []));
        Assert.True(AiText.Loses("Please carry on with your medicines.", points));
        const string right = "Please carry on with your medicines. We will see you again in six months.";
        Assert.False(AiText.Loses(right, points) || AiText.GoesBeyond(right, points, []));
        Assert.True(AiText.GoesBeyond("Please have another test in six months.", "repeat in 3 months", []));
    }

    [Fact]
    public void One_person_cannot_use_up_the_allowance_of_another()
    {
        var (allowance, day) = (new AiAllowance(), new DateOnly(2027, 1, 12));
        Assert.True(allowance.Take("a", day, 2) && allowance.Take("a", day, 2));
        Assert.False(allowance.Take("a", day, 2));
        Assert.True(allowance.Take("b", day, 2));
        Assert.True(allowance.Take("a", day.AddDays(1), 2));
    }
}

/// <summary>Stands in for the AI service. Nothing in the tests leaves the computer.</summary>
public sealed class FakeAi : HttpMessageHandler
{
    public List<string> Asked { get; } = [];
    public Func<int, (HttpStatusCode Status, string Answer)> Answer { get; set; } = _ => (HttpStatusCode.OK, "{}");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Asked.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
        var (status, answer) = Answer(Asked.Count);
        return new HttpResponseMessage(status) { Content = JsonContent.Create(new { choices = new[] { new { message = new { content = answer } } } }) };
    }
}

public sealed class AiTests(ClinicApp app) : LabTestBase(app), IClassFixture<ClinicApp>, IDisposable
{
    private readonly ClinicApp app = app;
    private readonly FakeAi _ai = new();

    public void Dispose() => _ai.Dispose();

    /// <summary>The same clinic with the AI turned on, and the doctor's session in it.</summary>
    private HttpClient WithAi(HttpClient signedIn, int perDay = 100)
    {
        var server = app.WithWebHostBuilder(b => b
            .ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Key"] = "test", ["Ai:RequestsPerDay"] = $"{perDay}" }))
            .ConfigureTestServices(s => s.AddHttpClient<Assistant>().ConfigurePrimaryHttpMessageHandler(() => _ai)));
        var client = server.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        foreach (var header in signedIn.DefaultRequestHeaders) client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
        return client;
    }

    private void Answers(object answer) => _ai.Answer = _ => (HttpStatusCode.OK, JsonSerializer.Serialize(answer, Json.Options));

    private Task AddConditionAsync(Setup s, string condition, string? notes = null) => app.WithDbAsync(async db =>
    {
        db.Add(new MedicalHistoryEntry { PatientId = s.Patient.Id, Condition = condition, OnsetYear = 1998, Status = ConditionStatus.Active, Notes = notes, RecordedBy = s.Doctor.Id, RecordedAt = app.Clock.GetUtcNow() });
        await db.SaveChangesAsync(Ct);
    });

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json.Options, Ct))!;
    }

    [Fact]
    public async Task Without_a_key_it_is_off_and_nobody_is_offered_it()
    {
        var s = await Ready();
        await AddConditionAsync(s, "Asthma");
        Assert.DoesNotContain("AiAssist", await s.Client.GetStringAsync("/api/auth/session", Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await s.Client.PostAsync($"/api/patients/{s.Patient.Id}/ai-summary", null, Ct)).StatusCode);
        Assert.Contains("AiAssist", await WithAi(s.Client).GetStringAsync("/api/auth/session", Ct), StringComparison.Ordinal);
        Assert.DoesNotContain("AiAssist", await WithAi(s.NurseClient).GetStringAsync("/api/auth/session", Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_summary_keeps_only_lines_that_the_record_supports()
    {
        var s = await Ready();
        await AddConditionAsync(s, "Asthma", "Test Example uses an inhaler.");
        Answers(new
        {
            problems = new object[]
            {
                new { text = "Asthma since 1998.", sources = new[] { 1 } }, new { text = "Asthma since 1989.", sources = new[] { 1 } }, new { text = "Has gout.", sources = Array.Empty<int>() },
                new { text = "Has asthma.", sources = new[] { 1, 7 } }, new { text = "You should prescribe a steroid.", sources = new[] { 1 } },
            },
            recent = Array.Empty<object>(), outstanding = Array.Empty<object>(),
        });
        var client = WithAi(s.Client);
        var summary = await ReadAsync<PatientSummary>(await client.PostAsync($"/api/patients/{s.Patient.Id}/ai-summary", null, Ct));
        Assert.Equal("Asthma since 1998.", Assert.Single(summary.Problems).Text);
        Assert.Equal(($"/patients/{s.Patient.Id}/history", 4), (summary.Problems[0].Sources[0].Path, summary.LeftOut));
        Assert.Contains("Not recorded", summary.Allergies, StringComparison.Ordinal);

        Assert.DoesNotContain("Test Example", _ai.Asked[0], StringComparison.Ordinal);
        Assert.DoesNotContain("1980", _ai.Asked[0], StringComparison.Ordinal);
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.PatientId == s.Patient.Id && e.Action == AuditActions.AiUsed && e.UserId == s.Doctor.Id, Ct)));

        // Asking again about an unchanged record costs nothing.
        await client.PostAsync($"/api/patients/{s.Patient.Id}/ai-summary", null, Ct);
        Assert.Single(_ai.Asked);
    }

    [Fact]
    public async Task Nothing_is_sent_about_a_patient_whose_record_is_closed_to_the_doctor()
    {
        var (s, other) = (await Ready(), await Ready());
        await AddConditionAsync(other, "Asthma");
        var id = await ReviewedAsync(other);
        var client = WithAi(s.Client);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/patients/{other.Patient.Id}/ai-summary", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, $"{other.Url}/{id}/draft-message", new DraftMessageRequest(null))).StatusCode);
        // Someone else's order under the address of a patient of their own.
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, $"{s.Url}/{id}/draft-message", new DraftMessageRequest(null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, $"/api/consultations/{await VisitAsync(other)}/notes/sort", new SortNoteRequest("Cough."))).StatusCode);
        Assert.Empty(_ai.Asked);
    }

    [Fact]
    public async Task The_second_model_stands_in_and_then_the_user_is_told()
    {
        var s = await Ready();
        await AddConditionAsync(s, "Asthma");
        const string empty = """{"problems":[],"recent":[],"outstanding":[]}""";
        _ai.Answer = n => n == 1 ? (HttpStatusCode.TooManyRequests, "") : (HttpStatusCode.OK, empty);
        Assert.Equal(HttpStatusCode.OK, (await WithAi(s.Client).PostAsync($"/api/patients/{s.Patient.Id}/ai-summary", null, Ct)).StatusCode);
        Assert.Equal(2, _ai.Asked.Count);

        _ai.Answer = n => n % 2 == 0 ? (HttpStatusCode.InternalServerError, "") : (HttpStatusCode.OK, "not what was asked for");
        var failed = await WithAi(s.Client).PostAsync($"/api/patients/{s.Patient.Id}/ai-summary", null, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Contains("not available right now", await failed.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var count = _ai.Asked.Count;
        Assert.Contains("one day", await (await WithAi(s.Client, perDay: 0).PostAsync($"/api/patients/{s.Patient.Id}/ai-summary", null, Ct)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(count, _ai.Asked.Count);
    }

    private async Task<Guid> VisitAsync(Setup s)
    {
        var visit = Guid.Empty;
        await app.WithDbAsync(async db =>
        {
            var start = app.Clock.GetUtcNow().AddMinutes(-10);
            var booking = new Appointment { PatientId = s.Patient.Id, ClinicianId = s.Doctor.Id, SiteId = s.Site.Id, Start = start, End = start.AddMinutes(30), Type = AppointmentType.Consultation };
            var consultation = new Consultation { AppointmentId = booking.Id, PatientId = s.Patient.Id, ClinicianId = s.Doctor.Id, StartedAt = start };
            db.AddRange(booking, consultation);
            await db.SaveChangesAsync(Ct);
            visit = consultation.Id;
        });
        return visit;
    }

    [Fact]
    public async Task Sorting_a_note_never_adds_changes_or_loses_a_word()
    {
        var s = await Ready();
        // One is placed twice, one is left out, one goes to a section that does not exist, and one number is made up.
        Answers(new { pieces = new[] { (1, "history"), (2, "examination"), (3, "plan"), (3, "advice"), (4, "surgery"), (9, "plan"), (6, "plan") }.Select(p => new { number = p.Item1, section = p.Item2 }) });
        var url = $"/api/consultations/{await VisitAsync(s)}/notes/sort";
        var client = WithAi(s.Client);
        var sorted = await ReadAsync<SortedNote>(await Post(client, url, new SortNoteRequest("c/o cough 3/7. O/E chest clear\nimp viral; Odd one. Left out? rv 2/52.")));
        Assert.Equal(new SortedNote("c/o cough 3/7.", "O/E chest clear", null, "rv 2/52.", null, "imp viral; Odd one. Left out?"), sorted);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, url, new SortNoteRequest("  "))).StatusCode);
        Assert.False(await app.QueryAsync(db => db.Notes.AnyAsync(n => n.PatientId == s.Patient.Id, Ct)));
    }

    private async Task<Guid> ReviewedAsync(Setup s)
    {
        var id = await Placed(s);
        await Step(s, s.Client, id, "collect");
        await Enter(s, s.Client, id, 25.5m);
        Assert.Equal(HttpStatusCode.NoContent, await Step(s, s.Client, id, "review", "Staff only: suspicious"));
        return id;
    }

    [Fact]
    public async Task A_message_uses_the_doctors_points_and_the_stored_flags_and_is_not_released()
    {
        var s = await Ready();
        var id = await ReviewedAsync(s);
        var client = WithAi(s.Client);
        Answers(new { message = "Please repeat the test in 3 months.", tests = new[] { new { number = 1, text = "This test measures iron." } } });
        var draft = await ReadAsync<MessageDraft>(await Post(client, $"{s.Url}/{id}/draft-message", new DraftMessageRequest("rpt 3 months, repeat bloods")));
        Assert.False(draft.IsReplaced);
        Assert.StartsWith("Please repeat the test in 3 months.", draft.Text, StringComparison.Ordinal);
        Assert.Contains($"Above the usual range: {s.Test.Name}.", draft.Text, StringComparison.Ordinal);
        Assert.Contains("AI helped", draft.Text, StringComparison.Ordinal);
        // The test is a sample, so nothing true can be said about it.
        Assert.DoesNotContain("iron", draft.Text, StringComparison.Ordinal);
        // The AI is not sent what it does not need, least of all the comment for staff.
        Assert.DoesNotContain("suspicious", _ai.Asked[0], StringComparison.Ordinal);
        Assert.DoesNotContain("25.5", _ai.Asked[0], StringComparison.Ordinal);
        Assert.Equal(LabStatus.Reviewed, (await Load(id)).Status);

        Answers(new { message = "Everything is normal, so do not worry.", tests = Array.Empty<object>() });
        draft = await ReadAsync<MessageDraft>(await Post(client, $"{s.Url}/{id}/draft-message", new DraftMessageRequest("See me about this")));
        Assert.True(draft.IsReplaced);
        Assert.StartsWith("See me about this", draft.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("normal", draft.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("AI helped", draft.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_message_is_drafted_before_a_doctor_has_reviewed_the_results()
    {
        var s = await Ready();
        var id = await Placed(s);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(WithAi(s.Client), $"{s.Url}/{id}/draft-message", new DraftMessageRequest(null))).StatusCode);
        Assert.Empty(_ai.Asked);
    }
}
