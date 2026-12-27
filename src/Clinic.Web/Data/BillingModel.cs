using Clinic.Domain.Billing;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Visits;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

internal static class BillingModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Service>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.VatPercent).HasPrecision(5, 2);
            e.HasIndex(x => x.Code).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_service_price", "price >= 0 AND vat_percent BETWEEN 0 AND 100"));
        });
        builder.Entity<Invoice>(e =>
        {
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.SiteId, x.IssuedAt });
            // One live charge for each visit. A fully credited invoice makes room for its replacement.
            e.HasIndex(x => x.AppointmentId).IsUnique().HasFilter("issued_at IS NULL OR credited < total");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_invoice_money", "paid >= 0 AND paid <= total AND credited >= 0 AND credited <= total AND vat >= 0 AND vat <= total");
                t.HasCheckConstraint("ck_invoice_issued", "(number IS NULL) = (issued_at IS NULL) AND (issued_at IS NOT NULL OR (paid = 0 AND credited = 0))");
            });
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.IssuedBy).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<InvoiceLine>(e =>
        {
            // Added through the invoice, with an ID already set. EF would otherwise take it for an existing row.
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Description).HasMaxLength(120);
            e.Property(x => x.VatPercent).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_invoice_line_quantity", "quantity > 0 AND unit_price >= 0"));
            // Only a draft can be deleted, and its lines go with it. A trigger protects issued invoices.
            e.HasOne<Invoice>().WithMany(x => x.Lines).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Service>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<Payment>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.ToTable(t => t.HasCheckConstraint("ck_payment_amount", "amount > 0 AND (reason IS NOT NULL) = is_refund"));
            e.HasOne<Invoice>().WithMany(x => x.Payments).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<CreditNote>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => x.Number).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_credit_note_amount", "amount > 0 AND vat >= 0 AND vat <= amount"));
            e.HasOne<Invoice>().WithMany(x => x.CreditNotes).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.IssuedBy).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<NoCharge>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => x.AppointmentId).IsUnique();
            e.HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.By).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
