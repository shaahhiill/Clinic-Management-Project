using Clinic.Domain.Organisation;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class OrganisationModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Settings>(e => e.Property(x => x.OrganisationName).HasMaxLength(60));
        builder.Entity<Site>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.HasIndex(x => x.Name).IsUnique();
        });
        builder.Entity<Room>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60);
            e.HasIndex(x => new { x.SiteId, x.Name }).IsUnique();
            e.HasOne<Site>().WithMany(x => x.Rooms).HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<StaffSite>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.SiteId }).IsUnique();
            e.HasOne<User>().WithMany(x => x.Sites).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
        });
        // Overlaps are refused by exclusion constraints, written by hand in the migration.
        builder.Entity<RotaShift>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_rota_shift_times", "\"start\" < \"end\""));
            e.HasIndex(x => new { x.SiteId, x.Date });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<StaffAbsence>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_staff_absence_dates", "\"from\" <= \"to\""));
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
