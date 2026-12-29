using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Clinic.Domain.Medicines;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Features.Administration;
using Clinic.Web.Features.Ai;
using Clinic.Web.Features.Billing;
using Clinic.Web.Features.Labs;
using Clinic.Web.Features.Medicines;
using Clinic.Web.Features.Messages;
using Clinic.Web.Features.Organisation;
using Clinic.Web.Features.Patients;
using Clinic.Web.Features.Portal;
using Clinic.Web.Features.Referrals;
using Clinic.Web.Features.Reports;
using Clinic.Web.Features.Stock;
using Clinic.Web.Features.Visits;
using Clinic.Web.Messaging;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

// These run as the schema owner. The web application never does. "prepare" also makes the database's users, for a hosted database.
var command = args.FirstOrDefault(a => a is "migrate" or "seed" or "prepare");
var connectionName = command is null ? "App" : "Owner";

services.AddSingleton(TimeProvider.System);
services.AddHttpContextAccessor();
services.AddScoped<CurrentUser>();
services.AddScoped<Sessions>();
services.AddScoped<Attempts>();
services.AddScoped<Records>();
services.AddScoped<PortalDb>();
services.AddDbContext<ClinicDb>((sp, o) =>
    o.UseNpgsql(sp.GetRequiredService<IConfiguration>().GetConnectionString(connectionName)));

services.AddIdentityCore<User>(o =>
    {
        o.User.RequireUniqueEmail = true;
        // User names are email addresses, which may contain an apostrophe. The address itself is checked where it is entered.
        o.User.AllowedUserNameCharacters = "";
        // Length matters more than character rules. See Docs/Rules.md.
        o.Password.RequiredLength = 12;
        o.Password.RequireDigit = o.Password.RequireLowercase = o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
    })
    .AddEntityFrameworkStores<ClinicDb>()
    .AddTokenProvider<AuthenticatorTokenProvider<User>>(TokenOptions.DefaultAuthenticatorProvider);

services.AddAuthentication(SessionAuthentication.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthentication>(SessionAuthentication.SchemeName, null);
// An endpoint that declares no access rule is refused to everyone.
services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAssertion(_ => false).Build());
services.AddScoped<IAuthorizationHandler, AccessHandler>();
services.AddSingleton<IAuthorizationMiddlewareResultHandler, AuditRefusals>();

// Behind a host's proxy every request comes from the proxy, so the visitor's address is read from a header. Only a header that the host
// sets itself may be named here, because a visitor can send any other.
var addressHeader = builder.Configuration["Proxy:AddressHeader"];
if (addressHeader is not null)
    services.Configure<ForwardedHeadersOptions>(o =>
    {
        (o.ForwardedHeaders, o.ForwardedForHeaderName) = (ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, addressHeader);
        // The proxy's own address is not known in advance. Nothing else can reach the application.
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });

services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AccountEndpoints.RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        RequestProtection.Network(context.Connection.RemoteIpAddress),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>().GetValue("AccountRequestsPerMinute", 20),
            Window = TimeSpan.FromMinutes(1),
        }));
});

// Free only for organisations below a revenue limit. See Docs/COMPLIANCE.md before commercial use.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
services.AddSingleton<IMedicationSafetyProvider, SampleMedicationSafety>();

services.AddMemoryCache(o => o.SizeLimit = 500);
services.AddSingleton<AiAllowance>();
services.AddHttpClient<Assistant>();

services.Configure<MailOptions>(builder.Configuration.GetSection("Mail"));
services.AddSingleton<IMessageSender, MailMessageSender>();
services.AddSingleton<PasswordResetQueue>();
services.AddHostedService(sp => sp.GetRequiredService<PasswordResetQueue>());
services.AddSingleton<Outbox>();
services.AddHostedService(sp => sp.GetRequiredService<Outbox>());
services.AddHostedService<DemoCalendar>();

services.ConfigureHttpJsonOptions(o =>
{
    // Without numbers, because one that is not a real choice would be stored and then break every screen that shows it.
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
    // A field left out must be an error. Otherwise it silently becomes the first or zero value,
    // and the first role is administrator.
    o.SerializerOptions.RespectRequiredConstructorParameters = true;
    o.SerializerOptions.RespectNullableAnnotations = true;
});
// Development would otherwise turn an unreadable request into a server error.
services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
services.AddValidation();
services.AddProblemDetails(o => o.CustomizeProblemDetails = context =>
{
    // Name fields in errors the way the rest of the API does, so a form can match them.
    if (context.ProblemDetails is HttpValidationProblemDetails problem)
        problem.Errors = problem.Errors.ToDictionary(
            e => string.Join('.', e.Key.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)), e => e.Value);
});
services.AddExceptionHandler<Conflicts>();
services.AddExceptionHandler<AiProblems>();
services.AddOpenApi();

var app = builder.Build();

if (command is not null)
{
    using var scope = app.Services.CreateScope();
    if (command is "prepare") await DatabaseUsers.CreateAsync(app.Configuration);
    await scope.ServiceProvider.GetRequiredService<ClinicDb>().Database.MigrateAsync();
    if (command is "seed") await DemoSeed.RunAsync(scope.ServiceProvider);
    return;
}

if (addressHeader is not null) app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseRequestProtection();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseDemoLimits();

app.MapAccount();
app.MapSites();
app.MapStaff();
app.MapRota();
app.MapPatients();
app.MapPatientHistory();
app.MapRecordAccess();
app.MapAppointments();
app.MapConsultations();
app.MapVitalsAndTimeline();
app.MapPrescriptions();
app.MapLabs();
app.MapAi();
app.MapReferrals();
app.MapFollowUps();
app.MapMessages();
app.MapStock();
app.MapReports();
app.MapPatientAccounts();
app.MapPortal();
app.MapSettings();
app.MapAudit();
app.MapAttention();
app.MapServices();
app.MapInvoices();
app.Map("/api/{**path}", () => Results.NotFound()).AllowAnonymous().ExcludeFromDescription();
app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();

public partial class Program;
