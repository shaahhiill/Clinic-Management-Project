using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Settings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organisation_name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    booking_days_before = table.Column<int>(type: "integer", nullable: false),
                    booking_days_after = table.Column<int>(type: "integer", nullable: false),
                    emergency_hours = table.Column<int>(type: "integer", nullable: false),
                    follow_up_days_ahead = table.Column<int>(type: "integer", nullable: false),
                    invoice_days_to_pay = table.Column<int>(type: "integer", nullable: false),
                    stock_expiring_days = table.Column<int>(type: "integer", nullable: false),
                    reminder_hours_before = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settings", x => x.id);
                });

            // Hand-written from here. There is always exactly one row, with the values that were fixed in the code until now.
            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX ix_settings_only_one ON settings ((true));
                INSERT INTO settings (id, organisation_name, booking_days_before, booking_days_after, emergency_hours, follow_up_days_ahead, invoice_days_to_pay, stock_expiring_days, reminder_hours_before)
                VALUES (gen_random_uuid(), 'Clinic', 7, 30, 4, 7, 30, 60, 48);
                ALTER TABLE settings ADD CONSTRAINT ck_settings_limits CHECK (
                    booking_days_before BETWEEN 0 AND 14 AND booking_days_after BETWEEN 1 AND 90 AND emergency_hours BETWEEN 1 AND 12 AND follow_up_days_ahead BETWEEN 1 AND 30
                    AND invoice_days_to_pay BETWEEN 0 AND 90 AND stock_expiring_days BETWEEN 7 AND 180 AND reminder_hours_before BETWEEN 4 AND 168);
                REVOKE INSERT, DELETE ON settings FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "settings");
        }
    }
}
