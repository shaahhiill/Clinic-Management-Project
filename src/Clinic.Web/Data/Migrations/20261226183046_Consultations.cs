using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Consultations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "consultation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clinician_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consultation", x => x.id);
                    table.ForeignKey(
                        name: "fk_consultation_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consultation_asp_net_users_clinician_id",
                        column: x => x.clinician_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consultation_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vital_set",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    systolic = table.Column<int>(type: "integer", nullable: true),
                    diastolic = table.Column<int>(type: "integer", nullable: true),
                    pulse = table.Column<int>(type: "integer", nullable: true),
                    temperature = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    breathing_rate = table.Column<int>(type: "integer", nullable: true),
                    oxygen_saturation = table.Column<int>(type: "integer", nullable: true),
                    weight_kg = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: true),
                    height_cm = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    taken_by = table.Column<Guid>(type: "uuid", nullable: false),
                    taken_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    withdrawn_by = table.Column<Guid>(type: "uuid", nullable: true),
                    withdrawn_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vital_set", x => x.id);
                    table.ForeignKey(
                        name: "fk_vital_set_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vital_set_asp_net_users_taken_by",
                        column: x => x.taken_by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vital_set_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "clinical_note",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    consultation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    history = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    examination = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    assessment = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    plan = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    advice = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    signed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clinical_note", x => x.id);
                    table.ForeignKey(
                        name: "fk_clinical_note_asp_net_users_author_id",
                        column: x => x.author_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_clinical_note_consultations_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_clinical_note_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "diagnosis",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    consultation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    certainty = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_diagnosis", x => x.id);
                    table.ForeignKey(
                        name: "fk_diagnosis_consultation_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_diagnosis_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "note_amendment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    note_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_note_amendment", x => x.id);
                    table.ForeignKey(
                        name: "fk_note_amendment_asp_net_users_author_id",
                        column: x => x.author_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_note_amendment_clinical_note_note_id",
                        column: x => x.note_id,
                        principalTable: "clinical_note",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_clinical_note_author_id",
                table: "clinical_note",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_clinical_note_consultation_id_author_id",
                table: "clinical_note",
                columns: new[] { "consultation_id", "author_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clinical_note_patient_id",
                table: "clinical_note",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "ix_consultation_appointment_id",
                table: "consultation",
                column: "appointment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_consultation_clinician_id",
                table: "consultation",
                column: "clinician_id");

            migrationBuilder.CreateIndex(
                name: "ix_consultation_patient_id",
                table: "consultation",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "ix_diagnosis_consultation_id",
                table: "diagnosis",
                column: "consultation_id");

            migrationBuilder.CreateIndex(
                name: "ix_diagnosis_patient_id",
                table: "diagnosis",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "ix_note_amendment_author_id",
                table: "note_amendment",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_note_amendment_note_id",
                table: "note_amendment",
                column: "note_id");

            migrationBuilder.CreateIndex(
                name: "ix_vital_set_appointment_id",
                table: "vital_set",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "ix_vital_set_patient_id_taken_at",
                table: "vital_set",
                columns: new[] { "patient_id", "taken_at" });

            migrationBuilder.CreateIndex(
                name: "ix_vital_set_taken_by",
                table: "vital_set",
                column: "taken_by");

            // Hand-written from here. A signed note, its diagnoses and its amendments cannot change, whoever asks.
            migrationBuilder.Sql("""
                CREATE FUNCTION refuse_change_when_signed() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.signed_at IS NOT NULL THEN
                        RAISE EXCEPTION 'A signed note cannot be changed';
                    END IF;
                    RETURN CASE TG_OP WHEN 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                CREATE TRIGGER clinical_note_locked BEFORE UPDATE OR DELETE ON clinical_note
                    FOR EACH ROW EXECUTE FUNCTION refuse_change_when_signed();

                CREATE FUNCTION refuse_diagnosis_when_signed() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE visit uuid := CASE TG_OP WHEN 'INSERT' THEN NEW.consultation_id ELSE OLD.consultation_id END;
                BEGIN
                    IF EXISTS (SELECT 1 FROM clinical_note WHERE consultation_id = visit AND type = 'Medical' AND signed_at IS NOT NULL) THEN
                        RAISE EXCEPTION 'The diagnoses of a signed note cannot be changed';
                    END IF;
                    RETURN CASE TG_OP WHEN 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                CREATE TRIGGER diagnosis_locked BEFORE INSERT OR UPDATE OR DELETE ON diagnosis
                    FOR EACH ROW EXECUTE FUNCTION refuse_diagnosis_when_signed();

                CREATE TRIGGER note_amendment_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON note_amendment
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                REVOKE UPDATE, DELETE ON note_amendment FROM clinic_app;
                REVOKE DELETE ON consultation, clinical_note, vital_set FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "diagnosis");

            migrationBuilder.DropTable(
                name: "note_amendment");

            migrationBuilder.DropTable(
                name: "vital_set");

            migrationBuilder.DropTable(
                name: "clinical_note");

            migrationBuilder.DropTable(
                name: "consultation");
        }
    }
}
