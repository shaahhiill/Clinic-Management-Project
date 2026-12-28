using System.Net;
using System.Net.Http.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Messages;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Messages;
using Clinic.Web.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Clinic.Tests.Messages;

/// <summary>Runs the sender itself. These share one clock and one outbox, so they are one class and run in turn.</summary>
public sealed class MessageTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private Task Run() => app.Services.GetRequiredService<Outbox>().RunAsync(Ct);

    private async Task<Patient> Patient(bool agrees = true)
    {
        var patient = await app.AddPatientAsync();
        await app.WithDbAsync(db => db.Patients.Where(p => p.Id == patient.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Email, $"{patient.Id:N}@example.com").SetProperty(p => p.AllowsEmail, agrees), Ct));
        return patient;
    }

    private Task<List<Message>> For(Patient patient) => app.QueryAsync(db => db.Messages.AsNoTracking().Where(m => m.PatientId == patient.Id).OrderBy(m => m.CreatedAt).ToListAsync(Ct));

    private async Task<(HttpClient Client, Site Site)> Reception()
    {
        var site = await app.AddSiteAsync();
        return (await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site)), site);
    }

    private static Task<HttpResponseMessage> Ask(HttpClient client, Site site, Patient patient, Guid? id = null, MessageKind kind = MessageKind.AskToCall) =>
        client.PostAsJsonAsync($"/api/patients/{patient.Id}/messages", new MessageRequest(id ?? Guid.NewGuid(), site.Id, kind), Ct);

    [Fact]
    public async Task Status_says_what_really_happened()
    {
        var (client, site) = await Reception();
        var patient = await Patient();
        app.Mail.Answer = () => SendOutcome.NotConfigured;
        await Ask(client, site, patient);
        Assert.Equal(MessageStatus.Queued, (await For(patient))[0].Status);
        await Run();
        Assert.Equal(MessageStatus.Recorded, (await For(patient))[0].Status);

        app.Mail.Answer = () => throw new IOException("refused for someone@example.com");
        var second = Guid.NewGuid();
        await Ask(client, site, patient, second);
        await Run();
        await Run(); // Not due yet, so this is not another attempt.
        Assert.Equal((MessageStatus.Queued, 1), ((await For(patient))[1].Status, (await For(patient))[1].Attempts));
        for (var i = 0; i < 2; i++)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(10));
            await Run();
        }
        var failed = (await For(patient))[1];
        Assert.Equal(MessageStatus.Failed, failed.Status);
        Assert.DoesNotContain("@", failed.Problem!, StringComparison.Ordinal);

        app.Mail.Answer = () => SendOutcome.Sent;
        client = await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/patients/{patient.Id}/messages/{second}/try-again", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/patients/{patient.Id}/messages/{second}/try-again", null, Ct)).StatusCode);
        await Run();
        Assert.Equal(MessageStatus.Sent, (await For(patient))[1].Status);
        Assert.Single(app.Mail.Sent, m => m.To == failed.Recipient);
    }

    [Fact]
    public async Task Only_patients_who_agreed_are_emailed_and_two_clicks_send_one()
    {
        var (client, site) = await Reception();
        Assert.Equal(HttpStatusCode.Conflict, (await Ask(client, site, await Patient(agrees: false))).StatusCode);
        var patient = await Patient();
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(client, site, patient, kind: MessageKind.AppointmentReminder)).StatusCode);
        var id = Guid.NewGuid();
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], [(await Ask(client, site, patient, id)).StatusCode, (await Ask(client, site, patient, id)).StatusCode]);
        // They change their mind before it goes.
        await app.WithDbAsync(db => db.Patients.Where(p => p.Id == patient.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.AllowsEmail, false), Ct));
        await Run();
        Assert.Equal(MessageStatus.Failed, Assert.Single(await For(patient)).Status);
        Assert.DoesNotContain(app.Mail.Sent, m => m.To == $"{patient.Id:N}@example.com");
    }

    [Fact]
    public async Task Nothing_goes_to_an_inactive_patient_and_only_the_same_site_can_try_again()
    {
        var (client, site) = await Reception();
        var patient = await Patient();
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK, (await Ask(client, site, patient, id)).StatusCode);
        await app.WithDbAsync(db => db.Patients.Where(p => p.Id == patient.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false), Ct));
        await Run();
        Assert.Equal(MessageStatus.Failed, Assert.Single(await For(patient)).Status);
        Assert.DoesNotContain(app.Mail.Sent, m => m.To == $"{patient.Id:N}@example.com");

        var again = $"/api/patients/{patient.Id}/messages/{id}/try-again";
        var (elsewhere, _) = await Reception();
        Assert.Equal(HttpStatusCode.NotFound, (await elsewhere.PostAsync(again, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(again, null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Each_appointment_time_gets_one_reminder_with_nothing_clinical_in_it()
    {
        app.Mail.Answer = () => SendOutcome.Sent;
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var (soon, later, refused) = (await Patient(), await Patient(), await Patient(agrees: false));
        await app.AddAppointmentAsync(soon, doctor, site, app.Clock.GetUtcNow().AddHours(30));
        await app.AddAppointmentAsync(refused, doctor, site, app.Clock.GetUtcNow().AddHours(31));
        await app.AddAppointmentAsync(later, doctor, site, app.Clock.GetUtcNow().AddDays(9));
        await app.WithDbAsync(db => db.Appointments.Where(a => a.PatientId == soon.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Reason, "SECRET"), Ct));
        await Run();
        await Run();
        var sent = Assert.Single(app.Mail.Sent, m => m.To == $"{soon.Id:N}@example.com");
        Assert.Contains(site.Phone, sent.Body, StringComparison.Ordinal);
        foreach (var secret in new[] { "SECRET", doctor.DisplayName, "Consultation", soon.LastName }) Assert.DoesNotContain(secret, sent.Body, StringComparison.Ordinal);
        Assert.Empty(await For(later));
        Assert.Empty(await For(refused));

        // Moved: they need to know the new time.
        await app.WithDbAsync(db => db.Appointments.Where(a => a.PatientId == soon.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Start, a => a.Start.AddHours(2)).SetProperty(a => a.End, a => a.End.AddHours(2)), Ct));
        await Run();
        Assert.Equal(2, (await For(soon)).Count);
    }

    [Fact]
    public async Task A_reminder_for_a_cancelled_visit_is_not_sent()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var patient = await Patient();
        await app.AddAppointmentAsync(patient, doctor, site, app.Clock.GetUtcNow().AddHours(40));
        app.Mail.Answer = () => throw new IOException();
        await Run();
        app.Mail.Answer = () => SendOutcome.Sent;
        await app.WithDbAsync(async db =>
        {
            var visit = await db.Appointments.SingleAsync(a => a.PatientId == patient.Id, Ct);
            Assert.Null(visit.MoveTo(AppointmentStatus.Cancelled, doctor.Id, app.Clock.GetUtcNow(), "Not needed"));
            await db.SaveChangesAsync(Ct);
        });
        app.Clock.Advance(TimeSpan.FromMinutes(6));
        await Run();
        Assert.Equal(MessageStatus.Failed, Assert.Single(await For(patient)).Status);
    }

    [Fact]
    public async Task Words_cannot_be_changed_afterwards()
    {
        var (client, site) = await Reception();
        await Ask(client, site, await Patient());
        await using var connection = new NpgsqlConnection(app.Connection("Owner"));
        await connection.OpenAsync(Ct);
        foreach (var sql in new[] { "UPDATE message SET body = 'x'", "UPDATE message SET recipient = 'x'", "DELETE FROM message", "TRUNCATE message" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        }
    }
}
