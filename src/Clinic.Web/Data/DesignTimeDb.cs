using Clinic.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Clinic.Web.Data;

/// <summary>Lets `dotnet ef` build the model without starting the application or a database.</summary>
public sealed class DesignTimeDb : IDesignTimeDbContextFactory<ClinicDb>
{
    public ClinicDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ClinicDb>().UseNpgsql().Options, new CurrentUser(), TimeProvider.System);
}
