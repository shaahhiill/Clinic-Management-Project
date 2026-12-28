namespace Clinic.Domain.Access;

public enum SessionStage
{
    /// <summary>Password accepted; the authenticator code is still needed.</summary>
    NeedsCode,

    /// <summary>Password accepted; the user must set up an authenticator app before continuing.</summary>
    NeedsAuthenticatorSetup,

    /// <summary>Fully signed in.</summary>
    Active,
}

public sealed class UserSession : Entity
{
    public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan MaximumAge = TimeSpan.FromHours(12);

    /// <summary>How long someone may take between the password and the authenticator step.</summary>
    public static readonly TimeSpan SignInLimit = TimeSpan.FromMinutes(5);

    public required Guid UserId { get; init; }

    /// <summary>SHA-256 of the cookie value. The value itself is never stored.</summary>
    public required byte[] TokenHash { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset LastActiveAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public required SessionStage Stage { get; set; }

    /// <summary>The user's security stamp when this session began. A new password, role, email or authenticator changes the stamp,
    /// so every session from before stops working, even one that was being made at that moment.</summary>
    public required string SecurityStamp { get; set; }

    /// <summary>When this person last proved who they are with a code. Changing someone's access needs that to be recent.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>Started without a password on a demo server. It can look, but not change anything.</summary>
    public bool IsDemo { get; init; }

    /// <summary>Wrong passwords and codes given inside this session. Too many end it.</summary>
    public int FailedChecks { get; set; }

    public bool IsUsable(DateTimeOffset now) =>
        RevokedAt is null
        && now < CreatedAt + (Stage is SessionStage.Active ? MaximumAge : SignInLimit)
        && now < LastActiveAt + IdleLimit;
}

/// <summary>A browser that one person has signed in with. It identifies the browser only, and never signs anyone in.</summary>
public sealed class KnownDevice : Entity
{
    public required Guid UserId { get; init; }

    /// <summary>SHA-256 of the cookie value.</summary>
    public required byte[] TokenHash { get; init; }
    public int FailedCount { get; init; }
    public DateTimeOffset? LockedUntil { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
}
