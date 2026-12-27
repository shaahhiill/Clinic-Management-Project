using Clinic.Domain.Labs;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class LabModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<LabTest>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.Low).HasPrecision(12, 4);
            e.Property(x => x.High).HasPrecision(12, 4);
            e.HasIndex(x => x.Name).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_lab_test_range", "(low IS NULL AND high IS NULL OR unit IS NOT NULL) AND (low IS NULL OR high IS NULL OR low < high)"));
        });
        builder.Entity<LabOrder>(e =>
        {
            e.HasIndex(x => new { x.SiteId, x.Status });
            e.HasIndex(x => new { x.PatientId, x.OrderedAt });
            e.HasIndex(x => new { x.ReviewerId, x.Status });
            e.Property(x => x.Reason).HasMaxLength(300);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consultation>().WithMany().HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<LabOrderItem>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Test).HasMaxLength(100);
            e.Ignore(x => x.Current);
            e.HasIndex(x => new { x.OrderId, x.TestId }).IsUnique();
            e.HasOne<LabOrder>().WithMany(x => x.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LabTest>().WithMany().HasForeignKey(x => x.TestId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<LabResult>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Value).HasPrecision(12, 4);
            e.Property(x => x.Low).HasPrecision(12, 4);
            e.Property(x => x.High).HasPrecision(12, 4);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.Text).HasMaxLength(500);
            e.Property(x => x.CorrectionReason).HasMaxLength(200);
            e.HasIndex(x => new { x.ItemId, x.Number }).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_lab_result_value", "(value IS NULL) <> (text IS NULL)");
                t.HasCheckConstraint("ck_lab_result_correction", "(number = 1) = (correction_reason IS NULL)");
            });
            e.HasOne<LabOrderItem>().WithMany(x => x.Results).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.EnteredBy).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<LabStep>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Note).HasMaxLength(1000);
            e.HasIndex(x => new { x.OrderId, x.Number }).IsUnique();
            e.HasOne<LabOrder>().WithMany(x => x.Steps).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.By).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
