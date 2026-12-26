using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Appointments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "appointment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clinician_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    outside_rota_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    arrived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointment", x => x.id);
                    table.CheckConstraint("ck_appointment_times", "\"start\" < \"end\"");
                    table.ForeignKey(
                        name: "fk_appointment_asp_net_users_clinician_id",
                        column: x => x.clinician_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointment_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointment_room_room_id",
                        column: x => x.room_id,
                        principalTable: "room",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointment_site_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "appointment_status_change",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    to = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    by = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointment_status_change", x => x.id);
                    table.ForeignKey(
                        name: "fk_appointment_status_change_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointment_status_change_asp_net_users_by",
                        column: x => x.by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_clinician_id_start",
                table: "appointment",
                columns: new[] { "clinician_id", "start" });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_patient_id_start",
                table: "appointment",
                columns: new[] { "patient_id", "start" });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_room_id",
                table: "appointment",
                column: "room_id");

            migrationBuilder.CreateIndex(
                name: "ix_appointment_site_id_start",
                table: "appointment",
                columns: new[] { "site_id", "start" });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_status_change_appointment_id",
                table: "appointment_status_change",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "ix_appointment_status_change_by",
                table: "appointment_status_change",
                column: "by");

            // Hand-written from here. The database refuses double bookings, even when two requests arrive together.
            migrationBuilder.Sql("""
                ALTER TABLE appointment ADD CONSTRAINT ex_appointment_clinician EXCLUDE USING gist
                    (clinician_id WITH =, tstzrange("start", "end") WITH &&)
                    WHERE (status IN ('Scheduled', 'Arrived', 'InConsultation'));
                ALTER TABLE appointment ADD CONSTRAINT ex_appointment_room EXCLUDE USING gist
                    (room_id WITH =, tstzrange("start", "end") WITH &&)
                    WHERE (status IN ('Scheduled', 'Arrived', 'InConsultation'));
                REVOKE DELETE ON appointment FROM clinic_app;
                REVOKE UPDATE, DELETE ON appointment_status_change FROM clinic_app;
                CREATE TRIGGER appointment_status_change_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON appointment_status_change
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "appointment_status_change");

            migrationBuilder.DropTable(
                name: "appointment");
        }
    }
}
