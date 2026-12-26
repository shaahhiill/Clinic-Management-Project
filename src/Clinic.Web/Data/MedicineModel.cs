using Clinic.Domain.Medicines;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class MedicineModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Medication>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Form).HasMaxLength(60);
            e.Property(x => x.Strength).HasMaxLength(60);
            e.HasIndex(x => new { x.Name, x.Strength, x.Form }).IsUnique();
        });
        builder.Entity<Prescription>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_prescription_repeats", "repeats_allowed = 0 OR review_date IS NOT NULL"));
            e.HasIndex(x => new { x.PatientId, x.IssuedAt });
            e.Property(x => x.CancelReason).HasMaxLength(200);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.PrescriberId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consultation>().WithMany().HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<PrescriptionItem>(e =>
        {
            e.Property(x => x.Medicine).HasMaxLength(230);
            e.Property(x => x.Dose).HasMaxLength(100);
            e.Property(x => x.Frequency).HasMaxLength(100);
            e.Property(x => x.Route).HasMaxLength(40);
            e.Property(x => x.Quantity).HasMaxLength(60);
            e.Property(x => x.Instructions).HasMaxLength(300);
            e.HasOne<Prescription>().WithMany(x => x.Items).HasForeignKey(x => x.PrescriptionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Medication>().WithMany().HasForeignKey(x => x.MedicationId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<AllergyOverride>(e =>
        {
            e.Property(x => x.Allergy).HasMaxLength(330);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne<PrescriptionItem>().WithMany(x => x.Overrides).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Allergy>().WithMany().HasForeignKey(x => x.AllergyId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<RepeatIssue>(e =>
        {
            e.HasIndex(x => new { x.PrescriptionId, x.Number }).IsUnique();
            e.HasOne<Prescription>().WithMany(x => x.Repeats).HasForeignKey(x => x.PrescriptionId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
