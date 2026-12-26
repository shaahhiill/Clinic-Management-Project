using Clinic.Domain.Access;

namespace Clinic.Web.Security;

/// <summary>Who is making this request. Filled in by <see cref="SessionAuthentication"/>.</summary>
public sealed class CurrentUser
{
    public Guid? UserId { get; private set; }
    public Role? Role { get; private set; }
    public Guid? SessionId { get; private set; }
    public SessionStage? Stage { get; private set; }

    public Guid RequiredUserId => UserId ?? throw new InvalidOperationException("Nobody is signed in.");

    public void Set(UserSession session, Role role) =>
        (UserId, Role, SessionId, Stage) = (session.UserId, role, session.Id, session.Stage);
}
