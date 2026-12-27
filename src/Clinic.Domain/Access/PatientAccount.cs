namespace Clinic.Domain.Access;

/// <summary>How reception made sure who they were giving the account to. The document itself is never recorded.</summary>
public enum IdentityCheck { Passport, DrivingLicence, OtherPhotoId, KnownToStaff }

/// <summary>Links one login to one patient. A patient has one open account at a time.</summary>
public sealed class PatientAccount : Entity, IAudited, IPatientOwned
{
    public required Guid PatientId { get; init; }
    public required Guid UserId { get; init; }
    public required IdentityCheck IdentityCheck { get; init; }
    public required Guid InvitedBy { get; init; }
    public required DateTimeOffset InvitedAt { get; init; }

    /// <summary>Closed for good. Coming back needs a new check of identity, and so a new row.</summary>
    public DateTimeOffset? EndedAt { get; set; }
    public Guid? EndedBy { get; set; }
}
