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
        builder.Entity<Consultation>(e =>
        {
            e.HasIndex(x => x.AppointmentId).IsUnique();
            e.HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ClinicianId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<ClinicalNote>(e =>
        {
            // One note per person per visit.
            e.HasIndex(x => new { x.ConsultationId, x.AuthorId }).IsUnique();
            foreach (var section in (string[])["History", "Examination", "Assessment", "Plan", "Advice"]) e.Property(section).HasMaxLength(ClinicalNote.MaxSection);
            e.HasOne<Consultation>().WithMany(x => x.Notes).HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<NoteAmendment>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(4000);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasOne<ClinicalNote>().WithMany(x => x.Amendments).HasForeignKey(x => x.NoteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<Diagnosis>(e =>
        {
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.Code).HasMaxLength(30);
            e.HasOne<Consultation>().WithMany(x => x.Diagnoses).HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<VitalSet>(e =>
        {
            e.HasIndex(x => new { x.PatientId, x.TakenAt });
            e.Property(x => x.Temperature).HasPrecision(4, 1);
            e.Property(x => x.WeightKg).HasPrecision(5, 1);
            e.Property(x => x.HeightCm).HasPrecision(4, 1);
            e.Property(x => x.WithdrawnReason).HasMaxLength(200);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.TakenBy).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
