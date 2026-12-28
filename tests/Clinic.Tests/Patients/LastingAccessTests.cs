using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Labs;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Referrals;
using Clinic.Web.Features.Visits;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Tests.Patients;

/// <summary>Temporary access ends when it says it does, whatever someone starts meanwhile. Moves the clock, so it has its own database.</summary>
public sealed class LastingAccessTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<HttpStatusCode> Open(HttpClient client, Patient patient) => (await client.GetAsync($"/api/patients/{patient.Id}", Ct)).StatusCode;

    private static async Task<HttpStatusCode> Post(HttpClient client, string url, object? body = null) =>
        (await client.PostAsync(url, body is null ? null : JsonContent.Create(body, body.GetType(), options: Json.Options), Ct)).StatusCode;

    private async Task<LabTest> AddTest()
    {
        var test = new LabTest { Name = $"Test {Guid.NewGuid():N}", Unit = "g/L", IsSample = true };
        await app.WithDbAsync(async db =>
        {
            db.Add(test);
            await db.SaveChangesAsync(Ct);
        });
        return test;
    }

    [Fact]
    public async Task Work_done_under_emergency_access_does_not_outlast_it()
    {
        var site = await app.AddSiteAsync();
        var (own, visiting) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Doctor, site));
        var patient = await app.AddPatientAsync(own);
        var url = $"/api/patients/{patient.Id}";
        var ownClient = await app.SignedInAsync(own);
        await app.AddAppointmentAsync(patient, own, site, app.Clock.GetUtcNow());
        var visit = await app.QueryAsync(db => db.Appointments.Where(a => a.PatientId == patient.Id).Select(a => a.Id).SingleAsync(Ct));
        await Post(ownClient, $"/api/appointments/{visit}/arrive");
        var consultation = await (await ownClient.PostAsync($"/api/appointments/{visit}/start", null, Ct)).Content.ReadFromJsonAsync<Guid>(Ct);
        var followUp = new FollowUpRequest(Guid.NewGuid(), site.Id, app.Today, own.Id, "Ring about results");
        Assert.Equal(HttpStatusCode.OK, await Post(ownClient, $"{url}/follow-ups", followUp));
        var test = await AddTest();
        async Task<uint> Order(Guid id) => await app.QueryAsync(db => db.LabOrders.Where(o => o.Id == id).Select(o => o.Version).SingleAsync(Ct));
        async Task<Guid> Item(Guid id) => await app.QueryAsync(db => db.Set<LabOrderItem>().Where(i => i.OrderId == id).Select(i => i.Id).SingleAsync(Ct));
        var reviewed = new LabOrderRequest(Guid.NewGuid(), site.Id, null, own.Id, LabPriority.Routine, null, [test.Id]);
        Assert.Equal(HttpStatusCode.OK, await Post(ownClient, $"{url}/labs", reviewed));
        Assert.Equal(HttpStatusCode.NoContent, await Post(ownClient, $"{url}/labs/{reviewed.Id}/collect", new LabStepRequest(await Order(reviewed.Id))));
        Assert.Equal(HttpStatusCode.NoContent, await Post(ownClient, $"{url}/labs/{reviewed.Id}/results", new LabResultsRequest([new(await Item(reviewed.Id), 5, null, null)], await Order(reviewed.Id))));
        Assert.Equal(HttpStatusCode.NoContent, await Post(ownClient, $"{url}/labs/{reviewed.Id}/review", new LabNoteRequest(null, await Order(reviewed.Id))));

        var client = await app.SignedInAsync(visiting);
        Assert.Equal(HttpStatusCode.OK, await Post(client, $"{url}/emergency-access", new EmergencyRequest("Collapsed in the waiting room")));
        // A note can be written, because care must be recorded, and work can be handed to the patient's own doctor.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/consultations/{consultation}/notes/medical", new NoteRequest("Seen urgently", null, null, null, null, null), Ct)).StatusCode);
        var mine = new LabOrderRequest(Guid.NewGuid(), site.Id, null, visiting.Id, LabPriority.Urgent, null, [test.Id]);
        Assert.Equal(HttpStatusCode.BadRequest, await Post(client, $"{url}/labs", mine));
        Assert.Equal(HttpStatusCode.OK, await Post(client, $"{url}/labs", mine with { ReviewerId = own.Id }));
        Assert.Equal(HttpStatusCode.Conflict, await Post(client, $"{url}/labs/{reviewed.Id}/results", new LabResultsRequest([new(await Item(reviewed.Id), 6, null, "Typed wrongly")], await Order(reviewed.Id))));
        var version = await app.QueryAsync(db => db.FollowUps.Where(f => f.Id == followUp.Id).Select(f => f.Version).SingleAsync(Ct));
        Assert.Equal(HttpStatusCode.NoContent, await Post(client, $"{url}/follow-ups/{followUp.Id}/done", new OutcomeRequest("Rang", version)));
        Assert.Equal(HttpStatusCode.OK, await Open(client, patient));

        // Past the four hours without waiting for midnight, which would hide the end-of-day rules.
        await app.WithDbAsync(db => db.EmergencyAccess.Where(e => e.PatientId == patient.Id).ExecuteUpdateAsync(x => x.SetProperty(e => e.ExpiresAt, app.Clock.GetUtcNow().AddMinutes(-1)), Ct));
        Assert.Equal(HttpStatusCode.NotFound, await Open(client, patient));
        Assert.Equal(HttpStatusCode.OK, await Open(ownClient, patient));
    }

    [Fact]
    public async Task A_clinician_cannot_keep_a_patient_by_booking_them_again_and_again()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var reception = await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site));
        var patient = await app.AddPatientAsync();
        foreach (var day in new[] { 1, 20, 45, 46 }) await app.AddShiftAsync(doctor, site, app.Today.AddDays(day));
        BookingRequest On(int day) => new(patient.Id, site.Id, new(doctor.Id, null, app.Today.AddDays(day), new(10, 0), 30, null), AppointmentType.FollowUp, null);

        var start = app.Today;
        Assert.Equal(HttpStatusCode.OK, await Post(reception, "/api/appointments", On(1)));
        Assert.Equal(HttpStatusCode.OK, await Post(await app.SignedInAsync(doctor), "/api/appointments", On(20)));
        app.Clock.Advance(TimeSpan.FromDays(35)); // Reception's booking no longer counts. The doctor's own still opens the record.
        var client = await app.SignedInAsync(doctor);
        Assert.Equal(HttpStatusCode.OK, await Open(client, patient));
        BookingRequest later = On(1) with { Slot = new(doctor.Id, null, start.AddDays(45), new(10, 0), 30, null) };
        Assert.Equal(HttpStatusCode.BadRequest, await Post(client, "/api/appointments", later));
        Assert.Equal(HttpStatusCode.OK, await Post(await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site)), "/api/appointments", later));
    }

    [Fact]
    public async Task A_nurse_who_leaves_a_site_leaves_its_follow_ups_behind()
    {
        var site = await app.AddSiteAsync();
        var (doctor, nurse) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Nurse, site));
        var patient = await app.AddPatientAsync(doctor);
        Assert.Equal(HttpStatusCode.OK, await Post(await app.SignedInAsync(doctor), $"/api/patients/{patient.Id}/follow-ups", new FollowUpRequest(Guid.NewGuid(), site.Id, app.Today, nurse.Id, "Ring")));
        var client = await app.SignedInAsync(nurse);
        Assert.Equal(HttpStatusCode.OK, await Open(client, patient));
        await app.WithDbAsync(db => db.StaffSites.Where(s => s.UserId == nurse.Id).ExecuteDeleteAsync(Ct));
        Assert.Equal(HttpStatusCode.NotFound, await Open(client, patient));
    }

    [Fact]
    public async Task A_doctor_who_becomes_a_nurse_loses_reviews_and_medical_notes()
    {
        var site = await app.AddSiteAsync();
        var (own, changing) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Doctor, site));
        var patient = await app.AddPatientAsync(own);
        var test = await AddTest();
        var ownClient = await app.SignedInAsync(own);
        var order = new LabOrderRequest(Guid.NewGuid(), site.Id, null, changing.Id, LabPriority.Routine, null, [test.Id]);
        Assert.Equal(HttpStatusCode.OK, await Post(ownClient, $"/api/patients/{patient.Id}/labs", order));
        var version = await app.QueryAsync(db => db.LabOrders.Where(o => o.Id == order.Id).Select(o => o.Version).SingleAsync(Ct));
        await Post(ownClient, $"/api/patients/{patient.Id}/labs/{order.Id}/cancel", new LabCancelRequest("Not needed", version));

        var again = order with { Id = Guid.NewGuid() };
        Assert.Equal(HttpStatusCode.OK, await Post(ownClient, $"/api/patients/{patient.Id}/labs", again));
        Assert.Equal(HttpStatusCode.OK, await Open(await app.SignedInAsync(changing), patient));
        var elsewhere = await app.AddSiteAsync();
        await app.WithDbAsync(async db =>
        {
            await db.StaffSites.Where(s => s.UserId == changing.Id).ExecuteDeleteAsync(Ct);
            db.Add(new Clinic.Domain.Organisation.StaffSite { UserId = changing.Id, SiteId = elsewhere.Id });
            await db.SaveChangesAsync(Ct);
            await db.Users.Where(u => u.Id == changing.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.Role, Role.Nurse), Ct);
        });
        Assert.Equal(HttpStatusCode.NotFound, await Open(await app.SignedInAsync(changing), patient));
    }
}
