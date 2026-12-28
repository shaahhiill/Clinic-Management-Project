using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Microsoft.AspNetCore.Identity;

namespace Clinic.Web.Data;

public sealed class User : IdentityUser<Guid>, IAudited
{
    public required Role Role { get; set; }
    public required string DisplayName { get; set; }
    public string? JobTitle { get; set; }
    public string? Specialty { get; set; }

    /// <summary>Professional registration, such as a GMC or NMC number. Recorded, not checked against the register.</summary>
    public string? RegistrationNumber { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Someone has used this account, so its email address is theirs to change and nobody else's.</summary>
    public bool HasChosenPassword { get; set; }

    /// <summary>The administrator who made this account or last changed its role or email.</summary>
    public Guid? AccessSetBy { get; set; }

    /// <summary>SHA-256 of the latest link to choose a password. Earlier links do not work.</summary>
    public byte[]? LinkHash { get; set; }
    public DateTimeOffset? LinkSentAt { get; set; }
    public int CodeFailedCount { get; set; }
    public DateTimeOffset? CodeLockedUntil { get; set; }
    public List<StaffSite> Sites { get; } = [];
}
