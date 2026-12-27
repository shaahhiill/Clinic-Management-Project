using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Labs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "lab_order",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consultation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    priority = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ordered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lab_order", x => x.id);
                    table.ForeignKey(
                        name: "fk_lab_order_asp_net_users_reviewer_id",
                        column: x => x.reviewer_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lab_order_consultations_consultation_id",
                        column: x => x.consultation_id,
                        principalTable: "consultation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lab_order_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lab_order_sites_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lab_test",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    low = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    high = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    is_sample = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lab_test", x => x.id);
                    table.CheckConstraint("ck_lab_test_range", "(low IS NULL AND high IS NULL OR unit IS NOT NULL) AND (low IS NULL OR high IS NULL OR low < high)");
                });

            migrationBuilder.CreateTable(
                name: "lab_step",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    by = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lab_step", x => x.id);
                    table.ForeignKey(
                        name: "fk_lab_step_asp_net_users_by",
                        column: x => x.by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lab_step_lab_order_order_id",
                        column: x => x.order_id,
                        principalTable: "lab_order",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lab_order_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    test_id = table.Column<Guid>(type: "uuid", nullable: false),
                    test = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lab_order_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_lab_order_item_lab_order_order_id",
                        column: x => x.order_id,
                        principalTable: "lab_order",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lab_order_item_lab_tests_test_id",
                        column: x => x.test_id,
                        principalTable: "lab_test",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lab_result",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    value = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    low = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    high = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                    correction_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lab_result", x => x.id);
                    table.CheckConstraint("ck_lab_result_correction", "(number = 1) = (correction_reason IS NULL)");
                    table.CheckConstraint("ck_lab_result_value", "(value IS NULL) <> (text IS NULL)");
                    table.ForeignKey(
                        name: "fk_lab_result_asp_net_users_entered_by",
                        column: x => x.entered_by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lab_result_lab_order_item_item_id",
                        column: x => x.item_id,
                        principalTable: "lab_order_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_lab_order_consultation_id",
                table: "lab_order",
                column: "consultation_id");

            migrationBuilder.CreateIndex(
                name: "ix_lab_order_patient_id_ordered_at",
                table: "lab_order",
                columns: new[] { "patient_id", "ordered_at" });

            migrationBuilder.CreateIndex(
                name: "ix_lab_order_reviewer_id_status",
                table: "lab_order",
                columns: new[] { "reviewer_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_lab_order_site_id_status",
                table: "lab_order",
                columns: new[] { "site_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_lab_order_item_order_id_test_id",
                table: "lab_order_item",
                columns: new[] { "order_id", "test_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lab_order_item_test_id",
                table: "lab_order_item",
                column: "test_id");

            migrationBuilder.CreateIndex(
                name: "ix_lab_result_entered_by",
                table: "lab_result",
                column: "entered_by");

            migrationBuilder.CreateIndex(
                name: "ix_lab_result_item_id_number",
                table: "lab_result",
                columns: new[] { "item_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lab_step_by",
                table: "lab_step",
                column: "by");

            migrationBuilder.CreateIndex(
                name: "ix_lab_step_order_id_number",
                table: "lab_step",
                columns: new[] { "order_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lab_test_name",
                table: "lab_test",
                column: "name",
                unique: true);

            // Hand-written from here. A result or a step is never rewritten, whoever asks. An order can only move on.
            migrationBuilder.Sql("""
                CREATE FUNCTION refuse_lab_order_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF to_jsonb(NEW) - 'status' - 'updated_at' <> to_jsonb(OLD) - 'status' - 'updated_at' THEN
                        RAISE EXCEPTION 'A lab order cannot be changed, only moved on';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER lab_order_locked BEFORE UPDATE ON lab_order FOR EACH ROW EXECUTE FUNCTION refuse_lab_order_change();
                CREATE TRIGGER lab_order_not_deleted BEFORE DELETE OR TRUNCATE ON lab_order FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER lab_order_item_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON lab_order_item
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER lab_result_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON lab_result
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER lab_step_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON lab_step
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                REVOKE UPDATE, DELETE ON lab_order_item, lab_result, lab_step FROM clinic_app;
                REVOKE DELETE ON lab_order, lab_test FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lab_result");

            migrationBuilder.DropTable(
                name: "lab_step");

            migrationBuilder.DropTable(
                name: "lab_order_item");

            migrationBuilder.DropTable(
                name: "lab_order");

            migrationBuilder.DropTable(
                name: "lab_test");
            migrationBuilder.Sql("DROP FUNCTION refuse_lab_order_change();");
        }
    }
}
