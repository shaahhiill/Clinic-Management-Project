using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Prescriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "medication",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    form = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    strength = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    allergy_groups = table.Column<string[]>(type: "text[]", nullable: false),
                    is_sample = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_medication", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "prescription",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    prescriber_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consultation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    repeats_allowed = table.Column<int>(type: "integer", nullable: false),
                    review_date = table.Column<DateOnly>(type: "date", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_prescription", x => x.id);
                    table.CheckConstraint("ck_prescription_repeats", "repeats_allowed = 0 OR review_date IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_prescription_asp_net_users_prescriber_id",
                        column: x => x.prescriber_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_prescription_consultations_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_prescription_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "prescription_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    prescription_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    medication_id = table.Column<Guid>(type: "uuid", nullable: false),
                    medicine = table.Column<string>(type: "character varying(230)", maxLength: 230, nullable: false),
                    dose = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    frequency = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    route = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    duration_days = table.Column<int>(type: "integer", nullable: true),
                    quantity = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    instructions = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_prescription_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_prescription_item_medication_medication_id",
                        column: x => x.medication_id,
                        principalTable: "medication",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_prescription_item_prescription_prescription_id",
                        column: x => x.prescription_id,
                        principalTable: "prescription",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "repeat_issue",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    prescription_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    issued_by = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_repeat_issue", x => x.id);
                    table.ForeignKey(
                        name: "fk_repeat_issue_prescription_prescription_id",
                        column: x => x.prescription_id,
                        principalTable: "prescription",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "allergy_override",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    allergy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    allergy = table.Column<string>(type: "character varying(330)", maxLength: 330, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allergy_override", x => x.id);
                    table.ForeignKey(
                        name: "fk_allergy_override_allergy_allergy_id",
                        column: x => x.allergy_id,
                        principalTable: "allergy",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allergy_override_prescription_item_item_id",
                        column: x => x.item_id,
                        principalTable: "prescription_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_allergy_override_allergy_id",
                table: "allergy_override",
                column: "allergy_id");

            migrationBuilder.CreateIndex(
                name: "ix_allergy_override_item_id",
                table: "allergy_override",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_medication_name_strength_form",
                table: "medication",
                columns: new[] { "name", "strength", "form" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_prescription_consultation_id",
                table: "prescription",
                column: "consultation_id");

            migrationBuilder.CreateIndex(
                name: "ix_prescription_patient_id_issued_at",
                table: "prescription",
                columns: new[] { "patient_id", "issued_at" });

            migrationBuilder.CreateIndex(
                name: "ix_prescription_prescriber_id",
                table: "prescription",
                column: "prescriber_id");

            migrationBuilder.CreateIndex(
                name: "ix_prescription_item_medication_id",
                table: "prescription_item",
                column: "medication_id");

            migrationBuilder.CreateIndex(
                name: "ix_prescription_item_prescription_id",
                table: "prescription_item",
                column: "prescription_id");

            migrationBuilder.CreateIndex(
                name: "ix_repeat_issue_prescription_id_number",
                table: "repeat_issue",
                columns: new[] { "prescription_id", "number" },
                unique: true);

            // Hand-written from here. What was issued cannot be changed. A wrong prescription is cancelled and replaced.
            migrationBuilder.Sql("""
                CREATE TRIGGER prescription_item_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON prescription_item
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER allergy_override_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON allergy_override
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER repeat_issue_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON repeat_issue
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                REVOKE UPDATE, DELETE ON prescription_item, allergy_override, repeat_issue FROM clinic_app;
                REVOKE DELETE ON prescription, medication FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "allergy_override");

            migrationBuilder.DropTable(
                name: "repeat_issue");

            migrationBuilder.DropTable(
                name: "prescription_item");

            migrationBuilder.DropTable(
                name: "medication");

            migrationBuilder.DropTable(
                name: "prescription");
        }
    }
}
