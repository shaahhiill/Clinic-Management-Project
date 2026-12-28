using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Labs;
using Clinic.Domain.Organisation;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Features.Administration;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Tests.Administration;

public sealed class AttentionTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_administrator_sees_what_nobody_else_would_notice_and_it_goes_when_put_right()
    {
        var site = await app.AddSiteAsync();
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        async Task<List<(string? Kind, string Title, string Link)>> Items() =>
            [.. (await admin.GetFromJsonAsync<JsonElement>("/api/attention", Ct)).EnumerateArray().Select(i => (i.GetProperty("kind").GetString(), i.GetProperty("title").GetString()!, i.GetProperty("link").GetString()!))];
        Assert.Empty(await Items());

        var (leaver, doctor) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Doctor, site));
        await app.AddUserAsync(Role.Nurse);
        foreach (var user in new[] { leaver, doctor }) await app.AddShiftAsync(user, site, app.Today.AddDays(3));
        var patient = await app.AddPatientAsync(null, "Forgotten");
        await app.AddAppointmentAsync(await app.AddPatientAsync(doctor), doctor, site, app.Clock.GetUtcNow().AddDays(3));
        await app.WithDbAsync(async db =>
        {
            var test = new LabTest { Name = "SECRET test", IsSample = true };
            db.AddRange(test, LabOrder.Place(Guid.NewGuid(), patient.Id, site.Id, null, leaver.Id, LabPriority.Routine, null, [test], leaver.Id, app.Clock.GetUtcNow()),
                new StaffAbsence { UserId = doctor.Id, From = app.Today.AddDays(1), To = app.Today.AddDays(5), Type = AbsenceType.Sickness });
            await db.Users.Where(u => u.Id == leaver.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsActive, false), Ct);
            await db.SaveChangesAsync(Ct);
        });

        var items = await Items();
        Assert.Equal([nameof(AttentionKind.NeedsDoctor), nameof(AttentionKind.ClinicianAway), nameof(AttentionKind.NoSite)], items.Select(i => i.Kind));
        Assert.Equal($"/patients/{patient.Id}", items[0].Link);
        // What the waiting work is would be clinical.
        Assert.DoesNotContain(items, i => i.Title.Contains("SECRET", StringComparison.Ordinal) || i.Title.Contains("lab", StringComparison.OrdinalIgnoreCase));

        await app.WithDbAsync(async db =>
        {
            db.Add(new CareAssignment { PatientId = patient.Id, DoctorId = doctor.Id, Role = CareRole.Assigned, From = app.Today });
            await db.SaveChangesAsync(Ct);
        });
        Assert.DoesNotContain(nameof(AttentionKind.NeedsDoctor), (await Items()).Select(i => i.Kind));
    }

}

public sealed class UnsignedNoteTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unsigned_notes_are_listed_only_for_their_author()
    {
        var site = await app.AddSiteAsync();
        var (author, other) = (await app.AddStaffAsync(Role.Doctor, site), await app.AddStaffAsync(Role.Doctor, site));
        var patient = await app.AddPatientAsync(author);
        await app.AddAppointmentAsync(patient, author, site, app.Clock.GetUtcNow().AddDays(-60));
        await app.WithDbAsync(async db =>
        {
            var visit = await db.Appointments.SingleAsync(a => a.PatientId == patient.Id, Ct);
            var consultation = new Consultation { AppointmentId = visit.Id, PatientId = patient.Id, ClinicianId = author.Id, StartedAt = visit.Start };
            db.AddRange(consultation, new ClinicalNote { ConsultationId = consultation.Id, PatientId = patient.Id, AuthorId = author.Id, Type = NoteType.Medical, UpdatedAt = visit.Start });
            await db.SaveChangesAsync(Ct);
        });
        async Task<int> Count(Clinic.Web.Data.User user) => (await (await app.SignedInAsync(user)).GetFromJsonAsync<JsonElement>("/api/notes/unsigned", Ct)).GetArrayLength();
        Assert.Equal((1, 0), (await Count(author), await Count(other)));
    }
}
