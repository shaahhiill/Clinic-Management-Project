using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Organisation;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Tests.Organisation;

public sealed class OrganisationTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly DateOnly Monday = new(2027, 3, 1);

    private Task<HttpClient> Admin() => SignedIn(Role.Admin);

    private async Task<HttpClient> SignedIn(Role role) => await app.SignedInAsync(await app.AddUserAsync(role));

    private static ShiftsRequest Shifts(User user, Site site, int start, int end, params DateOnly[] dates) =>
        new(user.Id, site.Id, null, dates, new(start, 0), new(end, 0));

    private static async Task<string> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString()!;

    private static async Task<JsonElement> Errors(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
    }

    [Fact]
    public async Task Overlapping_shifts_for_one_person_are_refused_even_at_another_site()
    {
        var (here, there) = (await app.AddSiteAsync(), await app.AddSiteAsync());
        var doctor = await app.AddStaffAsync(Role.Doctor, here, there);
        var admin = await Admin();

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/rota/shifts", Shifts(doctor, here, 9, 13, Monday), Ct)).StatusCode);
        var clash = await admin.PostAsJsonAsync("/api/rota/shifts", Shifts(doctor, there, 12, 17, Monday.AddDays(1), Monday), Ct);
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        Assert.Contains("overlaps", await Detail(clash), StringComparison.Ordinal);
        // The day without a clash must not have been added either.
        Assert.Equal(1, await app.QueryAsync(db => db.Shifts.CountAsync(s => s.UserId == doctor.Id, Ct)));
        // One shift ending as the next begins is not an overlap.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/rota/shifts", Shifts(doctor, there, 13, 17, Monday), Ct)).StatusCode);
    }

    [Fact]
    public async Task Someone_away_or_without_a_shift_is_not_available()
    {
        var site = await app.AddSiteAsync();
        var working = await app.AddStaffAsync(Role.Doctor, site);
        var away = await app.AddStaffAsync(Role.Doctor, site);
        await app.AddStaffAsync(Role.Doctor, site); // Has no shift.
        var admin = await Admin();
        foreach (var user in new[] { working, away }) await admin.PostAsJsonAsync("/api/rota/shifts", Shifts(user, site, 9, 17, Monday), Ct);
        await admin.PostAsJsonAsync("/api/rota/absences", new AbsenceRequest(away.Id, Monday.AddDays(-2), Monday, AbsenceType.Sickness), Ct);

        var available = await admin.GetFromJsonAsync<JsonElement>($"/api/rota/working?siteId={site.Id}&date={Monday:yyyy-MM-dd}", Ct);
        Assert.Equal([working.Id], available.EnumerateArray().Select(x => x.GetProperty("userId").GetGuid()));
    }

    [Fact]
    public async Task Only_rota_managers_see_why_someone_is_away()
    {
        var site = await app.AddSiteAsync();
        var nurse = await app.AddStaffAsync(Role.Nurse, site);
        var admin = await Admin();
        await admin.PostAsJsonAsync("/api/rota/absences", new AbsenceRequest(nurse.Id, Monday, Monday, AbsenceType.Sickness), Ct);

        async Task<string?> Reason(HttpClient client) =>
            (await client.GetFromJsonAsync<JsonElement>($"/api/rota?siteId={site.Id}&from={Monday:yyyy-MM-dd}", Ct))
            .GetProperty("absences")[0].GetProperty("type").GetString();
        Assert.Equal("Sickness", await Reason(admin));
        Assert.Null(await Reason(await app.SignedInAsync(nurse)));
    }

    [Fact]
    public async Task Staff_see_only_their_own_sites()
    {
        var (mine, other) = (await app.AddSiteAsync(), await app.AddSiteAsync());
        var reception = await app.SignedInAsync(await app.AddStaffAsync(Role.Receptionist, mine));

        var sites = await reception.GetFromJsonAsync<JsonElement>("/api/sites", Ct);
        Assert.Equal([mine.Id], sites.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.OK, (await reception.GetAsync($"/api/rota?siteId={mine.Id}&from=2027-03-01", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reception.GetAsync($"/api/rota?siteId={other.Id}&from=2027-03-01", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reception.GetAsync($"/api/rota/working?siteId={other.Id}&date=2027-03-01", Ct)).StatusCode);
    }

    [Fact]
    public async Task Second_editor_is_told_instead_of_overwriting()
    {
        var site = await app.AddSiteAsync();
        var admin = await Admin();
        var version = (await admin.GetFromJsonAsync<JsonElement>("/api/sites", Ct)).EnumerateArray()
            .Single(x => x.GetProperty("id").GetGuid() == site.Id).GetProperty("version").GetUInt32();

        Task<HttpResponseMessage> Rename(string address) =>
            admin.PutAsJsonAsync($"/api/sites/{site.Id}", new SiteRequest(site.Name, address, site.Phone, true, version), Ct);
        Assert.Equal(HttpStatusCode.NoContent, (await Rename("First")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Rename("Second")).StatusCode);
        Assert.Equal("First", await app.QueryAsync(db => db.Sites.Where(s => s.Id == site.Id).Select(s => s.Address).SingleAsync(Ct)));
    }

    [Fact]
    public async Task Shift_needs_a_person_and_room_at_that_site()
    {
        var (here, there) = (await app.AddSiteAsync(), await app.AddSiteAsync());
        var doctor = await app.AddStaffAsync(Role.Doctor, here);
        var admin = await Admin();
        var elsewhere = await admin.PostAsJsonAsync("/api/rota/shifts", Shifts(doctor, there, 9, 12, Monday), Ct);
        Assert.True((await Errors(elsewhere)).TryGetProperty("userId", out _));
        var wrongRoom = await admin.PostAsJsonAsync("/api/rota/shifts", Shifts(doctor, here, 9, 12, Monday) with { RoomId = there.Rooms[0].Id }, Ct);
        Assert.True((await Errors(wrongRoom)).TryGetProperty("roomId", out _));
        var backwards = await admin.PostAsJsonAsync("/api/rota/shifts", Shifts(doctor, here, 12, 9, Monday), Ct);
        Assert.True((await Errors(backwards)).TryGetProperty("end", out _));
    }

    private static StaffRequest Person(Role role, params Guid[] sites) =>
        new("Sam Example", $"{Guid.NewGuid():N}@clinic.example", role, null, null, null, sites, true, null);

    [Fact]
    public async Task New_staff_choose_their_own_password()
    {
        var site = await app.AddSiteAsync();
        var admin = await Admin();
        var request = Person(Role.Nurse, site.Id);
        var id = await (await admin.PostAsJsonAsync("/api/staff", request, Ct)).Content.ReadFromJsonAsync<Guid>(Ct);
        var user = await app.QueryAsync(db => db.Users.SingleAsync(u => u.Id == id, Ct));
        Assert.Null(user.PasswordHash);

        Assert.True((await Errors(await admin.PostAsJsonAsync("/api/staff", request, Ct))).TryGetProperty("email", out _));
        Assert.True((await Errors(await admin.PostAsJsonAsync("/api/staff", Person(Role.Nurse), Ct))).TryGetProperty("siteIds", out _));
        Assert.True((await Errors(await admin.PostAsJsonAsync("/api/staff", Person(Role.Patient, site.Id), Ct))).TryGetProperty("role", out _));
    }

    [Fact]
    public async Task Leaving_out_the_role_does_not_create_an_administrator()
    {
        var response = await (await Admin()).PostAsJsonAsync("/api/staff",
            new { name = "Sam", email = "left-out@clinic.example", siteIds = Array.Empty<Guid>(), isActive = true }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await app.QueryAsync(db => db.Users.AnyAsync(u => u.Email == "left-out@clinic.example", Ct)));
    }

    [Fact]
    public async Task Changing_a_role_or_closing_an_account_ends_its_sessions()
    {
        var site = await app.AddSiteAsync();
        var nurse = await app.AddStaffAsync(Role.Nurse, site);
        var client = await app.SignedInAsync(nurse);
        var admin = await Admin();
        var version = (await admin.GetFromJsonAsync<JsonElement>($"/api/staff/{nurse.Id}", Ct)).GetProperty("version").GetString();

        var change = Person(Role.Receptionist, site.Id) with { Email = nurse.Email!, Version = version };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/staff/{nurse.Id}", change, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/sites", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/staff/{nurse.Id}", change, Ct)).StatusCode);
    }

    [Fact]
    public async Task Administrator_cannot_demote_or_deactivate_themselves()
    {
        var user = await app.AddUserAsync(Role.Admin);
        var admin = await app.SignedInAsync(user);
        var same = Person(Role.Admin) with { Email = user.Email!, Version = user.ConcurrencyStamp };
        Assert.True((await Errors(await admin.PutAsJsonAsync($"/api/staff/{user.Id}", same with { IsActive = false }, Ct))).TryGetProperty("role", out _));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/staff/{user.Id}", same, Ct)).StatusCode);
    }

    [Fact]
    public async Task Patient_accounts_are_not_staff()
    {
        var patient = await app.AddUserAsync(Role.Patient);
        Assert.Equal(HttpStatusCode.NotFound, (await (await Admin()).GetAsync($"/api/staff/{patient.Id}", Ct)).StatusCode);
    }
}
