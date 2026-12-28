using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Clinic.E2E;

/// <summary>A real browser in front of a real server.</summary>
/// <remarks>The test classes share one collection, so they run one after another. Several browsers at once are too much for a small
/// machine, and then a slow test looks like a broken one.</remarks>
public sealed class Browser(ClinicApp app) : IAsyncDisposable
{
    public const string OneAtATime = "Browser";

    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private readonly List<IPage> _pages = [];

    public System.Collections.Concurrent.ConcurrentQueue<string> Errors { get; } = [];
    public string Url { get; private set; } = "";

    public async Task StartAsync()
    {
        app.UseKestrel(0);
        app.StartServer();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Url = $"http://localhost:{new Uri(address).Port}";
        _playwright = await Playwright.CreateAsync();
        // Uses the browser already on the machine. Set CLINIC_BROWSER to "chrome" to use another.
        _browser = await _playwright.Chromium.LaunchAsync(new() { Channel = Environment.GetEnvironmentVariable("CLINIC_BROWSER") ?? "msedge" });
    }

    public async Task<IPage> OpenAsync()
    {
        var context = await _browser.NewContextAsync(new()
        {
            BaseURL = Url, Locale = "en-GB", TimezoneId = "Europe/London", ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce,
        });
        context.SetDefaultTimeout(30_000);
        var page = await context.NewPageAsync();
        lock (_pages) _pages.Add(page);
        page.PageError += (_, e) => Errors.Enqueue(e);
        return page;
    }

    /// <summary>Signed in without going through the sign-in screens.</summary>
    public async Task<IPage> OpenAsAsync(User user)
    {
        var page = await OpenAsync();
        using var client = await app.SignedInAsync(user);
        await page.Context.AddCookiesAsync([new()
        {
            Name = Sessions.CookieName, Value = client.DefaultRequestHeaders.GetValues("Cookie").Single().Split('=')[1],
            Domain = "localhost", Path = "/", Secure = true, HttpOnly = true, SameSite = SameSiteAttribute.Strict,
        }]);
        return page;
    }

    public async ValueTask DisposeAsync()
    {
        if (TestContext.Current.TestState?.Result is TestResult.Failed)
            foreach (var (page, i) in _pages.Select((p, i) => (p, i)))
                await page.ScreenshotAsync(new() { Path = Path.Combine(AppContext.BaseDirectory, $"failed-{i}.png"), FullPage = true });
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }
}
