using System.Globalization;
using System.Text;
using Clinic.Domain.Billing;

namespace Clinic.Web.Features.Reports;

/// <summary>One report, whatever it is about. The screen, the CSV file and the PDF are all made from this, so they always agree.</summary>
/// <param name="Rows">Text, whole numbers, decimals (always money), dates or times.</param>
/// <param name="Totals">A last row, or null when adding up makes no sense.</param>
public sealed record ReportTable(IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, object?[]? Totals = null)
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static bool IsNumber(object? value) => value is int or decimal;

    /// <summary>For people to read.</summary>
    public static string Show(object? value) => value switch
    {
        null => "–",
        decimal money => Money.Show(money),
        int number => number.ToString("N0", Uk),
        DateOnly date => date.ToString("d MMM yyyy", Uk),
        TimeOnly time => time.ToString("HH:mm", Uk),
        _ => value.ToString()!,
    };

    /// <summary>For other programs to read: no currency signs, no thousands separators, and dates that sort.</summary>
    public string ToCsv()
    {
        var csv = new StringBuilder();
        AddLine(csv, Columns);
        foreach (var row in Rows) AddLine(csv, row);
        if (Totals is not null) AddLine(csv, Totals);
        return csv.ToString();
    }

    private static void AddLine(StringBuilder csv, IEnumerable<object?> values) => csv.AppendJoin(',', values.Select(Cell)).Append("\r\n");

    private static string Cell(object? value) => value switch
    {
        null => "",
        decimal money => money.ToString("0.00", CultureInfo.InvariantCulture),
        int number => number.ToString(CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm", CultureInfo.InvariantCulture),
        _ => Quote(value.ToString()!),
    };

    /// <summary>A spreadsheet runs text that starts like a formula. A leading apostrophe makes it plain text again.</summary>
    private static string Quote(string text)
    {
        var start = text.TrimStart(' ', '\t', '\r', '\n');
        if (text.Length > 0 && (start.Length != text.Length || "=+-@|%".Contains(start[0], StringComparison.Ordinal))) text = "'" + text;
        return text.IndexOfAny([',', '"', '\r', '\n', ';', '\'']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }
}
