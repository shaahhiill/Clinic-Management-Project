namespace Clinic.Domain.Access;

/// <summary>Append-only. The database refuses updates and deletes.</summary>
public sealed class AuditEvent
{
    public long Id { get; init; }
    public required DateTimeOffset At { get; init; }
    public Guid? UserId { get; init; }
    public Role? Role { get; init; }
    public Guid? SessionId { get; init; }
    public required string Action { get; init; }
    public string? RecordType { get; init; }
    public Guid? RecordId { get; init; }
    public Guid? PatientId { get; init; }

    /// <summary>The member of staff whose access this gave, moved or took away. Not the person who did it.</summary>
    public Guid? SubjectUserId { get; init; }

    /// <summary>Names of the fields that changed. Never their values.</summary>
    public string[] Fields { get; init; } = [];
}

public static class AuditActions
{
    public const string SignedIn = "signed-in";
    public const string SignInFailed = "sign-in-failed";
    public const string LockedOut = "locked-out";
    public const string DemoStarted = "demo-started";
    public const string SignedOut = "signed-out";
    public const string AuthenticatorFailed = "authenticator-failed";
    public const string AuthenticatorEnabled = "authenticator-enabled";
    public const string AuthenticatorReset = "authenticator-reset";
    public const string Invited = "invited";
    public const string PasswordResetRequested = "password-reset-requested";
    public const string PasswordRefused = "password-refused";
    public const string EmailChanged = "email-changed";
    public const string IdentityConfirmed = "identity-confirmed";
    public const string PasswordChanged = "password-changed";
    public const string AccessRefused = "access-refused";
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
    public const string Printed = "printed";
    public const string Exported = "exported";
    public const string Shared = "shared";
    public const string MedicineIssued = "medicine-issued";
    public const string InteractionAccepted = "interaction-accepted";
    public const string NoteSigned = "note-signed";
    public const string Viewed = "viewed";
    public const string RecordRefused = "record-refused";
    public const string Searched = "searched";
    public const string DuplicateDismissed = "duplicate-dismissed";
    public const string AiUsed = "ai-used";
}
