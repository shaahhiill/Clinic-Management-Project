using Clinic.Domain;
using Clinic.Domain.Access;
using Microsoft.AspNetCore.Identity;

namespace Clinic.Web.Data;

public sealed class User : IdentityUser<Guid>, IAudited
{
    public required Role Role { get; set; }
    public required string DisplayName { get; set; }
    public bool IsActive { get; set; } = true;
}
