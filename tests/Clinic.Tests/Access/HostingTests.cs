using System.Net;
using System.Net.Http.Json;
using Clinic.Tests.Support;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Clinic.Tests.Access;

/// <summary>What only matters on a hosted server.</summary>
public sealed class HostingTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Behind_a_proxy_each_visitor_has_a_limit_of_their_own_and_cannot_pretend_to_be_another()
    {
        await using var hosted = app.WithWebHostBuilder(b => b.UseSetting("Proxy:AddressHeader", "CF-Connecting-IP")
            .ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["AccountRequestsPerMinute"] = "2" })));
        async Task<HttpStatusCode> From(string address, string claimed)
        {
            using var client = hosted.CreateClient();
            client.DefaultRequestHeaders.Add(RequestProtection.RequestHeader, "1");
            client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
            client.DefaultRequestHeaders.Add("CF-Connecting-IP", address);
            client.DefaultRequestHeaders.Add("X-Forwarded-For", claimed);
            return (await client.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("nobody@clinic.example", "wrong password here"), Ct)).StatusCode;
        }
        // Plain HTTP inside, HTTPS outside: no redirect, or the site would go round in circles.
        Assert.Equal(HttpStatusCode.Unauthorized, await From("192.0.2.1", "198.51.100.1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await From("192.0.2.1", "198.51.100.2"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await From("192.0.2.1", "198.51.100.3"));
        Assert.Equal(HttpStatusCode.Unauthorized, await From("192.0.2.2", "198.51.100.1"));
    }

    [Fact]
    public async Task Database_users_are_made_once_with_any_password_and_get_a_new_one_the_next_time()
    {
        var names = new[] { $"test_{Guid.NewGuid():N}"[..20], $"test_{Guid.NewGuid():N}"[..20] };
        string Connection(string name, string password) => new NpgsqlConnectionStringBuilder(app.Connection("Owner")) { Username = name, Password = password, Pooling = false }.ConnectionString;
        try
        {
            foreach (var password in new[] { "it's \"first\"; \\ --", "second" })
            {
                await DatabaseUsers.CreateAsync(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Owner"] = app.Connection("Owner"), ["ConnectionStrings:App"] = Connection(names[0], password), ["ConnectionStrings:Portal"] = Connection(names[1], password),
                }).Build());
                await using var connection = new NpgsqlConnection(Connection(names[0], password));
                await connection.OpenAsync(Ct);
                await using var command = new NpgsqlCommand("SELECT rolsuper OR rolbypassrls OR rolcreaterole OR rolcreatedb FROM pg_roles WHERE rolname = current_user", connection);
                Assert.Equal(false, await command.ExecuteScalarAsync(Ct));
            }
        }
        finally
        {
            await using var owner = new NpgsqlConnection(app.Connection("Owner"));
            await owner.OpenAsync(CancellationToken.None);
            foreach (var name in names)
            {
                await using var drop = new NpgsqlCommand($"DROP ROLE IF EXISTS {name}", owner);
                await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
    }
}
