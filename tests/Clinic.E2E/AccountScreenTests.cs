using Clinic.Domain.Access;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Clinic.E2E;

/// <summary>What the screens themselves must do to keep an account safe. The server's part is in Clinic.Tests.</summary>
[Collection(Browser.OneAtATime)]
public sealed class AccountScreenTests(ClinicApp app) : IClassFixture<ClinicApp>, IAsyncLifetime
{
    private readonly Browser _browser = new(app);

    public async ValueTask InitializeAsync() => await _browser.StartAsync();

    public ValueTask DisposeAsync() => _browser.DisposeAsync();

    /// <summary>One test, because the server can be started only once.</summary>
    [Fact(Timeout = 240_000)]
    public async Task Links_sign_out_and_confirmation_do_what_they_say()
    {
        var ct = TestContext.Current.CancellationToken;
        await A_password_link_does_not_stay_in_the_address().WaitAsync(ct);
        await Signing_out_never_claims_more_than_happened().WaitAsync(ct);
        await Adding_staff_asks_for_a_code_and_then_goes_on(ct);
        Assert.Empty(_browser.Errors);
    }

    private async Task A_password_link_does_not_stay_in_the_address()
    {
        var page = await _browser.OpenAsync();
        await page.GotoAsync("/reset-password#user=x&token=SECRET");
        await page.GetByLabel("New password").WaitForAsync();
        Assert.Equal($"{_browser.Url}/reset-password", await page.EvaluateAsync<string>("() => location.href"));
    }

    private async Task Signing_out_never_claims_more_than_happened()
    {
        var page = await _browser.OpenAsAsync(await app.AddUserAsync(Role.Doctor));
        await page.GotoAsync("/account");
        await page.GetByRole(AriaRole.Heading, new() { Name = "My account" }).WaitForAsync();
        await page.RouteAsync("**/api/auth/sign-out", r => r.AbortAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Test Doctor" }).First.ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Sign out" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "You are still signed in" }).WaitForAsync();
        Assert.Equal(0, await page.GetByRole(AriaRole.Heading, new() { Name = "My account" }).CountAsync());

        await page.UnrouteAsync("**/api/auth/sign-out");
        await page.GetByRole(AriaRole.Button, new() { Name = "Try again" }).ClickAsync();
        await page.GetByText("You are signed out.").WaitForAsync();
    }

    private async Task Adding_staff_asks_for_a_code_and_then_goes_on(CancellationToken ct)
    {
        var admin = await app.AddUserAsync(Role.Admin);
        string key;
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var stored = (await users.FindByIdAsync(admin.Id.ToString()))!;
            await users.ResetAuthenticatorKeyAsync(stored);
            await users.SetTwoFactorEnabledAsync(stored, true);
            key = (await users.GetAuthenticatorKeyAsync(stored))!;
        }
        var page = await _browser.OpenAsAsync(admin);
        await app.WithDbAsync(db => db.Sessions.Where(s => s.UserId == admin.Id).ExecuteUpdateAsync(x => x.SetProperty(s => s.ConfirmedAt, (DateTimeOffset?)null), ct));
        await page.GotoAsync("/staff");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add staff" }).ClickAsync();
        var drawer = page.GetByRole(AriaRole.Dialog);
        await drawer.GetByLabel("Name").FillAsync("New Administrator");
        await drawer.GetByLabel("Email").FillAsync("new-admin@clinic.example");
        await drawer.GetByLabel("Role").First.ClickAsync();
        await page.GetByRole(AriaRole.Option, new() { Name = "Admin" }).ClickAsync();
        await drawer.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await drawer.GetByLabel("6-digit code").FillAsync("000000");
        await page.Keyboard.PressAsync("Enter");
        await drawer.GetByText("That code is not correct").First.WaitForAsync();
        await drawer.GetByLabel("6-digit code").FillAsync(Totp.Now(key));
        await page.Keyboard.PressAsync("Enter");
        await page.GetByText("New Administrator added").First.WaitForAsync();
        Assert.True(await app.QueryAsync(db => db.Users.AnyAsync(u => u.Email == "new-admin@clinic.example" && u.AccessSetBy == admin.Id, ct)));
    }
}
