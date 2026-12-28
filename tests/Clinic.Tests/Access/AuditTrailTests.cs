using System.Net;
using System.Net.Http.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Messages;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Medicines;
using Clinic.Web.Features.Patients;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Tests.Access;

/// <summary>Whoever sees or changes something about a patient, or gets access to them, can be found in the log.</summary>
public sealed class AuditTrailTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private Task<int> Views(User user, string part, Guid? patient) =>
        app.QueryAsync(db => db.AuditEvents.CountAsync(e => e.UserId == user.Id && e.Action == AuditActions.Viewed && e.RecordType == part && e.PatientId == patient, Ct));

    [Fact]
    public async Task Every_list_that_names_patients_is_logged()
    {
        var site = await app.AddSiteAsync();
        var (doctor, reception, billing, admin) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Receptionist, site),
            await app.AddStaffAsync(Role.Billing, site), await app.AddUserAsync(Role.Admin));
        var patient = await app.AddPatientAsync(doctor);
        var now = app.Clock.GetUtcNow();
        await app.AddAppointmentAsync(patient, doctor, site, now);
        await app.WithDbAsync(async db =>
        {
            var visit = await db.Appointments.SingleAsync(a => a.PatientId == patient.Id, Ct);
            var consultation = new Consultation { AppointmentId = visit.Id, PatientId = patient.Id, ClinicianId = doctor.Id, StartedAt = now };
            db.AddRange(consultation, new ClinicalNote { ConsultationId = consultation.Id, PatientId = patient.Id, AuthorId = doctor.Id, Type = NoteType.Medical, UpdatedAt = now },
                new Invoice { PatientId = patient.Id, SiteId = site.Id, CreatedAt = now },
                new Message { PatientId = patient.Id, SiteId = site.Id, Kind = MessageKind.AskToCall, Recipient = "a@example.com", Subject = "x", Body = "x", CreatedAt = now },
                new EmergencyAccess { PatientId = patient.Id, UserId = doctor.Id, Reason = "Collapsed", GrantedAt = now, ExpiresAt = now });
            await db.SaveChangesAsync(Ct);
            await db.Appointments.Where(a => a.Id == visit.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.Status, AppointmentStatus.Completed), Ct);
        });
        var day = $"{app.Today:yyyy-MM-dd}";
        foreach (var (user, url, part) in new[]
        {
            (doctor, "/api/notes/unsigned", "Unsigned notes"), (billing, $"/api/invoices?siteId={site.Id}&view=All&page=1", "Invoice list"),
            (billing, $"/api/invoices/visits?siteId={site.Id}&page=1", "Visits to invoice"), (reception, $"/api/messages?siteId={site.Id}&page=1", "Message list"),
            (admin, "/api/emergency-access", "Emergency access list"),
        })
        {
            Assert.Equal(HttpStatusCode.OK, (await (await app.SignedInAsync(user)).GetAsync(url, Ct)).StatusCode);
            Assert.True(await Views(user, part, patient.Id) == 1, part);
        }

        // The calendar reloads by itself, so it is logged once for the days shown.
        var client = await app.SignedInAsync(reception);
        for (var i = 0; i < 3; i++) await client.GetAsync($"/api/appointments?siteId={site.Id}&from={day}&to={day}", Ct);
        Assert.Equal(1, await Views(reception, "Calendar", null));
        await client.GetAsync($"/api/appointments?siteId={site.Id}&from={day}&to={app.Today.AddDays(1):yyyy-MM-dd}", Ct);
        Assert.Equal(2, await Views(reception, "Calendar", null));

        var doctorClient = await app.SignedInAsync(doctor);
        var medicine = Guid.NewGuid();
        await doctorClient.PostAsJsonAsync($"/api/patients/{patient.Id}/prescriptions/check", new SafetyCheckRequest([medicine]), Ct);
        Assert.Equal(1, await Views(doctor, "Safety check", patient.Id));
    }

    [Fact]
    public async Task Registering_is_a_search_and_refused_changes_are_logged()
    {
        var (reception, doctor) = (await app.AddUserAsync(Role.Receptionist), await app.AddUserAsync(Role.Doctor));
        var last = $"Zy{Guid.NewGuid():N}"[..12];
        var patient = await app.AddPatientAsync(last: last);
        var details = new PatientRequest(null, "Test", last, patient.DateOfBirth, Sex.Female, "0117 496 0999", null, null, null, null, false, true, 1);
        var found = await (await app.SignedInAsync(reception)).PostAsJsonAsync("/api/patients", new RegisterRequest(details, null, false), Ct);
        Assert.Contains(patient.Id.ToString(), await found.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.UserId == reception.Id && e.Action == AuditActions.Searched, Ct)));

        var client = await app.SignedInAsync(doctor);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/patients/{patient.Id}/allergies", new AllergyRequest("Latex", "Rash", Severity.Mild), Ct)).StatusCode);
        Assert.Equal(1, await app.QueryAsync(db => db.AuditEvents.CountAsync(e => e.UserId == doctor.Id && e.PatientId == patient.Id && e.Action == AuditActions.RecordRefused, Ct)));
    }

    [Fact]
    public async Task Access_given_and_taken_back_the_same_day_still_names_who_had_it()
    {
        var site = await app.AddSiteAsync();
        var (doctor, patient) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddPatientAsync());
        var reception = await app.SignedInAsync(await app.AddUserAsync(Role.Receptionist));
        var url = $"/api/patients/{patient.Id}/care-team";
        await reception.PostAsJsonAsync(url, new CareTeamRequest(doctor.Id, CareRole.Cover, app.Today, app.Today), Ct);
        var id = await app.QueryAsync(db => db.CareAssignments.Where(a => a.PatientId == patient.Id).Select(a => a.Id).SingleAsync(Ct));
        Assert.Equal(HttpStatusCode.NoContent, (await reception.PostAsync($"{url}/{id}/end", null, Ct)).StatusCode);
        Assert.False(await app.QueryAsync(db => db.CareAssignments.AnyAsync(a => a.PatientId == patient.Id, Ct)));
        Assert.Equal([AuditActions.Created, AuditActions.Deleted], await app.QueryAsync(db =>
            db.AuditEvents.Where(e => e.PatientId == patient.Id && e.SubjectUserId == doctor.Id).OrderBy(e => e.Id).Select(e => e.Action).ToListAsync(Ct)));
        Assert.Equal(1, await app.QueryAsync(db => db.AuditEvents.CountAsync(e => e.RecordType == nameof(StaffSite) && e.SubjectUserId == doctor.Id && e.RecordId == site.Id, Ct)));
    }

    [Fact]
    public async Task A_booking_moved_to_someone_else_names_both()
    {
        var site = await app.AddSiteAsync();
        var (first, second) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Doctor, site));
        var patient = await app.AddPatientAsync();
        await app.AddAppointmentAsync(patient, first, site, app.Clock.GetUtcNow().AddDays(1));
        await app.WithDbAsync(async db =>
        {
            (await db.Appointments.SingleAsync(a => a.PatientId == patient.Id, Ct)).ClinicianId = second.Id;
            await db.SaveChangesAsync(Ct);
        });
        var named = await app.QueryAsync(db => db.AuditEvents.Where(e => e.PatientId == patient.Id && e.Action == AuditActions.Updated).Select(e => e.SubjectUserId).ToListAsync(Ct));
        Assert.Equal(new Guid?[] { first.Id, second.Id }.Order(), named.Order());
    }

    [Fact]
    public async Task Nobody_reviews_their_own_emergency_access()
    {
        var person = await app.AddUserAsync(Role.Nurse);
        var patient = await app.AddPatientAsync();
        var now = app.Clock.GetUtcNow();
        var access = new EmergencyAccess { PatientId = patient.Id, UserId = person.Id, Reason = "Collapsed", GrantedAt = now, ExpiresAt = now };
        await app.WithDbAsync(async db =>
        {
            db.Add(access);
            await db.SaveChangesAsync(Ct);
            await db.Users.Where(u => u.Id == person.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.Role, Role.Admin).SetProperty(u => u.TwoFactorEnabled, true), Ct);
        });
        var review = new ReviewRequest(ReviewOutcome.Appropriate, null);
        Assert.Equal(HttpStatusCode.Conflict, (await (await app.SignedInAsync(person)).PostAsJsonAsync($"/api/emergency-access/{access.Id}/review", review, Ct)).StatusCode);
        // Two others at the same moment: one decision is kept, and the other person is told.
        var (one, two) = (await app.SignedInAsync(await app.AddUserAsync(Role.Admin)), await app.SignedInAsync(await app.AddUserAsync(Role.Admin)));
        var answers = await Task.WhenAll(one.PostAsJsonAsync($"/api/emergency-access/{access.Id}/review", review, Ct), two.PostAsJsonAsync($"/api/emergency-access/{access.Id}/review", review, Ct));
        Assert.Single(answers, a => a.StatusCode is HttpStatusCode.NoContent);
    }
}
