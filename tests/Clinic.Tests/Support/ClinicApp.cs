using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Clinic.Web.Messaging;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Clinic.Tests.Support;

/// <summary>The real application on a real PostgreSQL database of its own. Each test class gets a fresh copy,
/// cloned from one migrated template, so classes can run in parallel.</summary>
public sealed class ClinicApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "correct horse battery";

    private static readonly IConfiguration Secrets = new ConfigurationBuilder()
        .AddUserSecrets<Program>().AddEnvironmentVariables().Build();
    private static readonly string Template = $"clinic_test_template_{Environment.ProcessId}";
    private static readonly Lazy<Task> TemplateReady = new(CreateTemplateAsync);
    private static readonly SemaphoreSlim Cloning = new(1);

    private readonly string _database = $"clinic_test_{Guid.NewGuid():N}";

    public TestClock Clock { get; } = new();
    public TestMail Mail { get; } = new();

    /// <summary>Settings for this test class only. Set them before the server starts.</summary>
    public Dictionary<string, string?> Extra { get; } = [];

    public static string ConnectionFor(string user, string database) =>
        new NpgsqlConnectionStringBuilder(Secrets.GetConnectionString(user)
            ?? throw new InvalidOperationException("Run scripts/setup.ps1 before the tests.")) { Database = database }.ConnectionString;

    public string Connection(string user) => ConnectionFor(user, _database);

    public async ValueTask InitializeAsync()
    {
        await TemplateReady.Value;
        await Cloning.WaitAsync();
        try { await AdminAsync($"CREATE DATABASE {_database} TEMPLATE {Template}"); }
        finally { Cloning.Release(); }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await AdminAsync($"DROP DATABASE IF EXISTS {_database} WITH (FORCE)");
        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:App"] = Connection("App"),
            ["ConnectionStrings:Portal"] = Connection("Portal"),
            ["AccountRequestsPerMinute"] = "10000",
            ["Mail:PollSeconds"] = "0",
            ["PublicUrl"] = "https://clinic.test",
        }).AddInMemoryCollection(Extra));
        builder.ConfigureServices(s => s.AddSingleton<TimeProvider>(Clock).AddSingleton<IMessageSender>(Mail));
    }

    public HttpClient NewClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add(RequestProtection.RequestHeader, "1");
        return client;
    }

    public async Task<User> AddUserAsync(Role role, bool active = true)
    {
        using var scope = Services.CreateScope();
        var email = $"{role}-{Guid.NewGuid():N}@clinic.example".ToLowerInvariant();
        var user = new User { UserName = email, Email = email, DisplayName = $"Test {role}", Role = role, IsActive = active, HasChosenPassword = true };
        var result = await scope.ServiceProvider.GetRequiredService<UserManager<User>>().CreateAsync(user, Password);
        Assert.True(result.Succeeded);
        return user;
    }

    public async Task<Site> AddSiteAsync()
    {
        var site = new Site { Name = $"Site {Guid.NewGuid():N}", Address = "1 Test Street", Phone = "0117 496 0000" };
        site.Rooms.Add(new Room { SiteId = site.Id, Name = "Room 1", Type = RoomType.Consulting });
        await WithDbAsync(async db =>
        {
            db.Add(site);
            await db.SaveChangesAsync();
        });
        return site;
    }

    public async Task<User> AddStaffAsync(Role role, params Site[] sites)
    {
        var user = await AddUserAsync(role);
        await WithDbAsync(async db =>
        {
            db.AddRange(sites.Select(s => new StaffSite { UserId = user.Id, SiteId = s.Id }));
            await db.SaveChangesAsync();
        });
        return user;
    }

    public async Task<Patient> AddPatientAsync(User? doctor = null, string last = "Example")
    {
        var patient = new Patient
        {
            FirstName = "Test", LastName = last, DateOfBirth = new(1980, 5, 17), Sex = Sex.Female, Phone = "0117 496 0999",
            RegisteredAt = Clock.GetUtcNow(),
        };
        await WithDbAsync(async db =>
        {
            db.Add(patient);
            if (doctor is not null)
                db.Add(new CareAssignment { PatientId = patient.Id, DoctorId = doctor.Id, Role = CareRole.Assigned, From = Today.AddDays(-30) });
            await db.SaveChangesAsync();
        });
        return patient;
    }

    /// <summary>09:00 to 17:00.</summary>
    public Task AddShiftAsync(User user, Site site, DateOnly date) => WithDbAsync(async db =>
    {
        db.Add(new RotaShift { UserId = user.Id, SiteId = site.Id, Date = date, Start = new(9, 0), End = new(17, 0) });
        await db.SaveChangesAsync();
    });

    /// <summary>Added directly, so it can be in the past.</summary>
    public Task AddAppointmentAsync(Patient patient, User clinician, Site site, DateTimeOffset start) => WithDbAsync(async db =>
    {
        db.Add(new Appointment
        {
            PatientId = patient.Id, ClinicianId = clinician.Id, SiteId = site.Id, Start = start, End = start.AddMinutes(30), Type = AppointmentType.Consultation,
        });
        await db.SaveChangesAsync();
    });

    public DateOnly Today => Domain.ClinicTime.Date(Clock.GetUtcNow());

    /// <summary>A client with an active session, without going through the sign-in screens. An administrator has just entered a code.</summary>
    public async Task<HttpClient> SignedInAsync(User user, SessionStage stage = SessionStage.Active)
    {
        var token = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        await WithDbAsync(async db =>
        {
            if (user.Role is Role.Admin && stage is SessionStage.Active)
                await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.TwoFactorEnabled, true));
            db.Sessions.Add(new UserSession
            {
                UserId = user.Id, TokenHash = System.Security.Cryptography.SHA256.HashData(token),
                CreatedAt = Clock.GetUtcNow(), LastActiveAt = Clock.GetUtcNow(), Stage = stage,
                SecurityStamp = (await db.Users.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync())!, ConfirmedAt = Clock.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        });
        var client = NewClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{Sessions.CookieName}={Convert.ToHexString(token)}");
        return client;
    }

    public async Task WithDbAsync(Func<ClinicDb, Task> work)
    {
        using var scope = Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<ClinicDb>());
    }

    public async Task<T> QueryAsync<T>(Func<ClinicDb, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<ClinicDb>());
    }

    private static async Task CreateTemplateAsync()
    {
        await AdminAsync($"CREATE DATABASE {Template}");
        var options = new DbContextOptionsBuilder<ClinicDb>()
            .UseNpgsql(new NpgsqlConnectionStringBuilder(ConnectionFor("Owner", Template)) { Pooling = false }.ConnectionString).Options;
        await using (var db = new ClinicDb(options, new CurrentUser(), TimeProvider.System)) await db.Database.MigrateAsync();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => AdminAsync($"DROP DATABASE IF EXISTS {Template}").GetAwaiter().GetResult();
    }

    private static async Task AdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionFor("Owner", "postgres"));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>Keeps messages instead of sending them.</summary>
public sealed class TestMail : IMessageSender
{
    public System.Collections.Concurrent.ConcurrentQueue<(string To, string Subject, string Body)> Sent { get; } = new();

    /// <summary>What the mail server does. Accepts everything unless a test says otherwise.</summary>
    public Func<SendOutcome> Answer { get; set; } = () => SendOutcome.Sent;

    public Task<SendOutcome> SendAsync(string recipient, string subject, string body, CancellationToken ct)
    {
        var outcome = Answer();
        if (outcome is SendOutcome.Sent) Sent.Enqueue((recipient, subject, body));
        return Task.FromResult(outcome);
    }
}

/// <summary>Real time plus an offset that tests can move forward.</summary>
public sealed class TestClock : TimeProvider
{
    private TimeSpan _offset;
    public void Advance(TimeSpan by) => _offset += by;
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;
}
