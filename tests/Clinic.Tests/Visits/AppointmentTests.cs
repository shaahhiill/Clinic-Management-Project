using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Visits;
using Clinic.Web.Security;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Tests.Visits;

public sealed class AppointmentTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private DateOnly Tomorrow => app.Today.AddDays(1);

    private sealed record Place(Site Site, User Doctor, HttpClient Reception);

    /// <summary>A site with a doctor working 09:00 to 17:00 tomorrow, and a receptionist.</summary>
    private async Task<Place> OpenSiteAsync()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        await app.AddShiftAsync(doctor, site, Tomorrow);
        return new(site, doctor, await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, site)));
    }

    private BookingRequest At(Place place, Patient patient, int hour, int minute = 0) =>
        new(patient.Id, place.Site.Id, new(place.Doctor.Id, null, Tomorrow, new(hour, minute), 30, null), AppointmentType.Consultation, "Cough for two weeks");

    private static Task<HttpResponseMessage> Book(HttpClient client, BookingRequest request) => client.PostAsJsonAsync("/api/appointments", request, Ct);

    private static async Task<Guid> BookedId(HttpClient client, BookingRequest request)
    {
        var response = await Book(client, request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<Guid>(Ct);
    }

    private static async Task<string> RefusedField(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").EnumerateObject().First().Name;
    }

    private static async Task<HttpStatusCode> Open(HttpClient client, Patient patient) => (await client.GetAsync($"/api/patients/{patient.Id}", Ct)).StatusCode;

    [Fact]
    public async Task Simultaneous_bookings_give_one_success_and_clear_refusals()
    {
        var place = await OpenSiteAsync();
        var patients = new List<Patient>();
        for (var i = 0; i < 8; i++) patients.Add(await app.AddPatientAsync());

        // Overlapping, not identical, so an exact match on the start time would not be enough.
        var answers = await Task.WhenAll(patients.Select((p, i) => Book(place.Reception, At(place, p, 10, i % 2 * 15))));
        Assert.Single(answers, a => a.StatusCode is HttpStatusCode.OK);
        var refused = answers.Where(a => a.StatusCode is not HttpStatusCode.OK).ToList();
        Assert.All(refused, a => Assert.Equal(HttpStatusCode.Conflict, a.StatusCode));
        Assert.Contains("already booked", (await refused[0].Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_room_cannot_hold_two_clinicians()
    {
        var place = await OpenSiteAsync();
        var other = await app.AddStaffAsync(Role.Doctor, place.Site);
        await app.AddShiftAsync(other, place.Site, Tomorrow);
        var room = place.Site.Rooms[0].Id;
        var first = At(place, await app.AddPatientAsync(), 9);
        await BookedId(place.Reception, first with { Slot = first.Slot with { RoomId = room } });
        var second = At(place, await app.AddPatientAsync(), 9);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(place.Reception, second with { Slot = second.Slot with { RoomId = room, ClinicianId = other.Id } })).StatusCode);
    }

    [Fact]
    public async Task Cancelling_frees_the_time_and_keeps_the_record()
    {
        var place = await OpenSiteAsync();
        var id = await BookedId(place.Reception, At(place, await app.AddPatientAsync(), 11));
        Assert.Equal(HttpStatusCode.BadRequest, (await place.Reception.PostAsJsonAsync($"/api/appointments/{id}/cancel", new ReasonRequest(" "), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await place.Reception.PostAsJsonAsync($"/api/appointments/{id}/cancel", new ReasonRequest("Moved away"), Ct)).StatusCode);
        await BookedId(place.Reception, At(place, await app.AddPatientAsync(), 11));

        var details = await place.Reception.GetFromJsonAsync<JsonElement>($"/api/appointments/{id}", Ct);
        Assert.Equal("Moved away", details.GetProperty("changes")[0].GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Booking_must_fit_the_rota_unless_reception_gives_a_reason()
    {
        var place = await OpenSiteAsync();
        var patient = await app.AddPatientAsync(place.Doctor);
        var late = At(place, patient, 16, 45); // Would end after the shift.
        Assert.Equal("slot.outsideRotaReason", await RefusedField(await Book(place.Reception, late)));
        var withReason = late with { Slot = late.Slot with { OutsideRotaReason = "Agreed with the doctor" } };
        Assert.Equal("slot.start", await RefusedField(await Book(await app.SignedInAsync(place.Doctor), withReason)));
        await BookedId(place.Reception, withReason);

        var past = At(place, patient, 9) with { Slot = new(place.Doctor.Id, null, app.Today.AddDays(-1), new(9, 0), 30, "x") };
        Assert.Equal("slot.start", await RefusedField(await Book(place.Reception, past)));

        await app.WithDbAsync(async db =>
        {
            db.Add(new StaffAbsence { UserId = place.Doctor.Id, From = Tomorrow, To = Tomorrow, Type = AbsenceType.Sickness });
            await db.SaveChangesAsync(Ct);
        });
        Assert.Equal("slot.clinicianId", await RefusedField(await Book(place.Reception, withReason)));
        // The earlier booking is still there and now asks to be moved.
        var list = await place.Reception.GetFromJsonAsync<JsonElement>($"/api/appointments?siteId={place.Site.Id}&from={Tomorrow:yyyy-MM-dd}&to={Tomorrow:yyyy-MM-dd}", Ct);
        Assert.True(list[0].GetProperty("isClinicianAway").GetBoolean());
    }

    [Fact]
    public async Task Rescheduling_can_overlap_its_own_old_time_and_tells_a_second_editor()
    {
        var place = await OpenSiteAsync();
        var id = await BookedId(place.Reception, At(place, await app.AddPatientAsync(), 14));
        var version = (await place.Reception.GetFromJsonAsync<JsonElement>($"/api/appointments/{id}", Ct)).GetProperty("version").GetUInt32();
        var move = new RescheduleRequest(new(place.Doctor.Id, null, Tomorrow, new(14, 15), 30, null), version);
        Assert.Equal(HttpStatusCode.NoContent, (await place.Reception.PutAsJsonAsync($"/api/appointments/{id}/slot", move, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await place.Reception.PutAsJsonAsync($"/api/appointments/{id}/slot", move with { Slot = move.Slot with { Start = new(15, 0) } }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Free_times_are_offered_only_where_the_booking_would_succeed()
    {
        var place = await OpenSiteAsync();
        await BookedId(place.Reception, At(place, await app.AddPatientAsync(), 9, 30));
        var free = await place.Reception.GetFromJsonAsync<JsonElement>($"/api/appointments/free?siteId={place.Site.Id}&date={Tomorrow:yyyy-MM-dd}&minutes=30", Ct);
        var times = Assert.Single(free.EnumerateArray()).GetProperty("times").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.Equal(["09:00:00", "10:00:00", "10:15:00"], times.Take(3));
        Assert.Equal("16:30:00", times[^1]);
    }

    [Fact]
    public async Task A_booking_opens_the_record_and_cancelling_closes_it()
    {
        var place = await OpenSiteAsync();
        var patient = await app.AddPatientAsync();
        var doctor = await app.SignedInAsync(place.Doctor);
        Assert.Equal(HttpStatusCode.NotFound, await Open(doctor, patient));
        var id = await BookedId(place.Reception, At(place, patient, 12));
        Assert.Equal(HttpStatusCode.OK, await Open(doctor, patient));
        await place.Reception.PostAsJsonAsync($"/api/appointments/{id}/cancel", new ReasonRequest("Not needed"), Ct);
        Assert.Equal(HttpStatusCode.NotFound, await Open(doctor, patient));
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(6, true)]
    [InlineData(-29, true)]
    [InlineData(-31, false)]
    public async Task Booking_access_runs_from_7_days_before_to_30_days_after(int days, bool canOpen)
    {
        var place = await OpenSiteAsync();
        var patient = await app.AddPatientAsync();
        await app.AddAppointmentAsync(patient, place.Doctor, place.Site, app.Clock.GetUtcNow().AddDays(days));
        Assert.Equal(canOpen ? HttpStatusCode.OK : HttpStatusCode.NotFound, await Open(await app.SignedInAsync(place.Doctor), patient));
    }

    [Fact]
    public async Task Nurse_opens_only_patients_with_a_visit_today_at_their_site()
    {
        var (here, there) = (await OpenSiteAsync(), await OpenSiteAsync());
        var nurse = await app.SignedInAsync(await app.AddStaffAsync(Role.Nurse, here.Site));
        async Task<HttpStatusCode> With(Place place, int days)
        {
            var patient = await app.AddPatientAsync();
            await app.AddAppointmentAsync(patient, place.Doctor, place.Site, ClinicTime.StartOf(app.Today.AddDays(days)).AddHours(12));
            return await Open(nurse, patient);
        }
        Assert.Equal(HttpStatusCode.OK, await With(here, 0));
        Assert.Equal(HttpStatusCode.NotFound, await With(here, 1));
        Assert.Equal(HttpStatusCode.NotFound, await With(there, 0));
    }

    [Fact]
    public async Task Clinician_cannot_give_themselves_access_by_booking()
    {
        var place = await OpenSiteAsync();
        var patient = await app.AddPatientAsync();
        var doctor = await app.SignedInAsync(place.Doctor);
        Assert.Equal("patientId", await RefusedField(await Book(doctor, At(place, patient, 13))));

        // Not even while emergency access lasts.
        await doctor.PostAsJsonAsync($"/api/patients/{patient.Id}/emergency-access", new EmergencyRequest("Collapsed in the car park"), Ct);
        Assert.Equal(HttpStatusCode.OK, await Open(doctor, patient));
        Assert.Equal("patientId", await RefusedField(await Book(doctor, At(place, patient, 13))));
    }

    [Fact]
    public async Task Calendar_never_says_why_and_details_say_it_only_to_those_who_may_know()
    {
        var place = await OpenSiteAsync();
        var id = await BookedId(place.Reception, At(place, await app.AddPatientAsync(), 15));
        var list = await place.Reception.GetStringAsync($"/api/appointments?siteId={place.Site.Id}&from={Tomorrow:yyyy-MM-dd}&to={Tomorrow:yyyy-MM-dd}", Ct);
        Assert.DoesNotContain("Cough", list, StringComparison.Ordinal);

        async Task<string?> Reason(User user) =>
            (await (await app.SignedInAsync(user)).GetFromJsonAsync<JsonElement>($"/api/appointments/{id}", Ct)).GetProperty("reason").GetString();
        Assert.Equal("Cough for two weeks", await Reason(place.Doctor));
        Assert.Null(await Reason(await app.AddStaffAsync(Role.Doctor, place.Site)));
        Assert.Null(await Reason(await app.AddStaffAsync(Role.Billing, place.Site)));
        Assert.Null(await Reason(await app.AddUserAsync(Role.Admin)));
    }

    [Fact]
    public async Task Another_site_cannot_see_or_change_an_appointment()
    {
        var (mine, theirs) = (await OpenSiteAsync(), await OpenSiteAsync());
        var id = await BookedId(theirs.Reception, At(theirs, await app.AddPatientAsync(), 9));
        Assert.Equal(HttpStatusCode.NotFound, (await mine.Reception.GetAsync($"/api/appointments/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mine.Reception.PostAsJsonAsync($"/api/appointments/{id}/cancel", new ReasonRequest("x"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mine.Reception.GetAsync($"/api/appointments?siteId={theirs.Site.Id}&from={Tomorrow:yyyy-MM-dd}&to={Tomorrow:yyyy-MM-dd}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Shift_with_bookings_cannot_be_removed()
    {
        var place = await OpenSiteAsync();
        await BookedId(place.Reception, At(place, await app.AddPatientAsync(), 9));
        var shift = await app.QueryAsync(db => db.Shifts.Where(s => s.UserId == place.Doctor.Id).Select(s => s.Id).SingleAsync(Ct));
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/rota/shifts/{shift}", Ct)).StatusCode);
    }
}

/// <summary>Moves the clock, so it has its own application and database.</summary>
public sealed class BackgroundRequestTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    [Fact]
    public async Task A_screen_refreshing_itself_does_not_keep_an_unattended_session_alive()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await app.SignedInAsync(await app.AddUserAsync(Role.Doctor));
        client.DefaultRequestHeaders.Add(SessionAuthentication.BackgroundHeader, "1");
        app.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/sites", ct)).StatusCode);
        app.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/sites", ct)).StatusCode);
    }
}
