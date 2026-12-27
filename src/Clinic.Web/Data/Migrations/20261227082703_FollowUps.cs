using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class FollowUps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "allows_email",
                table: "patient",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "follow_up",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    responsible_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    outcome = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_follow_up", x => x.id);
                    table.CheckConstraint("ck_follow_up_closed", "(status = 'Open') = (outcome IS NULL) AND (outcome IS NULL) = (closed_at IS NULL)");
                    table.ForeignKey(
                        name: "fk_follow_up_asp_net_users_closed_by",
                        column: x => x.closed_by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_follow_up_asp_net_users_created_by",
                        column: x => x.created_by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_follow_up_asp_net_users_responsible_id",
                        column: x => x.responsible_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_follow_up_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_follow_up_site_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "message",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    recipient = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    subject = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    body = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    appointment_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    problem = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_message", x => x.id);
                    table.CheckConstraint("ck_message_reminder", "(kind = 'AppointmentReminder') = (appointment_id IS NOT NULL) AND (appointment_id IS NULL) = (appointment_start IS NULL)");
                    table.ForeignKey(
                        name: "fk_message_appointments_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_message_asp_net_users_created_by",
                        column: x => x.created_by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_message_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_message_sites_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "referral",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    specialty = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    destination = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    urgency = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    letter = table.Column<string>(type: "character varying(6000)", maxLength: 6000, nullable: false),
                    written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    appointment_on = table.Column<DateOnly>(type: "date", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_referral", x => x.id);
                    table.ForeignKey(
                        name: "fk_referral_asp_net_users_author_id",
                        column: x => x.author_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_referral_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_referral_site_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "referral_step",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    referral_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    by = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    appointment_on = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_referral_step", x => x.id);
                    table.ForeignKey(
                        name: "fk_referral_step_asp_net_users_by",
                        column: x => x.by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_referral_step_referral_referral_id",
                        column: x => x.referral_id,
                        principalTable: "referral",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_follow_up_closed_by",
                table: "follow_up",
                column: "closed_by");

            migrationBuilder.CreateIndex(
                name: "ix_follow_up_created_by",
                table: "follow_up",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_follow_up_patient_id_due_on",
                table: "follow_up",
                columns: new[] { "patient_id", "due_on" });

            migrationBuilder.CreateIndex(
                name: "ix_follow_up_responsible_id_status_due_on",
                table: "follow_up",
                columns: new[] { "responsible_id", "status", "due_on" });

            migrationBuilder.CreateIndex(
                name: "ix_follow_up_site_id_status_due_on",
                table: "follow_up",
                columns: new[] { "site_id", "status", "due_on" });

            migrationBuilder.CreateIndex(
                name: "ix_message_appointment_id_appointment_start",
                table: "message",
                columns: new[] { "appointment_id", "appointment_start" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_message_created_by",
                table: "message",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_message_next_attempt_at",
                table: "message",
                column: "next_attempt_at",
                filter: "status = 'Queued'");

            migrationBuilder.CreateIndex(
                name: "ix_message_patient_id_created_at",
                table: "message",
                columns: new[] { "patient_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_message_site_id_created_at",
                table: "message",
                columns: new[] { "site_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_referral_author_id",
                table: "referral",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_referral_patient_id_written_at",
                table: "referral",
                columns: new[] { "patient_id", "written_at" });

            migrationBuilder.CreateIndex(
                name: "ix_referral_site_id_status",
                table: "referral",
                columns: new[] { "site_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_referral_step_by",
                table: "referral_step",
                column: "by");

            migrationBuilder.CreateIndex(
                name: "ix_referral_step_referral_id_number",
                table: "referral_step",
                columns: new[] { "referral_id", "number" },
                unique: true);

            // Hand-written from here. A letter, a step and the words of a message are never rewritten, whoever asks.
            migrationBuilder.Sql("""
                -- Refuses an update unless only the named columns change.
                CREATE FUNCTION refuse_change_except() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF to_jsonb(NEW) - TG_ARGV <> to_jsonb(OLD) - TG_ARGV THEN
                        RAISE EXCEPTION 'This part of % cannot be changed', TG_TABLE_NAME;
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER referral_locked BEFORE UPDATE ON referral
                    FOR EACH ROW EXECUTE FUNCTION refuse_change_except('status', 'appointment_on', 'updated_at');
                CREATE TRIGGER message_locked BEFORE UPDATE ON message
                    FOR EACH ROW EXECUTE FUNCTION refuse_change_except('status', 'attempts', 'next_attempt_at', 'finished_at', 'problem');
                CREATE TRIGGER follow_up_locked BEFORE UPDATE ON follow_up
                    FOR EACH ROW EXECUTE FUNCTION refuse_change_except('due_on', 'responsible_id', 'status', 'outcome', 'closed_by', 'closed_at');
                CREATE TRIGGER referral_not_deleted BEFORE DELETE OR TRUNCATE ON referral FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER message_not_deleted BEFORE DELETE OR TRUNCATE ON message FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER follow_up_not_deleted BEFORE DELETE OR TRUNCATE ON follow_up FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER referral_step_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON referral_step
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                REVOKE UPDATE, DELETE ON referral_step FROM clinic_app;
                REVOKE DELETE ON referral, follow_up, message FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "follow_up");

            migrationBuilder.DropTable(
                name: "message");

            migrationBuilder.DropTable(
                name: "referral_step");

            migrationBuilder.DropTable(
                name: "referral");

            migrationBuilder.DropColumn(
                name: "allows_email",
                table: "patient");
            migrationBuilder.Sql("DROP FUNCTION refuse_change_except();");
        }
    }
}
