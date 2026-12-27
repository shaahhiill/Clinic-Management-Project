using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Patients;
using Clinic.Tests.Support;
using Clinic.Web.Features.Patients;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Tests.Patients;

public sealed class PatientTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> Reception() => await app.SignedInAsync(await app.AddUserAsync(Role.Receptionist));

    private static PatientRequest Person(string first, string last) =>
        new(null, first, last, new(1990, 2, 3), Sex.Female, "0117 496 0321", null, null, null, null, false, true, 0);

    private static async Task<JsonElement> Register(HttpClient client, PatientRequest patient, bool confirmed = false, Guid? doctor = null)
    {
        var response = await client.PostAsJsonAsync("/api/patients", new RegisterRequest(patient, doctor, confirmed), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static bool IsSaved(JsonElement answer) => answer.GetProperty("id").ValueKind is JsonValueKind.String;

    [Fact]
    public async Task Likely_duplicate_is_shown_and_saved_only_after_confirming()
    {
        var client = await Reception();
        Assert.True(IsSaved(await Register(client, Person("Katherine", "Whitcombe"))));

        var similar = Person("Catherine", "Whitcombe");
        var warned = await Register(client, similar);
        Assert.False(IsSaved(warned));
        Assert.Equal("Katherine", warned.GetProperty("duplicates")[0].GetProperty("firstName").GetString());

        var saved = await Register(client, similar, confirmed: true);
        Assert.True(IsSaved(saved));
        var id = saved.GetProperty("id").GetGuid();
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.RecordId == id && e.Action == AuditActions.DuplicateDismissed, Ct)));

        // Same birthday and phone, but a different name, is a relative rather than a duplicate.
        Assert.True(IsSaved(await Register(client, Person("Bartholomew", "Quigley"))));
    }

    [Fact]
    public async Task Same_nhs_number_cannot_be_registered_twice()
    {
        var client = await Reception();
        Assert.True(IsSaved(await Register(client, Person("Ines", "Fonseca") with { NhsNumber = "999 000 1235" })));
        var again = new RegisterRequest(Person("Someone", "Else") with { NhsNumber = "9990001235" }, null, true);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/patients", again, Ct)).StatusCode);
    }

    [Fact]
    public async Task Missing_or_impossible_details_are_named()
    {
        var bad = Person(" ", "X") with { NhsNumber = "123", DateOfBirth = new(2090, 1, 1), Phone = " ", Email = "nope" };
        var response = await (await Reception()).PostAsJsonAsync("/api/patients", new RegisterRequest(bad, null, false), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["patient.firstName"], (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").EnumerateObject().Select(e => e.Name));

        response = await (await Reception()).PostAsJsonAsync("/api/patients", new RegisterRequest(bad with { FirstName = "A" }, null, false), Ct);
        Assert.Equal(["patient.dateOfBirth", "patient.email", "patient.nhsNumber"],
            (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").EnumerateObject().Select(e => e.Name).Order());
    }

    [Theory]
    [InlineData("okaf")]
    [InlineData("amara okafor")]
    [InlineData("14/3/1984")]
    [InlineData("14 Mar 1984")]
    [InlineData("0117 496 0777")]
    [InlineData("01174960777")]
    public async Task Search_understands_names_dates_and_phone_numbers(string text)
    {
        await app.WithDbAsync(async db =>
        {
            if (await db.Patients.AnyAsync(p => p.LastName == "Okafor", Ct)) return;
            db.Add(new Patient { FirstName = "Amara", LastName = "Okafor", DateOfBirth = new(1984, 3, 14), Sex = Sex.Female, Phone = "0117 496 0777", RegisteredAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        });
        var response = await (await Reception()).PostAsJsonAsync("/api/patients/search", new PatientSearch(text, 1), Ct);
        var items = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray();
        Assert.Contains(items, i => i.GetProperty("lastName").GetString() == "Okafor");
    }

    [Fact]
    public async Task Allergy_status_never_claims_more_than_was_recorded()
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var patient = await app.AddPatientAsync(doctor);
        var client = await app.SignedInAsync(doctor);
        var url = $"/api/patients/{patient.Id}";
        async Task<string?> Status() => (await client.GetFromJsonAsync<JsonElement>(url, Ct)).GetProperty("allergyStatus").GetString();
        Assert.Equal("NotRecorded", await Status());

        await client.PostAsync($"{url}/allergies/none-known", null, Ct);
        Assert.Equal("NoneKnown", await Status());

        await client.PostAsJsonAsync($"{url}/allergies", new AllergyRequest("Penicillin", "Anaphylaxis", Severity.Severe), Ct);
        Assert.Equal("Recorded", await Status());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"{url}/allergies/none-known", null, Ct)).StatusCode);

        var id = (await client.GetFromJsonAsync<JsonElement>(url, Ct)).GetProperty("allergies")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"{url}/allergies/{id}/end", new ReasonRequest("Recorded on the wrong patient"), Ct)).StatusCode);
        Assert.Equal("NotRecorded", await Status());
        Assert.True(await app.QueryAsync(db => db.Set<Allergy>().AnyAsync(a => a.Id == id && a.EndReason != null, Ct)));
    }

    [Theory]
    [InlineData("patient")]
    [InlineData("allergy")]
    [InlineData("medical_history_entry")]
    [InlineData("patient_document")]
    [InlineData("emergency_access")]
    public async Task Application_cannot_delete_clinical_records(string table)
    {
        await using var connection = new NpgsqlConnection(app.Connection("App"));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"DELETE FROM {table}", connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
