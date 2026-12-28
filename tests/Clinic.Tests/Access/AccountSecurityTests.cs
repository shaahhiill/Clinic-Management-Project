using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Features.Organisation;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Portal;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.Tests.Access;

/// <summary>Guessing, stolen screens, old links and old passwords. Each test stands for a finding of the security audit.</summary>
public sealed class AccountSecurityTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private const string Wrong = "wrong password here";
    private const string New = "a brand new passphrase";

    private static async Task<HttpStatusCode> SignIn(HttpClient client, string email, string password = ClinicApp.Password) =>
        (await client.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest(email, password), Ct)).StatusCode;

    private static async Task<HttpStatusCode> Post(HttpClient client, string url, object? body = null) =>
        (await client.PostAsync(url, body is null ? null : JsonContent.Create(body, body.GetType(), options: Json.Options), Ct)).StatusCode;

    private static async Task<bool> IsSignedIn(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/session", Ct)).GetProperty("stage").GetString() == "Active";

    private Task<User> Load(User user) => app.QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id, Ct));

    private async Task<bool> Logged(string action, Guid user) => await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.Action == action && e.UserId == user, Ct));

    private async Task<string> WithAuthenticator(User user)
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var stored = (await users.FindByIdAsync(user.Id.ToString()))!;
        await users.ResetAuthenticatorKeyAsync(stored);
        await users.SetTwoFactorEnabledAsync(stored, true);
        return (await users.GetAuthenticatorKeyAsync(stored))!;
    }

    [Fact]
    public async Task A_stranger_cannot_lock_the_owner_out_of_a_browser_they_have_used()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        var known = app.NewClient();
        Assert.Equal(HttpStatusCode.OK, await SignIn(known, user.Email!));
        for (var i = 0; i < 6; i++) await SignIn(app.NewClient(), user.Email!, Wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn(app.NewClient(), user.Email!));
        Assert.Equal(HttpStatusCode.OK, await SignIn(known, user.Email!));
        // The known browser has a limit of its own.
        for (var i = 0; i < 5; i++) await SignIn(known, user.Email!, Wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn(known, user.Email!));
    }

    [Fact]
    public async Task Guesses_sent_together_are_all_counted_and_all_answered_alike()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => SignIn(app.NewClient(), user.Email!, Wrong)));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.Unauthorized, a));
        var after = await Load(user);
        Assert.Equal(5, after.AccessFailedCount);
        Assert.NotNull(after.LockoutEnd);
        Assert.Equal(12, await app.QueryAsync(db => db.AuditEvents.CountAsync(e => e.UserId == user.Id && (e.Action == AuditActions.SignInFailed || e.Action == AuditActions.LockedOut), Ct)));
        // A failed sign-in changes nothing about the account that is worth a line of its own.
        Assert.False(await app.QueryAsync(db => db.AuditEvents.AnyAsync(e => e.RecordId == user.Id && e.Action == AuditActions.Updated, Ct)));
    }

    [Fact]
    public async Task Wrong_codes_do_not_end_sessions_that_are_already_open()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        await WithAuthenticator(user);
        var open = await app.SignedInAsync(user);
        var guess = app.NewClient();
        await SignIn(guess, user.Email!);
        for (var i = 0; i < 6; i++) await Post(guess, "/api/auth/code", new CodeRequest("000000x"));
        Assert.True(await IsSignedIn(open));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(guess, "/api/auth/code", new CodeRequest("000000x")));
    }

    [Fact]
    public async Task Guessing_the_password_from_an_open_session_is_logged_and_ends_it()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        var client = await app.SignedInAsync(user);
        Assert.Equal(HttpStatusCode.BadRequest, await Post(client, "/api/auth/authenticator", new AuthenticatorRequest(null)));
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.BadRequest, await Post(client, "/api/auth/change-password", new ChangePasswordRequest(Wrong, New)));
        Assert.True(await Logged(AuditActions.PasswordRefused, user.Id));
        Assert.False(await IsSignedIn(client));
    }

    [Fact]
    public async Task Turning_on_an_authenticator_needs_the_password_and_ends_other_sessions()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        var (mine, other) = (await app.SignedInAsync(user), await app.SignedInAsync(user));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(mine, "/api/auth/authenticator", new AuthenticatorRequest(Wrong)));
        var setup = await (await mine.PostAsJsonAsync("/api/auth/authenticator", new AuthenticatorRequest(ClinicApp.Password), Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(await IsSignedIn(mine));
        Assert.False(await IsSignedIn(other));
        Assert.Equal(HttpStatusCode.OK, await Post(mine, "/api/auth/authenticator/confirm", new CodeRequest(Totp.Now(setup.GetProperty("key").GetString()!))));
    }

    [Fact]
    public async Task A_session_stops_when_the_account_changes_under_it_even_if_nobody_revoked_it()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        var client = await app.SignedInAsync(user);
        await app.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.SecurityStamp, "NEW"), Ct));
        Assert.False(await IsSignedIn(client));

        // Someone who signed in with only a password becomes an administrator.
        var nurse = await app.AddUserAsync(Role.Nurse);
        var before = await app.SignedInAsync(nurse);
        await app.WithDbAsync(db => db.Users.Where(u => u.Id == nurse.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.Role, Role.Admin), Ct));
        Assert.False(await IsSignedIn(before));
    }

    /// <summary>Links are sent in the background, after the answer.</summary>
    private async Task<ResetPasswordRequest> Link(string email, int number)
    {
        for (var i = 0; i < 100 && app.Mail.Sent.Count(m => m.To == email) < number; i++) await Task.Delay(50, Ct);
        var link = new Uri(app.Mail.Sent.Where(m => m.To == email).ElementAt(number - 1).Body.Split('\n').First(l => l.StartsWith("https://", StringComparison.Ordinal)));
        var parts = link.Fragment[1..].Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        return new(Guid.Parse(parts["user"]), parts["token"], New);
    }

    private Task Later(User user) => app.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.LinkSentAt, u => u.LinkSentAt - TimeSpan.FromMinutes(3)), Ct));

    [Fact]
    public async Task Only_the_newest_link_works_and_it_lifts_a_lock()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        var client = app.NewClient();
        for (var i = 0; i < 3; i++) await Post(client, "/api/auth/forgot-password", new ForgotPasswordRequest(user.Email!));
        var first = await Link(user.Email!, 1);
        await Task.Delay(300, Ct);
        Assert.Single(app.Mail.Sent, m => m.To == user.Email); // The others came too soon.

        await Later(user);
        await Post(client, "/api/auth/forgot-password", new ForgotPasswordRequest(user.Email!));
        var second = await Link(user.Email!, 2);
        for (var i = 0; i < 5; i++) await SignIn(app.NewClient(), user.Email!, Wrong);
        Assert.Equal(HttpStatusCode.BadRequest, await Post(client, "/api/auth/reset-password", first));
        Assert.Equal(HttpStatusCode.NoContent, await Post(client, "/api/auth/reset-password", second));
        Assert.Equal(HttpStatusCode.OK, await SignIn(app.NewClient(), user.Email!, New));
    }

    [Fact]
    public async Task Only_the_owner_can_move_an_account_that_has_been_used_to_another_address()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        var request = new StaffRequest("Sam", $"o'{Guid.NewGuid():N}@clinic.example", Role.Doctor, null, null, null, [site.Id], true, (await Load(doctor)).ConcurrencyStamp);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/staff/{doctor.Id}", request, Ct)).StatusCode);

        var (mine, other) = (await app.SignedInAsync(doctor), await app.SignedInAsync(doctor));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(mine, "/api/auth/change-email", new ChangeEmailRequest(request.Email, Wrong)));
        var response = await mine.PostAsJsonAsync("/api/auth/change-email", new ChangeEmailRequest(request.Email, ClinicApp.Password), Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await IsSignedIn(other));
        Assert.Equal(HttpStatusCode.OK, await SignIn(app.NewClient(), request.Email));
        for (var i = 0; i < 100 && app.Mail.Sent.All(m => m.To != doctor.Email); i++) await Task.Delay(50, Ct);
        Assert.Contains(app.Mail.Sent, m => m.To == doctor.Email);
        // An apostrophe in the address does not stop later changes.
        Assert.Equal(HttpStatusCode.NoContent, await Post(admin, $"/api/staff/{doctor.Id}/reset-authenticator"));
        Assert.False((await Load(doctor)).TwoFactorEnabled);
    }

    [Fact]
    public async Task A_corrected_invitation_goes_to_the_new_address_and_the_old_link_dies()
    {
        var site = await app.AddSiteAsync();
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        var request = new StaffRequest("Sam", $"{Guid.NewGuid():N}@clinic.example", Role.Nurse, null, null, null, [site.Id], true, null);
        var id = await (await admin.PostAsJsonAsync("/api/staff", request, Ct)).Content.ReadFromJsonAsync<Guid>(Ct);
        var old = await Link(request.Email, 1);
        var version = (await admin.GetFromJsonAsync<JsonElement>($"/api/staff/{id}", Ct)).GetProperty("version").GetString();
        var right = request with { Email = $"{Guid.NewGuid():N}@clinic.example", Version = version };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/staff/{id}", right, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await Post(app.NewClient(), "/api/auth/reset-password", old));
        Assert.Equal(HttpStatusCode.NoContent, await Post(app.NewClient(), "/api/auth/reset-password", await Link(right.Email, 1)));
    }

    [Fact]
    public async Task An_account_opened_again_does_not_take_the_old_password()
    {
        var site = await app.AddSiteAsync();
        var nurse = await app.AddStaffAsync(Role.Nurse, site);
        await WithAuthenticator(nurse);
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        foreach (var isActive in new[] { false, true })
        {
            var request = new StaffRequest("Sam", nurse.Email!, Role.Nurse, null, null, null, [site.Id], isActive, (await Load(nurse)).ConcurrencyStamp);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/staff/{nurse.Id}", request, Ct)).StatusCode);
        }
        var after = await Load(nurse);
        Assert.Equal((true, false, null), (after.IsActive, after.TwoFactorEnabled, after.PasswordHash));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn(app.NewClient(), nurse.Email!));
        Assert.Equal(HttpStatusCode.NoContent, await Post(app.NewClient(), "/api/auth/reset-password", await Link(nurse.Email!, 1)));
        Assert.Equal(HttpStatusCode.OK, await SignIn(app.NewClient(), nurse.Email!, New));
    }

    [Fact]
    public async Task Changing_who_has_access_needs_a_fresh_code()
    {
        var site = await app.AddSiteAsync();
        var (user, nurse) = (await app.AddUserAsync(Role.Admin), await app.AddStaffAsync(Role.Nurse, site));
        var key = await WithAuthenticator(user);
        var admin = await app.SignedInAsync(user);
        await app.WithDbAsync(db => db.Sessions.Where(s => s.UserId == user.Id).ExecuteUpdateAsync(x => x.SetProperty(s => s.ConfirmedAt, app.Clock.GetUtcNow().AddMinutes(-11)), Ct));

        var add = new StaffRequest("Sam", $"{Guid.NewGuid():N}@clinic.example", Role.Admin, null, null, null, [], true, null);
        var refused = await admin.PostAsJsonAsync("/api/staff", add, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True((await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("needsCode").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, await Post(admin, $"/api/staff/{nurse.Id}/reset-authenticator"));
        var promote = new StaffRequest("Sam", nurse.Email!, Role.Admin, null, null, null, [site.Id], true, (await Load(nurse)).ConcurrencyStamp);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync($"/api/staff/{nurse.Id}", promote, Ct)).StatusCode);
        // A new job title gives nobody anything.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/staff/{nurse.Id}", promote with { Role = Role.Nurse, JobTitle = "Senior nurse" }, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, await Post(admin, "/api/auth/confirm", new CodeRequest("000000x")));
        Assert.Equal(HttpStatusCode.NoContent, await Post(admin, "/api/auth/confirm", new CodeRequest(Totp.Now(key))));
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff", add, Ct)).StatusCode);
        // Never their own, even then.
        Assert.Equal(HttpStatusCode.Conflict, await Post(admin, $"/api/staff/{user.Id}/reset-authenticator"));
    }

    [Fact]
    public async Task Guessing_confirmation_codes_ends_the_session()
    {
        var user = await app.AddUserAsync(Role.Admin);
        await WithAuthenticator(user);
        var admin = await app.SignedInAsync(user);
        for (var i = 0; i < 5; i++) await Post(admin, "/api/auth/confirm", new CodeRequest("000000x"));
        Assert.False(await IsSignedIn(admin));
    }

    [Fact]
    public async Task An_administrator_cannot_give_a_record_to_an_account_they_made()
    {
        var site = await app.AddSiteAsync();
        var patient = await app.AddPatientAsync();
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        var add = new StaffRequest("Sam", $"{Guid.NewGuid():N}@clinic.example", Role.Doctor, null, null, null, [site.Id], true, null);
        var id = await (await admin.PostAsJsonAsync("/api/staff", add, Ct)).Content.ReadFromJsonAsync<Guid>(Ct);
        var care = new CareTeamRequest(id, CareRole.Assigned, app.Today, null);
        Assert.Equal(HttpStatusCode.BadRequest, await Post(admin, $"/api/patients/{patient.Id}/care-team", care));
        Assert.Equal(HttpStatusCode.NoContent, await Post(await app.SignedInAsync(await app.AddUserAsync(Role.Admin)), $"/api/patients/{patient.Id}/care-team", care));
    }

    [Fact]
    public async Task A_role_cannot_change_while_notes_wait_for_a_signature()
    {
        var site = await app.AddSiteAsync();
        var doctor = await app.AddStaffAsync(Role.Doctor, site);
        var patient = await app.AddPatientAsync(doctor);
        await app.AddAppointmentAsync(patient, doctor, site, app.Clock.GetUtcNow());
        await app.WithDbAsync(async db =>
        {
            var visit = await db.Appointments.SingleAsync(a => a.PatientId == patient.Id, Ct);
            var consultation = new Consultation { AppointmentId = visit.Id, PatientId = patient.Id, ClinicianId = doctor.Id, StartedAt = visit.Start };
            db.AddRange(consultation, new ClinicalNote { ConsultationId = consultation.Id, PatientId = patient.Id, AuthorId = doctor.Id, Type = NoteType.Medical, UpdatedAt = visit.Start });
            await db.SaveChangesAsync(Ct);
        });
        var admin = await app.SignedInAsync(await app.AddUserAsync(Role.Admin));
        var request = new StaffRequest("Sam", doctor.Email!, Role.Nurse, null, null, null, [site.Id], true, (await Load(doctor)).ConcurrencyStamp);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/staff/{doctor.Id}", request, Ct)).StatusCode);
    }

    private async Task<(HttpClient Reception, Patient Patient, PatientRequest Details)> PatientWithEmail()
    {
        var patient = await app.AddPatientAsync();
        var email = $"{patient.Id:N}@example.com";
        await app.WithDbAsync(db => db.Patients.Where(p => p.Id == patient.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Email, email), Ct));
        var version = await app.QueryAsync(db => db.Patients.Where(p => p.Id == patient.Id).Select(p => p.Version).SingleAsync(Ct));
        return (await app.SignedInAsync(await app.AddUserAsync(Role.Receptionist)), patient,
            new PatientRequest(null, patient.FirstName, patient.LastName, patient.DateOfBirth, patient.Sex, patient.Phone, email, null, null, null, false, true, version));
    }

    [Fact]
    public async Task A_new_address_closes_the_patients_account_and_whoever_entered_it_cannot_invite()
    {
        var (reception, patient, details) = await PatientWithEmail();
        var url = $"/api/patients/{patient.Id}";
        Assert.Equal(HttpStatusCode.NoContent, await Post(reception, $"{url}/portal", new InvitePatientRequest(IdentityCheck.Passport)));
        Assert.Equal(HttpStatusCode.NoContent, await Post(app.NewClient(), "/api/auth/reset-password", await Link(details.Email!, 1)));
        var login = await app.QueryAsync(db => db.Users.SingleAsync(u => u.Email == details.Email, Ct));
        var open = await app.SignedInAsync(login);
        Assert.Equal(HttpStatusCode.OK, (await open.GetAsync("/api/portal/details", Ct)).StatusCode);

        var edited = await reception.PutAsJsonAsync($"{url}/details", details with { Email = $"new-{patient.Id:N}@example.com" }, Ct);
        Assert.True((await edited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hasClosedAccount").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await open.GetAsync("/api/portal/details", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn(app.NewClient(), details.Email!, New));

        var invite = new InvitePatientRequest(IdentityCheck.Passport);
        Assert.Equal(HttpStatusCode.Conflict, await Post(reception, $"{url}/portal", invite));
        Assert.Equal(HttpStatusCode.NoContent, await Post(await app.SignedInAsync(await app.AddUserAsync(Role.Receptionist)), $"{url}/portal", invite));
    }

    [Theory]
    [InlineData("/allergies", "{\"substance\":\"Latex\",\"reaction\":\"Rash\",\"severity\":99}")]
    [InlineData("/history", "{\"condition\":\"x\",\"onsetYear\":null,\"status\":7,\"notes\":null}")]
    public async Task A_choice_that_does_not_exist_is_refused(string path, string json)
    {
        var doctor = await app.AddUserAsync(Role.Doctor);
        var patient = await app.AddPatientAsync(doctor);
        var body = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await (await app.SignedInAsync(doctor)).PostAsync($"/api/patients/{patient.Id}{path}", body, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("::ffff:192.0.2.1", "192.0.2.1", true)]
    [InlineData("192.0.2.1", "192.0.2.2", false)]
    public void Request_limits_count_one_connection_as_one(string one, string two, bool same) =>
        Assert.Equal(same, RequestProtection.Network(IPAddress.Parse(one)) == RequestProtection.Network(IPAddress.Parse(two)));
}
