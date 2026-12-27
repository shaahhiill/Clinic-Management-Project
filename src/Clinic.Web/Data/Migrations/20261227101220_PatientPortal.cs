using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class PatientPortal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "patient_account",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identity_check = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    invited_by = table.Column<Guid>(type: "uuid", nullable: false),
                    invited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_patient_account", x => x.id);
                    table.ForeignKey(
                        name: "fk_patient_account_asp_net_users_invited_by",
                        column: x => x.invited_by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_patient_account_asp_net_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_patient_account_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_patient_account_invited_by",
                table: "patient_account",
                column: "invited_by");

            migrationBuilder.CreateIndex(
                name: "ix_patient_account_patient_id",
                table: "patient_account",
                column: "patient_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_patient_account_user_id",
                table: "patient_account",
                column: "user_id",
                unique: true,
                filter: "ended_at IS NULL");

            // Hand-written from here. The second lock on patients' records: the first is the application, and this one does not trust it.
            migrationBuilder.Sql("""
                -- Whose record this session may read. The application says which session is asking, and never which patient.
                CREATE FUNCTION portal_patient() RETURNS uuid LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, public AS $$
                    SELECT a.patient_id FROM public.user_session s
                    JOIN public.app_user u ON u.id = s.user_id AND u.is_active AND u.role = 'Patient'
                    JOIN public.patient_account a ON a.user_id = u.id AND a.ended_at IS NULL
                    WHERE s.id = nullif(current_setting('clinic.session', true), '')::uuid AND s.stage = 'Active' AND s.revoked_at IS NULL
                $$;
                REVOKE ALL ON FUNCTION portal_patient() FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION portal_patient() TO clinic_portal;

                -- Rows. Staff go through the rules in Records.cs. Patients get only what these say.
                DO $$
                DECLARE t text;
                BEGIN
                    FOREACH t IN ARRAY ARRAY['patient', 'allergy', 'appointment', 'prescription', 'prescription_item', 'repeat_issue', 'lab_order', 'lab_order_item', 'lab_result', 'lab_step', 'invoice', 'invoice_line', 'app_user'] LOOP
                        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
                        EXECUTE format('CREATE POLICY staff ON %I TO clinic_app USING (true) WITH CHECK (true)', t);
                    END LOOP;
                END $$;
                CREATE POLICY own ON patient FOR SELECT TO clinic_portal USING (id = (SELECT portal_patient()));
                CREATE POLICY own ON allergy FOR SELECT TO clinic_portal USING (patient_id = (SELECT portal_patient()) AND ended_at IS NULL);
                CREATE POLICY own ON appointment FOR SELECT TO clinic_portal USING (patient_id = (SELECT portal_patient()));
                CREATE POLICY own ON prescription FOR SELECT TO clinic_portal USING (patient_id = (SELECT portal_patient()) AND cancelled_at IS NULL);
                CREATE POLICY own ON prescription_item FOR SELECT TO clinic_portal
                    USING (patient_id = (SELECT portal_patient()) AND EXISTS (SELECT 1 FROM prescription p WHERE p.id = prescription_id));
                CREATE POLICY own ON repeat_issue FOR SELECT TO clinic_portal USING (patient_id = (SELECT portal_patient()));
                -- Results only after a doctor has released them. A correction hides them until they are released again.
                CREATE POLICY own ON lab_order FOR SELECT TO clinic_portal USING (patient_id = (SELECT portal_patient()) AND status = 'Released');
                CREATE POLICY own ON lab_order_item FOR SELECT TO clinic_portal
                    USING (patient_id = (SELECT portal_patient()) AND EXISTS (SELECT 1 FROM lab_order o WHERE o.id = order_id));
                CREATE POLICY own ON lab_result FOR SELECT TO clinic_portal
                    USING (patient_id = (SELECT portal_patient()) AND EXISTS (SELECT 1 FROM lab_order_item i WHERE i.id = item_id));
                -- The message for the patient, and not the doctor's comment for staff.
                CREATE POLICY own ON lab_step FOR SELECT TO clinic_portal
                    USING (patient_id = (SELECT portal_patient()) AND status = 'Released' AND EXISTS (SELECT 1 FROM lab_order o WHERE o.id = order_id));
                CREATE POLICY own ON invoice FOR SELECT TO clinic_portal USING (patient_id = (SELECT portal_patient()) AND issued_at IS NOT NULL);
                CREATE POLICY own ON invoice_line FOR SELECT TO clinic_portal USING (EXISTS (SELECT 1 FROM invoice i WHERE i.id = invoice_id));
                CREATE POLICY staff_names ON app_user FOR SELECT TO clinic_portal USING (role <> 'Patient');

                -- Columns. Anything not named here cannot be read at all, and nothing can be written. New tables start with no access.
                GRANT SELECT (id, first_name, last_name, date_of_birth, clinic_number, nhs_number, phone, email, address, allergy_status) ON patient TO clinic_portal;
                GRANT SELECT (id, patient_id, substance, reaction, severity) ON allergy TO clinic_portal;
                GRANT SELECT (id, patient_id, clinician_id, site_id, "start", "end", type, status) ON appointment TO clinic_portal;
                GRANT SELECT (id, patient_id, status, ordered_at) ON lab_order TO clinic_portal;
                GRANT SELECT (id, order_id, patient_id, test_id, test) ON lab_order_item TO clinic_portal;
                GRANT SELECT (order_id, patient_id, number, status, by, at, note) ON lab_step TO clinic_portal;
                GRANT SELECT ON prescription, prescription_item, repeat_issue, lab_result, invoice, invoice_line TO clinic_portal;
                GRANT SELECT (id, display_name) ON app_user TO clinic_portal;
                GRANT SELECT (id, name, address, phone) ON site TO clinic_portal;
                GRANT SELECT (id, is_sample) ON medication, lab_test TO clinic_portal;

                CREATE FUNCTION refuse_reopened_account() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.ended_at IS NOT NULL OR to_jsonb(NEW) - 'ended_at' - 'ended_by' <> to_jsonb(OLD) - 'ended_at' - 'ended_by' THEN
                        RAISE EXCEPTION 'A patient account can only be closed';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER patient_account_locked BEFORE UPDATE ON patient_account FOR EACH ROW EXECUTE FUNCTION refuse_reopened_account();
                CREATE TRIGGER patient_account_not_deleted BEFORE DELETE OR TRUNCATE ON patient_account FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                REVOKE DELETE ON patient_account FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE t text;
                BEGIN
                    FOREACH t IN ARRAY ARRAY['patient', 'allergy', 'appointment', 'prescription', 'prescription_item', 'repeat_issue', 'lab_order', 'lab_order_item', 'lab_result', 'lab_step', 'invoice', 'invoice_line', 'app_user'] LOOP
                        EXECUTE format('DROP POLICY staff ON %I', t);
                        EXECUTE format('DROP POLICY %I ON %I', CASE t WHEN 'app_user' THEN 'staff_names' ELSE 'own' END, t);
                        EXECUTE format('ALTER TABLE %I DISABLE ROW LEVEL SECURITY', t);
                    END LOOP;
                END $$;
                DROP FUNCTION portal_patient();
                REVOKE ALL ON ALL TABLES IN SCHEMA public FROM clinic_portal;
                """);
            migrationBuilder.DropTable(
                name: "patient_account");
            migrationBuilder.Sql("DROP FUNCTION refuse_reopened_account();");
        }
    }
}
