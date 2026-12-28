using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Clinic.Domain.Access;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.Tests.Access;

public sealed class SignInTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> SignIn(HttpClient client, User user, string password = ClinicApp.Password) =>
        client.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest(user.Email!, password), Ct);

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string?> Stage(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/session", Ct)).GetProperty("stage").GetString();

    [Fact]
    public async Task Doctor_signs_in_and_out()
    {
        var client = app.NewClient();
        var response = await SignIn(client, await app.AddUserAsync(Role.Doctor));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookies = response.Headers.GetValues("Set-Cookie").Select(c => c.ToLowerInvariant()).ToList();
        Assert.Equal(2, cookies.Count); // The session, and a mark that this browser is known.
        foreach (var cookie in cookies) Assert.All(new[] { "httponly", "secure", "samesite=strict", "path=/" }, flag => Assert.Contains(flag, cookie));
        Assert.Equal("Active", await Stage(client));

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/sign-out", null, Ct)).StatusCode);
        Assert.Null(await Stage(client));
    }

    [Fact]
    public async Task Wrong_password_unknown_email_and_inactive_user_look_the_same()
    {
        var active = await app.AddUserAsync(Role.Doctor);
        var inactive = await app.AddUserAsync(Role.Doctor, active: false);
        var unknown = new User { Email = "nobody@clinic.example", DisplayName = "", Role = Role.Doctor };

        var answers = new[]
        {
            await SignIn(app.NewClient(), active, "wrong password here"),
            await SignIn(app.NewClient(), inactive),
            await SignIn(app.NewClient(), unknown),
        };
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.Unauthorized, a.StatusCode));
        var messages = new List<string?>();
        foreach (var a in answers) messages.Add((await Json(a)).GetProperty("detail").GetString());
        Assert.Single(messages.Distinct());
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_passwords()
    {
        var user = await app.AddUserAsync(Role.Nurse);
        for (var i = 0; i < 5; i++) await SignIn(app.NewClient(), user, "wrong password here");
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(app.NewClient(), user)).StatusCode);
    }

    [Fact]
    public async Task Admin_must_set_up_an_authenticator_and_then_use_it()
    {
        var user = await app.AddUserAsync(Role.Admin);
        var client = app.NewClient();
        Assert.Equal("NeedsAuthenticatorSetup", (await Json(await SignIn(client, user))).GetProperty("stage").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/auth/keep-alive", null, Ct)).StatusCode);

        var key = (await Json(await client.PostAsJsonAsync("/api/auth/authenticator", new AuthenticatorRequest(null), Ct))).GetProperty("key").GetString()!;
        var bad = await client.PostAsJsonAsync("/api/auth/authenticator/confirm", new CodeRequest("000000x"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var confirmed = await client.PostAsJsonAsync("/api/auth/authenticator/confirm", new CodeRequest(Totp.Now(key)), Ct);
        var recovery = (await Json(confirmed)).GetProperty("codes")[0].GetString()!;
        Assert.Equal("Active", await Stage(client));

        var second = app.NewClient();
        Assert.Equal("NeedsCode", (await Json(await SignIn(second, user))).GetProperty("stage").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await second.PostAsync("/api/auth/keep-alive", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.PostAsJsonAsync("/api/auth/code", new CodeRequest(Totp.Now(key)), Ct)).StatusCode);
        Assert.Equal("Active", await Stage(second));

        // A recovery code works once.
        foreach (var expected in new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest })
        {
            var client3 = app.NewClient();
            await SignIn(client3, user);
            Assert.Equal(expected, (await client3.PostAsJsonAsync("/api/auth/code", new CodeRequest(recovery), Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Guessing_codes_locks_the_account_and_ends_the_attempt()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var stored = (await users.FindByIdAsync(user.Id.ToString()))!;
            await users.ResetAuthenticatorKeyAsync(stored);
            await users.SetTwoFactorEnabledAsync(stored, true);
        }
        var client = app.NewClient();
        await SignIn(client, user);
        for (var i = 0; i < 5; i++) await client.PostAsJsonAsync("/api/auth/code", new CodeRequest("000000x"), Ct);
        Assert.Null(await Stage(client));
        // The password still works, but codes are not looked at for a while.
        var again = app.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await SignIn(again, user)).StatusCode);
        Assert.Null(await Stage(client));
        Assert.True(await app.QueryAsync(db => db.Users.AnyAsync(u => u.Id == user.Id && u.CodeLockedUntil > app.Clock.GetUtcNow(), Ct)));
    }

    [Fact]
    public async Task Password_reset_link_works_once_and_ends_other_sessions()
    {
        var user = await app.AddUserAsync(Role.Doctor);
        var open = await app.SignedInAsync(user);
        var request = new ResetPasswordRequest(user.Id, Guid.NewGuid().ToString("N"), "a brand new passphrase");
        Task Sent(int minutesAgo) => app.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(x => x
            .SetProperty(u => u.LinkHash, PasswordResetQueue.Hash(request.Token)).SetProperty(u => u.LinkSentAt, app.Clock.GetUtcNow().AddMinutes(-minutesAgo)), Ct));

        await Sent(minutesAgo: 61);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.NewClient().PostAsJsonAsync("/api/auth/reset-password", request, Ct)).StatusCode);
        await Sent(minutesAgo: 59);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.NewClient().PostAsJsonAsync("/api/auth/reset-password", request with { Token = "wrong" }, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await app.NewClient().PostAsJsonAsync("/api/auth/reset-password", request, Ct)).StatusCode);
        Assert.Null(await Stage(open));
        Assert.Equal(HttpStatusCode.BadRequest, (await app.NewClient().PostAsJsonAsync("/api/auth/reset-password", request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignIn(app.NewClient(), user, "a brand new passphrase")).StatusCode);
    }

    [Fact]
    public async Task Deactivated_user_loses_access_immediately()
    {
        var user = await app.AddUserAsync(Role.Billing);
        var client = await app.SignedInAsync(user);
        Assert.Equal("Active", await Stage(client));
        await app.WithDbAsync(db => db.Users.Where(x => x.Id == user.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsActive, false), Ct));
        Assert.Null(await Stage(client));
    }

    [Fact]
    public async Task Change_without_the_application_header_is_refused()
    {
        var client = await app.SignedInAsync(await app.AddUserAsync(Role.Doctor));
        client.DefaultRequestHeaders.Remove("X-Clinic-Request");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/auth/keep-alive", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Short_password_is_rejected_with_a_field_error()
    {
        var response = await app.NewClient().PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest(Guid.NewGuid(), "x", "short"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty("newPassword", out _));
    }
}

/// <summary>Time-moving tests have their own database and clock, so they cannot expire another test's session.</summary>
public sealed class IdleTimeoutTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    [Fact]
    public async Task Activity_extends_the_session_and_inactivity_ends_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await app.SignedInAsync(await app.AddUserAsync(Role.Doctor));

        for (var i = 0; i < 2; i++)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(10));
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/keep-alive", null, ct)).StatusCode);
        }
        app.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/auth/keep-alive", null, ct)).StatusCode);
    }
}
