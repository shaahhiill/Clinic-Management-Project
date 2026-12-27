using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Stock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stock_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    medication_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reorder_at = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_item", x => x.id);
                    table.CheckConstraint("ck_stock_item_reorder", "reorder_at >= 0");
                    table.ForeignKey(
                        name: "fk_stock_item_medication_medication_id",
                        column: x => x.medication_id,
                        principalTable: "medication",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_item_site_site_id",
                        column: x => x.site_id,
                        principalTable: "site",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_batch",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_batch", x => x.id);
                    table.CheckConstraint("ck_stock_batch_quantity", "quantity >= 0");
                    table.ForeignKey(
                        name: "fk_stock_batch_stock_items_item_id",
                        column: x => x.item_id,
                        principalTable: "stock_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_movement",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    change = table.Column<int>(type: "integer", nullable: false),
                    balance = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    prescription_id = table.Column<Guid>(type: "uuid", nullable: true),
                    by = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movement", x => x.id);
                    table.CheckConstraint("ck_stock_movement_balance", "balance >= 0");
                    table.CheckConstraint("ck_stock_movement_direction", "type = 'Counted' OR (type = 'Received') = (change > 0) AND change <> 0");
                    table.CheckConstraint("ck_stock_movement_prescription", "prescription_id IS NULL OR type = 'Issued'");
                    table.ForeignKey(
                        name: "fk_stock_movement_asp_net_users_by",
                        column: x => x.by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movement_prescription_prescription_id",
                        column: x => x.prescription_id,
                        principalTable: "prescription",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movement_stock_batch_batch_id",
                        column: x => x.batch_id,
                        principalTable: "stock_batch",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_batch_item_id_number",
                table: "stock_batch",
                columns: new[] { "item_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_item_medication_id",
                table: "stock_item",
                column: "medication_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_item_site_id_medication_id",
                table: "stock_item",
                columns: new[] { "site_id", "medication_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_batch_id_at",
                table: "stock_movement",
                columns: new[] { "batch_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_by",
                table: "stock_movement",
                column: "by");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_prescription_id",
                table: "stock_movement",
                column: "prescription_id");

            // Hand-written from here. A quantity can change only together with a movement that explains it.
            migrationBuilder.Sql("""
                CREATE FUNCTION refuse_unexplained_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    batch uuid := CASE TG_TABLE_NAME WHEN 'stock_batch' THEN (to_jsonb(NEW) ->> 'id')::uuid ELSE (to_jsonb(NEW) ->> 'batch_id')::uuid END;
                BEGIN
                    IF (SELECT quantity FROM stock_batch WHERE id = batch) <> (SELECT coalesce(sum(change), 0) FROM stock_movement WHERE batch_id = batch) THEN
                        RAISE EXCEPTION 'The quantity of a batch must be the sum of its movements';
                    END IF;
                    RETURN NULL;
                END $$;
                -- Checked at the end of the transaction, because the two rows are saved one after the other.
                CREATE CONSTRAINT TRIGGER stock_batch_explained AFTER INSERT OR UPDATE ON stock_batch
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION refuse_unexplained_stock();
                CREATE CONSTRAINT TRIGGER stock_movement_explained AFTER INSERT ON stock_movement
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION refuse_unexplained_stock();
                CREATE TRIGGER stock_batch_locked BEFORE UPDATE ON stock_batch FOR EACH ROW EXECUTE FUNCTION refuse_change_except('quantity');
                CREATE TRIGGER stock_item_locked BEFORE UPDATE ON stock_item FOR EACH ROW EXECUTE FUNCTION refuse_change_except('reorder_at');
                CREATE TRIGGER stock_item_not_deleted BEFORE DELETE OR TRUNCATE ON stock_item FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER stock_batch_not_deleted BEFORE DELETE OR TRUNCATE ON stock_batch FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER stock_movement_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON stock_movement
                    FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();
                REVOKE UPDATE, DELETE ON stock_movement FROM clinic_app;
                REVOKE DELETE ON stock_item, stock_batch FROM clinic_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stock_movement");

            migrationBuilder.DropTable(
                name: "stock_batch");

            migrationBuilder.DropTable(
                name: "stock_item");
            migrationBuilder.Sql("DROP FUNCTION refuse_unexplained_stock();");
        }
    }
}
