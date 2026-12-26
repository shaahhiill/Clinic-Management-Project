using System.Globalization;
using Clinic.Domain;
using Clinic.Domain.Medicines;
using Clinic.Domain.Patients;
using Clinic.Web.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Clinic.Web.Features.Medicines;

public static class PrescriptionPdf
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    private static readonly string[] Columns = ["Medicine", "How to take it", "Quantity"];

    private static string Day(DateOnly date) => date.ToString("d MMM yyyy", Uk);

    public static byte[] Create(Prescription prescription, Patient patient, User prescriber, bool isSample) => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A5.Landscape());
        page.Margin(28);
        page.DefaultTextStyle(t => t.FontSize(9.5f));

        page.Header().Column(header =>
        {
            header.Spacing(4);
            header.Item().Row(row =>
            {
                row.RelativeItem().Text("Prescription").FontSize(16).SemiBold();
                row.AutoItem().Text($"Issued {Day(ClinicTime.Date(prescription.IssuedAt))}");
            });
            if (prescription.CancelledAt is not null)
                header.Item().Border(1.5f).Padding(4).AlignCenter().Text($"CANCELLED: {prescription.CancelReason}").Bold();
            if (isSample)
                header.Item().Border(1).Padding(3).AlignCenter().Text("Sample data, not for clinical use. The medicines named here do not exist.").SemiBold();
            header.Item().Text(t =>
            {
                t.Span($"{patient.LastName.ToUpper(Uk)}, {patient.FirstName}").SemiBold().FontSize(12);
                t.Span($"   Born {Day(patient.DateOfBirth)}   {patient.ClinicId}{(patient.NhsNumber is { } nhs ? $"   NHS {nhs[..3]} {nhs[3..6]} {nhs[6..]}" : "")}");
            });
            if (patient.Address is { } address) header.Item().Text(address);
            header.Item().Text(t =>
            {
                t.Span("Allergies: ").SemiBold();
                t.Span(patient.AllergyStatus switch
                {
                    AllergyStatus.NoneKnown => "no known allergies",
                    AllergyStatus.NotRecorded => "NOT RECORDED",
                    _ => string.Join("; ", patient.Allergies.Select(a => $"{a.Substance}, {a.Reaction} ({a.Severity.ToString().ToLowerInvariant()})")),
                });
            });
        });

        page.Content().PaddingVertical(10).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn(3);
                c.RelativeColumn(4);
                c.RelativeColumn(1.4f);
            });
            table.Header(h =>
            {
                foreach (var title in Columns) h.Cell().BorderBottom(1).PaddingVertical(3).Text(title).SemiBold();
            });
            foreach (var item in prescription.Items.OrderBy(i => i.Medicine))
            {
                Cell().Text(item.Medicine).SemiBold();
                Cell().Text(string.Join(". ", new[]
                {
                    $"{item.Dose}, {item.Frequency}, {item.Route}", item.DurationDays is { } days ? $"For {days} days" : "Continue until told to stop", item.Instructions,
                }.Where(x => x is not null)));
                Cell().Text(item.Quantity);
            }

            IContainer Cell() => table.Cell().BorderBottom(0.5f).PaddingVertical(5).PaddingRight(6);
        });

        page.Footer().Column(footer =>
        {
            footer.Spacing(4);
            if (prescription.RepeatsAllowed > 0)
                footer.Item().Text($"Repeats issued: {prescription.Repeats.Count} of {prescription.RepeatsAllowed}. Review by {Day(prescription.ReviewDate!.Value)}.");
            footer.Item().Row(row =>
            {
                row.RelativeItem().Text($"{prescriber.DisplayName}{(prescriber.RegistrationNumber is { } number ? $", registration {number}" : "")}");
                row.RelativeItem().Text("Signature ______________________________");
            });
        });
    })).GeneratePdf();
}
