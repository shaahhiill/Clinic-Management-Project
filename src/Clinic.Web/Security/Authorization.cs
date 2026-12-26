using Clinic.Domain.Access;
using Clinic.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Clinic.Web.Security;

/// <summary>The endpoint needs a fully signed-in user whose role has this permission.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequiresPermissionAttribute(Permission permission)
    : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public Permission Permission { get; } = permission;
    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}

/// <summary>The endpoint needs a session at one of these stages, whatever the role.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequiresStageAttribute(params SessionStage[] stages)
    : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public IReadOnlyList<SessionStage> Stages { get; } = stages;
    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [this];
}

public static class EndpointAccess
{
    public static T Requires<T>(this T endpoint, Permission permission) where T : IEndpointConventionBuilder =>
        endpoint.WithMetadata(new RequiresPermissionAttribute(permission));

    public static T RequiresStage<T>(this T endpoint, params SessionStage[] stages) where T : IEndpointConventionBuilder =>
        endpoint.WithMetadata(new RequiresStageAttribute(stages));
}

public sealed class AccessHandler(CurrentUser current) : IAuthorizationHandler
{
    public Task HandleAsync(AuthorizationHandlerContext context)
    {
        foreach (var requirement in context.PendingRequirements.ToList())
        {
            var ok = requirement switch
            {
                RequiresPermissionAttribute p => current is { Stage: SessionStage.Active, Role: { } role }
                                                 && PermissionMatrix.Allows(role, p.Permission),
                RequiresStageAttribute s => current.Stage is { } stage && s.Stages.Contains(stage),
                _ => false,
            };
            if (ok) context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}

/// <summary>Records refused requests from signed-in users before returning 403.</summary>
public sealed class AuditRefusals : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
            var db = context.RequestServices.GetRequiredService<ClinicDb>();
            db.Audit(AuditActions.AccessRefused, (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText is { } route
                ? route[..Math.Min(route.Length, 60)] : null);
            await db.SaveChangesAsync(context.RequestAborted);
        }
        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
