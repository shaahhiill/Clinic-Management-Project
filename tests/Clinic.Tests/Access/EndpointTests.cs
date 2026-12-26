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
        "/api/auth/session", "/api/auth/sign-in", "/api/auth/forgot-password", "/api/auth/reset-password",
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
}
