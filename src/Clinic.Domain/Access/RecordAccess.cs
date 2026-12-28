namespace Clinic.Domain.Access;

public enum CareRole { Assigned, Cover }

/// <summary>Gives a doctor access to a patient's record for as long as it runs. A patient has one assigned doctor at a time.</summary>
public sealed class CareAssignment : Entity, IAudited, IPatientOwned
{
    public required Guid PatientId { get; init; }
    public required Guid DoctorId { get; init; }
    public required CareRole Role { get; init; }
    public required DateOnly From { get; init; }

    /// <summary>The last day. Null while it continues.</summary>
    public DateOnly? To { get; set; }
}

public enum ReviewOutcome { Appropriate, Concern }

/// <summary>A clinician opened a record they are not normally allowed to see. An administrator reviews each one.</summary>
public sealed class EmergencyAccess : Entity, IAudited, IPatientOwned, IVersioned
{
    public static readonly TimeSpan Duration = TimeSpan.FromHours(4);

    public required Guid PatientId { get; init; }
    public required Guid UserId { get; init; }
    public required string Reason { get; init; }
    public required DateTimeOffset GrantedAt { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public ReviewOutcome? Outcome { get; set; }
    public string? ReviewNote { get; set; }
    public uint Version { get; init; }
}
