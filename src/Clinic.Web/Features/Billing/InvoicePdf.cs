using System.Globalization;
using Clinic.Domain;
using Clinic.Domain.Billing;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Clinic.Web.Features.Billing;

public static class InvoicePdf
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    private static string Day(DateOnly date) => date.ToString("d MMM yyyy", Uk);

    private static string Rate(decimal? percent) => percent is { } p ? $"{p.ToString("0.##", Uk)}%" : "Exempt";

    private static string Method(PaymentMethod method) => method is PaymentMethod.BankTransfer ? "bank transfer" : method.ToString().ToLowerInvariant();

    public static byte[] Create(Invoice invoice, Patient patient, Site site) => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(48);
        page.DefaultTextStyle(t => t.FontSize(10));

        page.Header().PaddingBottom(24).Column(header =>
        {
            header.Spacing(14);
            header.Item().Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text($"Invoice {invoice.Reference}").FontSize(18).SemiBold();
                    c.Item().Text($"Issued {Day(ClinicTime.Date(invoice.IssuedAt!.Value))}");
                    c.Item().Text($"Due {Day(invoice.DueDate!.Value)}");
                });
                row.RelativeItem().AlignRight().Column(c =>
                {
                    c.Item().AlignRight().Text(site.Name).SemiBold();
                    c.Item().AlignRight().Text(site.Address);
                    c.Item().AlignRight().Text(site.Phone);
                });
            });
            header.Item().Column(c =>
            {
                c.Item().Text($"{patient.FirstName} {patient.LastName}").SemiBold();
                if (patient.Address is { } address) c.Item().Text(address);
                c.Item().Text($"Clinic ID {patient.ClinicId}");
            });
        });

        page.Content().Column(content =>
        {
            content.Spacing(18);
            content.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.RelativeColumn(5);
                    c.RelativeColumn(1);
                    c.RelativeColumn(1.6f);
                    c.RelativeColumn(1.2f);
                    c.RelativeColumn(1.6f);
                });
                table.Header(h =>
                {
                    h.Cell().BorderBottom(1).PaddingVertical(4).Text("Service").SemiBold();
                    foreach (var title in (string[])["Quantity", "Price", "VAT", "Amount"]) h.Cell().BorderBottom(1).PaddingVertical(4).AlignRight().Text(title).SemiBold();
                });
                foreach (var line in invoice.Lines.OrderBy(l => l.Position))
                {
                    Cell().Text(line.Description);
                    Cell().AlignRight().Text($"{line.Quantity}");
                    Cell().AlignRight().Text(Money.Show(line.UnitPrice));
                    Cell().AlignRight().Text(Rate(line.VatPercent));
                    Cell().AlignRight().Text(Money.Show(line.Net));
                }

                IContainer Cell() => table.Cell().BorderBottom(0.5f).PaddingVertical(6);
            });

            content.Item().AlignRight().Width(230).Column(totals =>
            {
                totals.Spacing(4);
                void Row(string label, decimal amount, bool isStrong = false) => totals.Item().Row(row =>
                {
                    var (left, right) = (row.RelativeItem().Text(label), row.AutoItem().Text(Money.Show(amount)));
                    if (isStrong) (left, right) = (left.SemiBold(), right.SemiBold());
                });
                Row("Before VAT", invoice.Total - invoice.Vat);
                Row("VAT", invoice.Vat);
                Row("Total", invoice.Total, true);
                if (invoice.Credited > 0) Row("Credited", -invoice.Credited);
                if (invoice.Paid > 0) Row("Paid", -invoice.Paid);
                totals.Item().LineHorizontal(1);
                Row(invoice.Balance < 0 ? "To be refunded" : "To pay", Math.Abs(invoice.Balance), true);
            });

            if (invoice.Payments.Count + invoice.CreditNotes.Count > 0)
                content.Item().Column(changes =>
                {
                    changes.Spacing(3);
                    changes.Item().Text("Payments and credits").SemiBold();
                    foreach (var c in invoice.CreditNotes.OrderBy(c => c.Number))
                        changes.Item().Text($"{Day(ClinicTime.Date(c.At))}  Credit note {c.Reference}: {Money.Show(c.Amount)}, including {Money.Show(c.Vat)} VAT. {c.Reason}");
                    foreach (var p in invoice.Payments.OrderBy(p => p.RecordedAt))
                        changes.Item().Text($"{Day(p.Date)}  {(p.IsRefund ? "Refund" : "Payment")} by {Method(p.Method)}: {Money.Show(p.Amount)}");
                });
        });

        if (invoice.Balance > 0) page.Footer().Text($"Please quote {invoice.Reference} when you pay.");
    })).GeneratePdf();
}
