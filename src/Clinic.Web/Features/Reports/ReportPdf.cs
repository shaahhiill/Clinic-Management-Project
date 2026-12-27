using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Clinic.Web.Features.Reports;

public static class ReportPdf
{
    public static byte[] Create(string title, string subtitle, string footer, ReportTable table) => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(32);
        page.DefaultTextStyle(t => t.FontSize(9));
        page.Header().PaddingBottom(10).Column(header =>
        {
            header.Item().Text(title).FontSize(16).SemiBold();
            header.Item().Text(subtitle);
        });
        page.Content().Table(body =>
        {
            // A column of numbers is set to the right, under its heading.
            var isNumber = table.Columns.Select((_, i) => table.Rows.Any(r => ReportTable.IsNumber(r[i]))).ToList();
            body.ColumnsDefinition(c =>
            {
                foreach (var number in isNumber) c.RelativeColumn(number ? 1 : 1.5f);
            });
            body.Header(h =>
            {
                foreach (var (name, i) in table.Columns.Select((c, i) => (c, i))) Side(h.Cell().BorderBottom(1).PaddingVertical(4).PaddingRight(6), i).Text(name).SemiBold();
            });
            foreach (var row in table.Rows)
                foreach (var (value, i) in row.Select((v, i) => (v, i))) Side(body.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3).PaddingRight(6), i).Text(ReportTable.Show(value));
            if (table.Totals is { } totals)
                foreach (var (value, i) in totals.Select((v, i) => (v, i))) Side(body.Cell().BorderTop(1).PaddingVertical(4).PaddingRight(6), i).Text(value is null ? "" : ReportTable.Show(value)).SemiBold();

            IContainer Side(IContainer cell, int column) => isNumber[column] ? cell.AlignRight() : cell;
        });
        page.Footer().PaddingTop(8).Row(row =>
        {
            row.RelativeItem().Text(footer);
            row.AutoItem().Text(t =>
            {
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });
    })).GeneratePdf();
}
