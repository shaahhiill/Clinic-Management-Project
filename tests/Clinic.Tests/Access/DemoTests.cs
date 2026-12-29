using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Visits;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.Tests.Access;

/// <summary>Anyone may start a demo where it is on, so it must never be able to change anything.</summary>
public sealed class DemoTests(ClinicApp app) : IClassFixture<ClinicApp>, IAsyncLifetime
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private WebApplicationFactory<Program> _demo = null!;

    public async ValueTask InitializeAsync()
    {
        _demo = app.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Demo:Enabled"] = "true" })));
        using var scope = app.Services.CreateScope();
        await DemoSeed.RunAsync(scope.ServiceProvider);
    }

    public ValueTask DisposeAsync() => _demo.DisposeAsync();

    private async Task<HttpClient> StartAsync(Role role)
    {
        var client = _demo.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(RequestProtection.RequestHeader, "1");
        using var response = await client.PostAsJsonAsync("/api/auth/demo", new { role = role.ToString() }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    [Fact]
    public async Task It_is_off_unless_it_is_asked_for_and_never_opens_an_administrator()
    {
        using var off = app.NewClient();
        Assert.Equal(HttpStatusCode.NotFound, (await off.PostAsJsonAsync("/api/auth/demo", new { role = "Doctor" }, Ct)).StatusCode);
        Assert.Contains("\"offersDemo\":false", await off.GetStringAsync("/api/auth/session", Ct));

        using var on = _demo.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        on.DefaultRequestHeaders.Add(RequestProtection.RequestHeader, "1");
        Assert.Contains("\"offersDemo\":true", await on.GetStringAsync("/api/auth/session", Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await on.PostAsJsonAsync("/api/auth/demo", new { role = "Admin" }, Ct)).StatusCode);
        Assert.Contains("\"stage\":null", await on.GetStringAsync("/api/auth/session", Ct));
    }

    /// <summary>Calls every endpoint that is not a GET, as every role on offer. New endpoints are covered as soon as they are mapped.</summary>
    [Fact]
    public async Task It_can_look_around_but_every_change_is_refused()
    {
        var endpoints = _demo.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(e => (Endpoint: e, Method: e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0])).Where(e => e.Method is not "GET").ToArray();
        Assert.Equal(["/api/auth/keep-alive", "/api/auth/sign-out", "/api/patients/search", "/api/patients/{patientId:guid}/ai-summary",
                "/api/patients/{patientId:guid}/labs/{id:guid}/draft-message", "/api/patients/{patientId:guid}/prescriptions/check"],
            endpoints.Where(e => e.Endpoint.Metadata.GetMetadata<AllowsDemoAttribute>() is not null).Select(e => e.Endpoint.RoutePattern.RawText).Order(StringComparer.Ordinal));

        var wrong = new List<string>();
        var refused = 0;
        foreach (var role in Enum.GetValues<Role>().Except([Role.Admin]))
        {
            using var client = await StartAsync(role);
            Assert.Contains("\"isDemo\":true", await client.GetStringAsync("/api/auth/session", Ct));
            if (role is not Role.Patient)
                Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/patients/search", new { text = "Okafor", page = 1 }, Ct)).StatusCode);

            foreach (var (endpoint, method) in endpoints.Where(e => e.Endpoint.Metadata.GetMetadata<AllowsDemoAttribute>() is null))
            {
                var path = Regex.Replace(endpoint.RoutePattern.RawText!, @"\{[^}]*\}", Guid.NewGuid().ToString());
                using var request = new HttpRequestMessage(new HttpMethod(method), path)
                {
                    Content = endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("multipart/form-data") is true
                        ? new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "x" } }
                        : new StringContent("{}", Encoding.UTF8, "application/json"),
                };
                using var response = await client.SendAsync(request, Ct);
                if (response.StatusCode is not HttpStatusCode.Forbidden) wrong.Add($"{method} {path} as {role}: {(int)response.StatusCode}");
                if ((await response.Content.ReadAsStringAsync(Ct)).Contains("This is a demo", StringComparison.Ordinal)) refused++;
            }
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/sign-out", null, Ct)).StatusCode);
        }
        Assert.Empty(wrong);
        Assert.True(refused > 40, $"Only {refused} were refused because of the demo.");
    }

    [Fact]
    public async Task Someone_who_signs_in_with_a_password_can_still_work_there()
    {
        using var client = _demo.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(RequestProtection.RequestHeader, "1");
        await client.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("reception@clinic.example", DemoSeed.Password), Ct);
        Assert.Contains("\"isDemo\":false", await client.GetStringAsync("/api/auth/session", Ct));
        // Refused for what is in it, not because of who sent it.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/patients", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task The_calendar_is_brought_up_to_date_and_only_once()
    {
        // As if the clinic had been left alone for a month.
        await app.WithDbAsync(db => db.Appointments.ExecuteUpdateAsync(x => x.SetProperty(a => a.Start, a => a.Start.AddDays(-30)).SetProperty(a => a.End, a => a.End.AddDays(-30)), Ct));
        var counts = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            await app.WithDbAsync(DemoSeed.KeepCurrentAsync);
            counts.Add(await app.QueryAsync(db => db.Appointments.CountAsync(Ct)));
        }
        Assert.Equal(counts[0], counts[1]);
        var now = DateTimeOffset.UtcNow;
        var tomorrow = ClinicTime.StartOf(ClinicTime.Date(now).AddDays(1));
        Assert.True(await app.QueryAsync(db => db.Appointments.CountAsync(a => a.Start >= tomorrow && a.Status == AppointmentStatus.Scheduled, Ct)) > 10);
        Assert.False(await app.QueryAsync(db => db.Appointments.AnyAsync(a => a.End < now.AddHours(-1) && (a.Status == AppointmentStatus.Scheduled || a.Status == AppointmentStatus.Arrived), Ct)));
    }
}
