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
    public List<StaffSite> Sites { get; } = [];
}
