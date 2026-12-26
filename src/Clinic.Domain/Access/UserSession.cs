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

    public bool IsUsable(DateTimeOffset now) =>
        RevokedAt is null
        && now < CreatedAt + (Stage is SessionStage.Active ? MaximumAge : SignInLimit)
        && now < LastActiveAt + IdleLimit;
}
