using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class VisitModel
{
    public static void Configure(ModelBuilder builder)
    {
        // Overlaps are refused by exclusion constraints, written by hand in the migration.
        builder.Entity<Appointment>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_appointment_times", "\"start\" < \"end\""));
            e.HasIndex(x => new { x.SiteId, x.Start });
            e.HasIndex(x => new { x.PatientId, x.Start });
            e.HasIndex(x => new { x.ClinicianId, x.Start });
            e.Property(x => x.Reason).HasMaxLength(200);
            e.Property(x => x.OutsideRotaReason).HasMaxLength(200);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ClinicianId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<AppointmentStatusChange>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasOne<Appointment>().WithMany(x => x.Changes).HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.By).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
