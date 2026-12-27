using Clinic.Domain.Medicines;
using Clinic.Domain.Organisation;
using Clinic.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class StockModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<StockItem>(e =>
        {
            e.Property(x => x.Unit).HasMaxLength(30);
            e.HasIndex(x => new { x.SiteId, x.MedicationId }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_stock_item_reorder", "reorder_at >= 0"));
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Medication>().WithMany().HasForeignKey(x => x.MedicationId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<StockBatch>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Number).HasMaxLength(40);
            e.HasIndex(x => new { x.ItemId, x.Number }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_stock_batch_quantity", "quantity >= 0"));
            e.HasOne<StockItem>().WithMany(x => x.Batches).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<StockMovement>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => new { x.BatchId, x.At });
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_stock_movement_balance", "balance >= 0");
                t.HasCheckConstraint("ck_stock_movement_direction", "type = 'Counted' OR (type = 'Received') = (change > 0) AND change <> 0");
                t.HasCheckConstraint("ck_stock_movement_prescription", "prescription_id IS NULL OR type = 'Issued'");
            });
            e.HasOne<StockBatch>().WithMany(x => x.Movements).HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Prescription>().WithMany().HasForeignKey(x => x.PrescriptionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.By).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
