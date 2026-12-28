using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class NameOfTheProduct : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Only where nobody has chosen a name of their own.
            migrationBuilder.Sql("UPDATE settings SET organisation_name = 'VitaLoom' WHERE organisation_name = 'Clinic';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE settings SET organisation_name = 'Clinic' WHERE organisation_name = 'VitaLoom';");
        }
    }
}
