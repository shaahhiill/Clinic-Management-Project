using Clinic.Domain.Access;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Account;

public sealed record DemoRequest(Role Role);

/// <summary>The endpoint changes nothing that another visitor would see, although it is not a GET.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowsDemoAttribute : Attribute;

/// <summary>Lets anyone look around the sample clinic without a password. Off unless Demo:Enabled is set, which must never be done where
/// there are real patients. A demo session can read what its role may read and can save nothing: every endpoint that is not a GET
/// refuses it, unless it is marked with <see cref="AllowsDemoAttribute"/>.</summary>
public static class Demo
{
    public static bool IsEnabled(IConfiguration config) => config.GetValue("Demo:Enabled", false);

    public static T AllowsDemo<T>(this T endpoint) where T : IEndpointConventionBuilder => endpoint.WithMetadata(new AllowsDemoAttribute());

    public static async Task<Results<Ok<StageResponse>, NotFound>> StartAsync(DemoRequest request, IConfiguration config, Sessions sessions, ClinicDb db)
    {
        // Administrators can see accounts and the audit log, so that role is not offered.
        if (!IsEnabled(config) || request.Role is Role.Admin) return TypedResults.NotFound();
        var email = request.Role is Role.Patient ? DemoSeed.PatientEmail : DemoSeed.Staff.FirstOrDefault(s => s.Role == request.Role).Email;
        if (await db.Users.SingleOrDefaultAsync(u => u.Email == email && u.Role == request.Role && u.IsActive) is not { } user) return TypedResults.NotFound();
        sessions.Start(user, SessionStage.Active, isDemo: true);
        db.Audit(AuditActions.DemoStarted, nameof(User), user.Id, userId: user.Id, role: user.Role);
        await db.SaveChangesAsync();
        return TypedResults.Ok(new StageResponse(SessionStage.Active));
    }

    public static void UseDemoLimits(this WebApplication app) => app.Use(async (context, next) =>
    {
        var isRead = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);
        if (!isRead && context.RequestServices.GetRequiredService<CurrentUser>().IsDemo && context.GetEndpoint()?.Metadata.GetMetadata<AllowsDemoAttribute>() is null)
        {
            await TypedResults.Problem("This is a demo, so nothing is saved.", statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
            return;
        }
        await next();
    });
}

/// <summary>Fills the days around today when a demo server starts, so that visitors never find an empty calendar.</summary>
public sealed partial class DemoCalendar(IServiceScopeFactory scopes, IConfiguration config, ILogger<DemoCalendar> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Demo.IsEnabled(config)) return;
        try
        {
            using var scope = scopes.CreateScope();
            await DemoSeed.KeepCurrentAsync(scope.ServiceProvider.GetRequiredService<ClinicDb>());
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Failed(log, ex.GetType().Name); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The demo calendar could not be brought up to date: {Kind}.")]
    private static partial void Failed(ILogger logger, string kind);
}
