using Clinic.Domain.Messages;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Domain.Visits;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class FollowUpModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Referral>(e =>
        {
            e.Property(x => x.Specialty).HasMaxLength(100);
            e.Property(x => x.Destination).HasMaxLength(200);
            e.Property(x => x.Letter).HasMaxLength(6000);
            e.HasIndex(x => new { x.SiteId, x.Status });
            e.HasIndex(x => new { x.PatientId, x.WrittenAt });
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<ReferralStep>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Note).HasMaxLength(1000);
            e.HasIndex(x => new { x.ReferralId, x.Number }).IsUnique();
            e.HasOne<Referral>().WithMany(x => x.Steps).HasForeignKey(x => x.ReferralId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.By).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<FollowUp>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(300);
            e.Property(x => x.Outcome).HasMaxLength(1000);
            e.HasIndex(x => new { x.SiteId, x.Status, x.DueOn });
            e.HasIndex(x => new { x.ResponsibleId, x.Status, x.DueOn });
            e.HasIndex(x => new { x.PatientId, x.DueOn });
            e.ToTable(t => t.HasCheckConstraint("ck_follow_up_closed", "(status = 'Open') = (outcome IS NULL) AND (outcome IS NULL) = (closed_at IS NULL)"));
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ResponsibleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ClosedBy).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<Message>(e =>
        {
            e.Property(x => x.Recipient).HasMaxLength(254);
            e.Property(x => x.Subject).HasMaxLength(100);
            e.Property(x => x.Body).HasMaxLength(1000);
            e.Property(x => x.Problem).HasMaxLength(200);
            e.HasIndex(x => new { x.SiteId, x.CreatedAt });
            e.HasIndex(x => new { x.PatientId, x.CreatedAt });
            e.HasIndex(x => x.NextAttemptAt).HasFilter("status = 'Queued'");
            // One reminder for each time an appointment is given, however often the job runs.
            e.HasIndex(x => new { x.AppointmentId, x.AppointmentStart }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_message_reminder", "(kind = 'AppointmentReminder') = (appointment_id IS NOT NULL) AND (appointment_id IS NULL) = (appointment_start IS NULL)"));
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
