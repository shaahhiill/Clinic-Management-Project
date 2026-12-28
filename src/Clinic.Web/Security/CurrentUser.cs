using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Clinic.Web.Security;

/// <summary>Who is making this request. Filled in by <see cref="SessionAuthentication"/>.</summary>
public sealed class CurrentUser
{
    public Guid? UserId { get; private set; }
    public Role? Role { get; private set; }
    public Guid? SessionId { get; private set; }
    public SessionStage? Stage { get; private set; }
    public DateTimeOffset? ConfirmedAt { get; private set; }
    public bool IsDemo { get; private set; }

    /// <summary>Read once for each request, so that one request never mixes old and new values.</summary>
    public Settings Settings { get; private set; } = new();

    /// <summary>How long a code counts for. After that it is asked for again before anything that changes who has access.</summary>
    private static readonly TimeSpan ConfirmationLasts = TimeSpan.FromMinutes(10);

    /// <returns>An answer that makes the screen ask for a code, or null when one was given a moment ago.</returns>
    public ProblemHttpResult? MustConfirm(DateTimeOffset now) => ConfirmedAt > now - ConfirmationLasts ? null : TypedResults.Problem(
        "Enter a code from your authenticator app to go on.", statusCode: StatusCodes.Status403Forbidden, extensions: [new("needsCode", true)]);

    public Guid RequiredUserId => UserId ?? throw new InvalidOperationException("Nobody is signed in.");

    public void Set(UserSession session, Role role, Settings settings) =>
        (UserId, Role, SessionId, Stage, ConfirmedAt, IsDemo, Settings) = (session.UserId, role, session.Id, session.Stage, session.ConfirmedAt, session.IsDemo, settings);
}
