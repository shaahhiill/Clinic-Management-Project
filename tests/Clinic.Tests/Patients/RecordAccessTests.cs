using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Messages;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Ai;
using Clinic.Web.Features.Labs;
using Clinic.Web.Features.Medicines;
using Clinic.Web.Features.Messages;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Referrals;
using Clinic.Web.Features.Stock;
using Clinic.Web.Features.Visits;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.Tests.Patients;

/// <summary>Who can open a patient record. See Docs/Rules.md.</summary>
public sealed class RecordAccessTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<HttpStatusCode> Open(HttpClient client, Patient patient) =>
        (await client.GetAsync($"/api/patients/{patient.Id}", Ct)).StatusCode;

    private async Task Assign(Patient patient, User doctor, CareRole role, int from, int? to) => await app.WithDbAsync(async db =>
    {
        db.Add(new CareAssignment
        {
            PatientId = patient.Id, DoctorId = doctor.Id, Role = role, From = app.Today.AddDays(from), To = to is { } d ? app.Today.AddDays(d) : null,
        });
        await db.SaveChangesAsync(Ct);
    });

    /// <summary>A valid body for every request that changes a record. A new endpoint fails the test below until it is added here.</summary>
    private static readonly Dictionary<string, object?> Changes = new()
    {
        ["PUT /details"] = new PatientRequest(null, "A", "B", new(1980, 1, 1), Sex.Male, "0117 496 0000", null, null, null, null, false, true, 1),
        ["POST /allergies"] = new AllergyRequest("Latex", "Rash", Severity.Mild),
        ["POST /allergies/none-known"] = null,
        ["POST /allergies/{id:guid}/end"] = new ReasonRequest("Wrong"),
        ["POST /history"] = new HistoryRequest("Asthma", 1999, ConditionStatus.Active, null),
        ["PUT /history/{id:guid}"] = new HistoryUpdate(ConditionStatus.Resolved, null, 1),
        ["POST /documents/clinical"] = Pdf,
        ["POST /documents/administrative"] = Pdf,
        ["POST /care-team"] = new CareTeamRequest(Guid.NewGuid(), CareRole.Assigned, new(2026, 1, 1), null),
        ["POST /care-team/{id:guid}/end"] = null,
        ["POST /prescriptions"] = new IssueRequest(Guid.NewGuid(), null, [new(Guid.NewGuid(), "1", "Daily", "By mouth", 7, "7", null)], 0, null, [], []),
        ["POST /prescriptions/check"] = new SafetyCheckRequest([Guid.NewGuid()]),
        ["POST /prescriptions/{id:guid}/repeats"] = new RepeatRequest(1),
        ["POST /prescriptions/{id:guid}/stock"] = new SupplyRequest(Guid.NewGuid(), Guid.NewGuid(), 1),
        ["POST /prescriptions/{id:guid}/cancel"] = new ReasonRequest("Wrong"),
        ["POST /labs"] = new LabOrderRequest(Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid(), LabPriority.Routine, null, [Guid.NewGuid()]),
        ["POST /labs/{id:guid}/collect"] = new LabStepRequest(1),
        ["POST /labs/{id:guid}/results"] = new LabResultsRequest([new(Guid.NewGuid(), 1, null, null)], 1),
        ["POST /labs/{id:guid}/cancel"] = new LabCancelRequest("Wrong", 1),
        ["POST /labs/{id:guid}/review"] = new LabNoteRequest(null, 1),
        ["POST /labs/{id:guid}/release"] = new LabNoteRequest(null, 1),
        ["POST /labs/{id:guid}/draft-message"] = new DraftMessageRequest(null),
        ["POST /ai-summary"] = new { },
        ["POST /follow-ups"] = new FollowUpRequest(Guid.NewGuid(), Guid.NewGuid(), new(2027, 1, 1), null, "x"),
        ["PUT /follow-ups/{id:guid}"] = new FollowUpChange(new(2027, 1, 1), Guid.NewGuid(), 1),
        ["POST /follow-ups/{id:guid}/done"] = new OutcomeRequest("x", 1),
        ["POST /follow-ups/{id:guid}/cancel"] = new OutcomeRequest("x", 1),
        ["POST /referrals"] = new ReferralRequest(Guid.NewGuid(), Guid.NewGuid(), ReferralUrgency.Routine, "x", "x", "x"),
        ["POST /referrals/{id:guid}/sent"] = new SentRequest(null, 1),
        ["POST /referrals/{id:guid}/booked"] = new BookedRequest(DateOnly.FromDateTime(DateTime.UtcNow), 1),
        ["POST /referrals/{id:guid}/close"] = new OutcomeRequest("x", 1),
        ["POST /referrals/{id:guid}/cancel"] = new OutcomeRequest("x", 1),
        ["POST /messages"] = new MessageRequest(Guid.NewGuid(), Guid.NewGuid(), MessageKind.AskToCall),
        ["POST /messages/{id:guid}/try-again"] = null,
        ["POST /vitals"] = new VitalsRequest(null, 120, 80, null, null, null, null, null, null),
        ["POST /vitals/{id:guid}/withdraw"] = new ReasonRequest("Wrong"),
    };

    private const string Pdf = "file";

    private static HttpContent? Body(object? value) => value switch
    {
        null => null,
        Pdf => File("%PDF-1.7 test"u8.ToArray(), "letter.pdf"),
        _ => JsonContent.Create(value, value.GetType(), options: Json.Options),
    };

    private static MultipartFormDataContent File(byte[] content, string name)
    {
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return new MultipartFormDataContent { { part, "file", name } };
    }

    [Theory]
    [InlineData(Role.Doctor)]
    [InlineData(Role.Nurse)]
    public async Task Unrelated_clinician_gets_not_found_from_every_patient_endpoint(Role role)
    {
        const string prefix = "/api/patients/{patientId:guid}";
        var patient = await app.AddPatientAsync(await app.AddUserAsync(Role.Doctor));
        var client = await app.SignedInAsync(await app.AddUserAsync(role));
        var tried = 0;
        var leaks = new List<string>();
        foreach (var endpoint in app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var route = endpoint.RoutePattern.RawText!.TrimEnd('/');
            if (!route.StartsWith(prefix, StringComparison.Ordinal) || route.EndsWith("/emergency-access", StringComparison.Ordinal)) continue;
            if (!PermissionMatrix.Allows(role, endpoint.Metadata.GetMetadata<RequiresPermissionAttribute>()!.Permission)) continue;

            var method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0];
            using var request = new HttpRequestMessage(new(method),
                route.Replace("{patientId:guid}", $"{patient.Id}", StringComparison.Ordinal).Replace("{id:guid}", $"{Guid.NewGuid()}", StringComparison.Ordinal));
            if (method != "GET") request.Content = Body(Changes[$"{method} {route[prefix.Length..]}"]);
            using var response = await client.SendAsync(request, Ct);
            if (response.StatusCode is not HttpStatusCode.NotFound) leaks.Add($"{method} {route}: {(int)response.StatusCode}");
            tried++;
        }
        Assert.Empty(leaks);
        Assert.True(tried >= 10, $"Only {tried} endpoints were tried.");
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.PatientId == patient.Id && e.Action == AuditActions.RecordRefused, Ct)));
    }

    [Fact]
    public async Task Doctor_opens_patients_they_are_assigned_to_or_covering_and_only_while_it_lasts()
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var client = await app.SignedInAsync(doctor);
        async Task<HttpStatusCode> With(CareRole role, int from, int? to)
        {
            var patient = await app.AddPatientAsync();
            await Assign(patient, doctor, role, from, to);
            return await Open(client, patient);
        }
        Assert.Equal(HttpStatusCode.OK, await With(CareRole.Assigned, -10, null));
        Assert.Equal(HttpStatusCode.OK, await With(CareRole.Cover, -1, 0));
        Assert.Equal(HttpStatusCode.NotFound, await With(CareRole.Cover, -5, -1));
        Assert.Equal(HttpStatusCode.NotFound, await With(CareRole.Cover, 1, 5));
        Assert.Equal(HttpStatusCode.NotFound, await With(CareRole.Assigned, -10, -1));
    }

    [Fact]
    public async Task Changing_the_assigned_doctor_moves_access_at_once()
    {
        var (first, second) = (await app.AddUserAsync(Role.Doctor), await app.AddUserAsync(Role.Doctor));
        var patient = await app.AddPatientAsync(first);
        var (one, two) = (await app.SignedInAsync(first), await app.SignedInAsync(second));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.NotFound), (await Open(one, patient), await Open(two, patient)));

        var reception = await app.SignedInAsync(await app.AddUserAsync(Role.Receptionist));
        foreach (var doctor in new[] { second, first, second }) // Changing one's mind on the same day must work too.
        {
            var response = await reception.PostAsJsonAsync($"/api/patients/{patient.Id}/care-team", new CareTeamRequest(doctor.Id, CareRole.Assigned, app.Today, null), Ct);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.OK), (await Open(one, patient), await Open(two, patient)));
    }

    [Fact]
    public async Task Administrative_roles_see_demographics_and_no_clinical_history()
    {
        var patient = await app.AddPatientAsync();
        foreach (var role in new[] { Role.Admin, Role.Receptionist, Role.Billing })
        {
            var client = await app.SignedInAsync(await app.AddUserAsync(role));
            Assert.Equal(HttpStatusCode.OK, await Open(client, patient));
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/patients/{patient.Id}/history", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/patients/{patient.Id}/documents/clinical", Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Patient_login_reaches_no_staff_endpoint()
    {
        var patient = await app.AddPatientAsync();
        var client = await app.SignedInAsync(await app.AddUserAsync(Role.Patient));
        Assert.Equal(HttpStatusCode.Forbidden, await Open(client, patient));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/patients/search", new PatientSearch("Example", 1), Ct)).StatusCode);
    }

    [Fact]
    public async Task Search_shows_who_someone_is_but_not_what_the_record_says()
    {
        var name = $"Zx{Guid.NewGuid():N}"[..12];
        var doctor = await app.AddUserAsync(Role.Doctor);
        await app.AddPatientAsync(doctor, name);
        await app.AddPatientAsync(null, name);
        var client = await app.SignedInAsync(doctor);

        var response = await client.PostAsJsonAsync("/api/patients/search", new PatientSearch(name, 1), Ct);
        var items = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([false, true], items.Select(i => i.GetProperty("canOpen").GetBoolean()).Order());
        Assert.Equal(["canOpen", "clinicId", "dateOfBirth", "firstName", "id", "isActive", "lastName"],
            items[0].EnumerateObject().Select(p => p.Name).Order());

        // With no search text, only their own patients are listed.
        var mine = await (await client.PostAsJsonAsync("/api/patients/search", new PatientSearch("", 1), Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(1, mine.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Every_view_is_logged_with_person_patient_and_part()
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var patient = await app.AddPatientAsync(doctor);
        var client = await app.SignedInAsync(doctor);
        foreach (var part in new[] { "", "/details", "/history", "/care-team", "/documents/clinical" })
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/patients/{patient.Id}{part}", Ct)).StatusCode);

        var views = await app.QueryAsync(db => db.AuditEvents.Where(e => e.PatientId == patient.Id && e.UserId == doctor.Id && e.Action == AuditActions.Viewed)
            .OrderBy(e => e.Id).Select(e => e.RecordType).ToListAsync(Ct));
        Assert.Equal(["Record", "Details", "History", "Care team", "Clinical documents"], views);
    }

    [Fact]
    public async Task Document_of_another_patient_or_kind_is_not_found()
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var (mine, theirs) = (await app.AddPatientAsync(doctor), await app.AddPatientAsync());
        var client = await app.SignedInAsync(doctor);
        var content = "%PDF-1.7 private"u8.ToArray();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/patients/{mine.Id}/documents/clinical", File(content, "letter.pdf"), Ct)).StatusCode);
        var id = await app.QueryAsync(db => db.Documents.Where(d => d.PatientId == mine.Id).Select(d => d.Id).SingleAsync(Ct));

        var download = await client.GetAsync($"/api/patients/{mine.Id}/documents/clinical/{id}", Ct);
        Assert.Equal(content, await download.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/patients/{mine.Id}/documents/administrative/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/patients/{theirs.Id}/documents/clinical/{id}", Ct)).StatusCode);

        var disguised = await client.PostAsync($"/api/patients/{mine.Id}/documents/clinical", File("<script>alert(1)</script>"u8.ToArray(), "scan.pdf"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, disguised.StatusCode);
    }
}

/// <summary>Moves the clock, so it has its own application and database.</summary>
public sealed class EmergencyAccessTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    [Fact]
    public async Task Emergency_access_needs_a_reason_expires_and_is_reviewed()
    {
        var ct = TestContext.Current.CancellationToken;
        var patient = await app.AddPatientAsync();
        var nurse = await app.AddUserAsync(Role.Nurse);
        var client = await app.SignedInAsync(nurse);
        var url = $"/api/patients/{patient.Id}";
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{url}/emergency-access", new EmergencyRequest(" "), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"{url}/emergency-access", new EmergencyRequest("Collapsed in the waiting room"), ct)).StatusCode);

        var banner = await client.GetFromJsonAsync<JsonElement>(url, ct);
        Assert.NotEqual(JsonValueKind.Null, banner.GetProperty("emergencyAccessUntil").ValueKind);
        // It belongs to the person who asked, not to the role.
        Assert.Equal(HttpStatusCode.NotFound, (await (await app.SignedInAsync(await app.AddUserAsync(Role.Nurse))).GetAsync(url, ct)).StatusCode);

        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        var waiting = (await admin.GetFromJsonAsync<JsonElement>("/api/emergency-access", ct))[0];
        Assert.Equal("Collapsed in the waiting room", waiting.GetProperty("reason").GetString());
        var review = $"/api/emergency-access/{waiting.GetProperty("id").GetGuid()}/review";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(review, new ReviewRequest(ReviewOutcome.Concern, null), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(review, new ReviewRequest(ReviewOutcome.Appropriate, null), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync(review, new ReviewRequest(ReviewOutcome.Appropriate, null), ct)).StatusCode);

        app.Clock.Advance(TimeSpan.FromHours(4));
        Assert.Equal(HttpStatusCode.NotFound, (await (await app.SignedInAsync(nurse)).GetAsync(url, ct)).StatusCode);
    }
}
