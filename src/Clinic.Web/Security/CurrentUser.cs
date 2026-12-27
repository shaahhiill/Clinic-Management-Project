using Clinic.Domain.Access;
using Clinic.Domain.Organisation;

namespace Clinic.Web.Security;

/// <summary>Who is making this request. Filled in by <see cref="SessionAuthentication"/>.</summary>
public sealed class CurrentUser
{
    public Guid? UserId { get; private set; }
    public Role? Role { get; private set; }
    public Guid? SessionId { get; private set; }
    public SessionStage? Stage { get; private set; }

    /// <summary>Read once for each request, so that one request never mixes old and new values.</summary>
    public Settings Settings { get; private set; } = new();

    public Guid RequiredUserId => UserId ?? throw new InvalidOperationException("Nobody is signed in.");

    public void Set(UserSession session, Role role, Settings settings) =>
        (UserId, Role, SessionId, Stage, Settings) = (session.UserId, role, session.Id, session.Stage, settings);
}
