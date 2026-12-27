using System.Globalization;
using Clinic.Domain;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Web.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace Clinic.Web.Features.Referrals;

public static class ReferralPdf
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    private static string Day(DateOnly date) => date.ToString("d MMMM yyyy", Uk);

    public static byte[] Create(Referral referral, Patient patient, User author, Site site) => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(50);
        page.DefaultTextStyle(t => t.FontSize(10.5f).LineHeight(1.35f));

        // Repeated on every page, so that no page can be mistaken for someone else's.
        page.Header().PaddingBottom(14).Column(header =>
        {
            header.Spacing(6);
            header.Item().Row(row =>
            {
                row.RelativeItem().Text(site.Name).FontSize(14).SemiBold();
                row.RelativeItem().AlignRight().Text($"{site.Address}\n{site.Phone}").FontSize(9);
            });
            if (referral.Status is ReferralStatus.Cancelled) header.Item().Border(1.5f).Padding(4).AlignCenter().Text("CANCELLED").Bold();
            header.Item().BorderBottom(1).PaddingBottom(6).Text(t =>
            {
                t.Span($"{patient.LastName.ToUpper(Uk)}, {patient.FirstName}").SemiBold();
                t.Span($"   Born {Day(patient.DateOfBirth)}   {patient.ClinicId}{(patient.NhsNumber is { } nhs ? $"   NHS {nhs[..3]} {nhs[3..6]} {nhs[6..]}" : "")}");
            });
        });

        page.Content().Column(body =>
        {
            body.Spacing(12);
            body.Item().Text($"{Day(ClinicTime.Date(referral.WrittenAt))}");
            body.Item().Text($"To: {referral.Destination}");
            body.Item().Text($"{(referral.Urgency is ReferralUrgency.Urgent ? "URGENT referral" : "Referral")}: {referral.Specialty}").FontSize(13).SemiBold();
            string[] contact = [.. new[] { patient.Address, patient.Phone }.OfType<string>()];
            if (contact.Length > 0) body.Item().Text($"Patient's contact details: {string.Join(", ", contact)}");
            body.Item().Text(t =>
            {
                t.Span("Allergies: ").SemiBold();
                t.Span(patient.AllergyStatus switch
                {
                    AllergyStatus.NoneKnown => "no known allergies",
                    AllergyStatus.NotRecorded => "NOT RECORDED",
                    _ => string.Join("; ", patient.Allergies.Select(a => $"{a.Substance}, {a.Reaction} ({a.Severity.ToString().ToLowerInvariant()})")),
                });
            });
            body.Item().Text(referral.Letter);
            body.Item().PaddingTop(24).Text($"{author.DisplayName}{(author.JobTitle is { } title ? $", {title}" : "")}{(author.RegistrationNumber is { } number ? $"\nRegistration {number}" : "")}");
        });

        page.Footer().AlignCenter().Text(t =>
        {
            t.Span("Page ");
            t.CurrentPageNumber();
            t.Span(" of ");
            t.TotalPages();
        });
    })).GeneratePdf();
}
