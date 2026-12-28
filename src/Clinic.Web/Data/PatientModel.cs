using Clinic.Domain.Access;
using Clinic.Domain.Patients;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class PatientModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Patient>(e =>
        {
            e.Property(x => x.ClinicNumber).UseIdentityAlwaysColumn().HasIdentityOptions(startValue: 1001);
            e.HasIndex(x => x.ClinicNumber).IsUnique();
            e.HasIndex(x => x.NhsNumber).IsUnique();
            e.HasIndex(x => x.DateOfBirth);
            e.Property(x => x.NhsNumber).HasMaxLength(10).IsFixedLength();
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.NextOfKinName).HasMaxLength(200);
            e.Property(x => x.NextOfKinPhone).HasMaxLength(30);
        });
        builder.Entity<Allergy>(e =>
        {
            e.Property(x => x.Substance).HasMaxLength(100);
            e.Property(x => x.Reaction).HasMaxLength(200);
            e.Property(x => x.EndReason).HasMaxLength(200);
            e.HasOne<Patient>().WithMany(x => x.Allergies).HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<MedicalHistoryEntry>(e =>
        {
            e.Property(x => x.Condition).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedBy).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<HistoryRevision>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasOne<MedicalHistoryEntry>().WithMany(x => x.Revisions).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.By).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<PatientDocument>(e => e.Property(x => x.FileName).HasMaxLength(200));
        builder.Entity<CareAssignment>(e =>
        {
            e.HasIndex(x => x.DoctorId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DoctorId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<PatientAccount>(e =>
        {
            // One open account for a patient, and one open patient for a login.
            e.HasIndex(x => x.PatientId).IsUnique().HasFilter("ended_at IS NULL");
            e.HasIndex(x => x.UserId).IsUnique().HasFilter("ended_at IS NULL");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.InvitedBy).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<EmergencyAccess>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.ExpiresAt });
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        BelongsToPatient<MedicalHistoryEntry>();
        BelongsToPatient<HistoryRevision>();
        BelongsToPatient<PatientDocument>();
        BelongsToPatient<CareAssignment>();
        BelongsToPatient<EmergencyAccess>();
        BelongsToPatient<PatientAccount>();

        void BelongsToPatient<T>() where T : class => builder.Entity<T>()
            .HasOne<Patient>().WithMany().HasForeignKey("PatientId").OnDelete(DeleteBehavior.Restrict);
    }
}
