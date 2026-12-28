using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SecurityAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "vital_set",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "confirmed_at",
                table: "user_session",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "failed_checks",
                table: "user_session",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "security_stamp",
                table: "user_session",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "prescription",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<Guid>(
                name: "email_set_by",
                table: "patient",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at",
                table: "medical_history_entry",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "updated_by",
                table: "medical_history_entry",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "keeps_record_open",
                table: "lab_step",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "emergency_access",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<bool>(
                name: "keeps_record_open",
                table: "clinical_note",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<Guid>(
                name: "subject_user_id",
                table: "audit_event",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "slot_set_by",
                table: "appointment",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "access_set_by",
                table: "app_user",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "code_failed_count",
                table: "app_user",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "code_locked_until",
                table: "app_user",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "has_chosen_password",
                table: "app_user",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "link_hash",
                table: "app_user",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "link_sent_at",
                table: "app_user",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "allergy",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "history_revision",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    by = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_history_revision", x => x.id);
                    table.ForeignKey(
                        name: "fk_history_revision_asp_net_users_by",
                        column: x => x.by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_history_revision_medical_history_entry_id",
                        column: x => x.entry_id,
                        principalTable: "medical_history_entry",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_history_revision_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "known_device",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_known_device", x => x.id);
                    table.ForeignKey(
                        name: "fk_known_device_asp_net_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_medical_history_entry_updated_by",
                table: "medical_history_entry",
                column: "updated_by");

            migrationBuilder.CreateIndex(
                name: "ix_history_revision_by",
                table: "history_revision",
                column: "by");

            migrationBuilder.CreateIndex(
                name: "ix_history_revision_entry_id",
                table: "history_revision",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "ix_history_revision_patient_id",
                table: "history_revision",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "ix_known_device_user_id_token_hash",
                table: "known_device",
                columns: new[] { "user_id", "token_hash" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_medical_history_entry_asp_net_users_updated_by",
                table: "medical_history_entry",
                column: "updated_by",
                principalTable: "app_user",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                -- Everyone who has a password has used their account. Sessions from before have no stamp, so they end now.
                UPDATE app_user SET has_chosen_password = password_hash IS NOT NULL;

                CREATE TRIGGER history_revision_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON history_revision
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                REVOKE UPDATE, DELETE ON history_revision FROM clinic_app;
                REVOKE DELETE ON known_device FROM clinic_app;

                -- Both wait for the same row. So a note cannot be signed while its diagnoses are being changed, or the other way round.
                CREATE OR REPLACE FUNCTION refuse_diagnosis_when_signed() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE visit uuid := CASE TG_OP WHEN 'INSERT' THEN NEW.consultation_id ELSE OLD.consultation_id END;
                BEGIN
                    PERFORM 1 FROM consultation WHERE id = visit FOR UPDATE;
                    IF EXISTS (SELECT 1 FROM clinical_note WHERE consultation_id = visit AND type = 'Medical' AND signed_at IS NOT NULL) THEN
                        RAISE EXCEPTION 'The diagnoses of a signed note cannot be changed';
                    END IF;
                    RETURN CASE TG_OP WHEN 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                CREATE FUNCTION lock_visit_when_signing() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    PERFORM 1 FROM consultation WHERE id = NEW.consultation_id FOR UPDATE;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER clinical_note_signing BEFORE UPDATE ON clinical_note
                    FOR EACH ROW WHEN (OLD.signed_at IS NULL AND NEW.signed_at IS NOT NULL) EXECUTE FUNCTION lock_visit_when_signing();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER clinical_note_signing ON clinical_note;
                DROP FUNCTION lock_visit_when_signing();
                CREATE OR REPLACE FUNCTION refuse_diagnosis_when_signed() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE visit uuid := CASE TG_OP WHEN 'INSERT' THEN NEW.consultation_id ELSE OLD.consultation_id END;
                BEGIN
                    IF EXISTS (SELECT 1 FROM clinical_note WHERE consultation_id = visit AND type = 'Medical' AND signed_at IS NOT NULL) THEN
                        RAISE EXCEPTION 'The diagnoses of a signed note cannot be changed';
                    END IF;
                    RETURN CASE TG_OP WHEN 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_medical_history_entry_asp_net_users_updated_by",
                table: "medical_history_entry");

            migrationBuilder.DropTable(
                name: "history_revision");

            migrationBuilder.DropTable(
                name: "known_device");

            migrationBuilder.DropIndex(
                name: "ix_medical_history_entry_updated_by",
                table: "medical_history_entry");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "vital_set");

            migrationBuilder.DropColumn(
                name: "confirmed_at",
                table: "user_session");

            migrationBuilder.DropColumn(
                name: "failed_checks",
                table: "user_session");

            migrationBuilder.DropColumn(
                name: "security_stamp",
                table: "user_session");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "prescription");

            migrationBuilder.DropColumn(
                name: "email_set_by",
                table: "patient");

            migrationBuilder.DropColumn(
                name: "updated_at",
                table: "medical_history_entry");

            migrationBuilder.DropColumn(
                name: "updated_by",
                table: "medical_history_entry");

            migrationBuilder.DropColumn(
                name: "keeps_record_open",
                table: "lab_step");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "emergency_access");

            migrationBuilder.DropColumn(
                name: "keeps_record_open",
                table: "clinical_note");

            migrationBuilder.DropColumn(
                name: "subject_user_id",
                table: "audit_event");

            migrationBuilder.DropColumn(
                name: "slot_set_by",
                table: "appointment");

            migrationBuilder.DropColumn(
                name: "access_set_by",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "code_failed_count",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "code_locked_until",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "has_chosen_password",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "link_hash",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "link_sent_at",
                table: "app_user");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "allergy");
        }
    }
}
