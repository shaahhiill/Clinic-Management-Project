using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Web.Data;

namespace Clinic.Web.Security;

public static class SiteAccess
{
    /// <summary>The sites whose operational information this person may see. Administrators see all of them.</summary>
    public static IQueryable<Site> SitesFor(this ClinicDb db, CurrentUser current) =>
        current.Role is Role.Admin
            ? db.Sites
            : db.Sites.Where(s => s.IsActive && db.StaffSites.Any(x => x.SiteId == s.Id && x.UserId == current.UserId));
}
