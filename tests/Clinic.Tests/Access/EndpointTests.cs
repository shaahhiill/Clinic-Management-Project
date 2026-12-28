using System.Net;
using Clinic.Domain.Access;
using Clinic.Tests.Support;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.Tests.Access;

public sealed class EndpointTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    /// <summary>Adding to this list makes something public. Do so only on purpose.</summary>
    private static readonly string[] Public =
    [
        "/api/auth/session", "/api/auth/sign-in", "/api/auth/demo", "/api/auth/forgot-password", "/api/auth/reset-password",
        "/api/{**path}", "{*path:nonfile}",
    ];

    private RouteEndpoint[] Endpoints() =>
        [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()];

    [Fact]
    public void Every_endpoint_declares_who_may_use_it()
    {
        var undeclared = Endpoints().Where(e =>
            e.Metadata.GetMetadata<RequiresPermissionAttribute>() is null
            && e.Metadata.GetMetadata<RequiresStageAttribute>() is null
            && e.Metadata.GetMetadata<IAllowAnonymous>() is null).Select(e => e.RoutePattern.RawText);
        Assert.Empty(undeclared);
    }

    [Fact]
    public void Only_the_listed_endpoints_are_public()
    {
        var open = Endpoints().Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText).Distinct();
        Assert.Equal(Public.Order(), open.Order());
    }

    /// <summary>Calls every endpoint as every role, signed out, and part-way through sign-in.
    /// New endpoints are covered as soon as they are mapped.</summary>
    [Fact]
    public async Task Every_endpoint_refuses_everyone_it_should()
    {
        var ct = TestContext.Current.CancellationToken;
        var callers = new List<(string Name, Role? Role, SessionStage? Stage, HttpClient Client)>
        {
            ("signed out", null, null, app.NewClient()),
            ("before code", Role.Doctor, SessionStage.NeedsCode,
                await app.SignedInAsync(await app.AddUserAsync(Role.Doctor), SessionStage.NeedsCode)),
        };
        foreach (var role in Enum.GetValues<Role>())
            callers.Add((role.ToString(), role, SessionStage.Active, await app.SignedInAsync(await app.AddUserAsync(role))));

        var wrong = new List<string>();
        foreach (var endpoint in Endpoints().Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null))
        {
            var method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0];
            var path = System.Text.RegularExpressions.Regex.Replace(endpoint.RoutePattern.RawText!, @"\{[^}]*\}", Guid.NewGuid().ToString());
            foreach (var (name, role, stage, client) in callers)
            {
                var permitted = endpoint.Metadata.GetMetadata<RequiresPermissionAttribute>() is { } p
                    ? stage is SessionStage.Active && PermissionMatrix.Allows(role!.Value, p.Permission)
                    : stage is { } s && endpoint.Metadata.GetMetadata<RequiresStageAttribute>()!.Stages.Contains(s);
                if (permitted) continue;

                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (method is not "GET")
                    request.Content = endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("multipart/form-data") is true
                        ? new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "x" } }
                        : new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request, ct);
                var expected = stage is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
                if (response.StatusCode != expected) wrong.Add($"{method} {path} as {name}: {(int)response.StatusCode}");
            }
        }
        Assert.Empty(wrong);
    }

    /// <summary>Calls every address that takes a site as staff of another site. Administrators work at every site.</summary>
    [Fact]
    public async Task Nobody_can_ask_about_a_site_that_is_not_theirs()
    {
        var ct = TestContext.Current.CancellationToken;
        var (mine, theirs) = (await app.AddSiteAsync(), await app.AddSiteAsync());
        var today = app.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var wrong = new List<string>();
        var tried = 0;
        foreach (var role in Enum.GetValues<Role>().Except([Role.Admin, Role.Patient]))
        {
            var client = await app.SignedInAsync(await app.AddStaffAsync(role, mine));
            foreach (var endpoint in Endpoints().Where(e => e.Metadata.GetMetadata<RequiresPermissionAttribute>() is { } p && PermissionMatrix.Allows(role, p.Permission)))
            {
                var parameters = endpoint.Metadata.GetMetadata<System.Reflection.MethodInfo>()!.GetParameters();
                if (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0] is not "GET" || parameters.All(p => p.Name != "siteId")) continue;
                string Query(Guid site) => string.Join('&', parameters.Select(p => (p.Name, Type: Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType) switch
                {
                    ("siteId", _) => $"siteId={site}",
                    ("minutes", _) => "minutes=30",
                    ("page", _) => "page=1",
                    var (name, type) when type == typeof(DateOnly) => $"{name}={today}",
                    var (name, _) when p.ParameterType.IsEnum => $"{name}={Enum.GetNames(p.ParameterType)[0]}",
                    _ => null,
                }).OfType<string>());
                var path = System.Text.RegularExpressions.Regex.Replace(endpoint.RoutePattern.RawText!, @"\{[^}]*\}", Guid.NewGuid().ToString());
                using var own = await client.GetAsync($"{path}?{Query(mine.Id)}", ct);
                using var other = await client.GetAsync($"{path}?{Query(theirs.Id)}", ct);
                // The list of people a report can be sent to is empty for another site.
                if (path.EndsWith("/recipients", StringComparison.Ordinal) && await other.Content.ReadAsStringAsync(ct) is "[]") continue;
                // Their own site answers, which shows that only the site is wrong in the second request.
                if (path.Contains("/patients/", StringComparison.Ordinal) ? other.IsSuccessStatusCode : !own.IsSuccessStatusCode || other.StatusCode is not HttpStatusCode.NotFound)
                    wrong.Add($"{path} as {role}: own {(int)own.StatusCode}, other {(int)other.StatusCode} {(await other.Content.ReadAsStringAsync(ct))}");
                tried++;
            }
        }
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.True(tried > 40, $"Only {tried} were tried.");
    }
}
