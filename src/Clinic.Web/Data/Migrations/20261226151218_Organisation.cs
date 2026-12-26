using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Organisation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "email_index",
                table: "app_user");

            migrationBuilder.AddColumn<string>(
                name: "job_title",
                table: "app_user",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "registration_number",
                table: "app_user",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "specialty",
                table: "app_user",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_site", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "staff_absence",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_absence", x => x.id);
                    table.CheckConstraint("ck_staff_absence_dates", "\"from\" <= \"to\"");
                    table.ForeignKey(
                        name: "fk_staff_absence_asp_net_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "room",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_room", x => x.id);
                    table.ForeignKey(
                        name: "fk_room_sites_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "staff_site",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_site", x => x.id);
                    table.ForeignKey(
                        name: "fk_staff_site_asp_net_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_staff_site_site_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rota_shift",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    start = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rota_shift", x => x.id);
                    table.CheckConstraint("ck_rota_shift_times", "\"start\" < \"end\"");
                    table.ForeignKey(
                        name: "fk_rota_shift_asp_net_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rota_shift_room_room_id",
                        column: x => x.room_id,
                        principalTable: "room",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rota_shift_sites_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "email_index",
                table: "app_user",
                column: "normalized_email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_room_site_id_name",
                table: "room",
                columns: new[] { "site_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rota_shift_room_id",
                table: "rota_shift",
                column: "room_id");

            migrationBuilder.CreateIndex(
                name: "ix_rota_shift_site_id_date",
                table: "rota_shift",
                columns: new[] { "site_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_rota_shift_user_id",
                table: "rota_shift",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_site_name",
                table: "site",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_staff_absence_user_id",
                table: "staff_absence",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_staff_site_site_id",
                table: "staff_site",
                column: "site_id");

            migrationBuilder.CreateIndex(
                name: "ix_staff_site_user_id_site_id",
                table: "staff_site",
                columns: new[] { "user_id", "site_id" },
                unique: true);

            // Hand-written from here. The database refuses overlaps, even when two requests arrive together.
            migrationBuilder.Sql("""
                CREATE EXTENSION IF NOT EXISTS btree_gist;
                ALTER TABLE rota_shift ADD CONSTRAINT ex_rota_shift_person EXCLUDE USING gist
                    (user_id WITH =, tsrange("date" + "start", "date" + "end") WITH &&);
                ALTER TABLE staff_absence ADD CONSTRAINT ex_staff_absence_person EXCLUDE USING gist
                    (user_id WITH =, daterange("from", "to", '[]') WITH &&);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rota_shift");

            migrationBuilder.DropTable(
                name: "staff_absence");

            migrationBuilder.DropTable(
                name: "staff_site");

            migrationBuilder.DropTable(
                name: "room");

            migrationBuilder.DropTable(
                name: "site");

            migrationBuilder.DropIndex(
                name: "email_index",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "job_title",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "registration_number",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "specialty",
                table: "app_user");

            migrationBuilder.CreateIndex(
                name: "email_index",
                table: "app_user",
                column: "normalized_email");
        }
    }
}
