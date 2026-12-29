using System.Globalization;
using System.Text.RegularExpressions;
using Clinic.Domain.Labs;
using Clinic.Domain.Patients;

namespace Clinic.Web.Features.Ai;

/// <summary>What goes to the AI, and what is accepted from it. The AI can be wrong, so nothing here relies on it following instructions.</summary>
public static partial class AiText
{
    /// <summary>Removes what the record itself knows would identify the patient. Free text can still hold other clues, such as a job or a street,
    /// so this does not make it safe to send real records.</summary>
    public static string Redact(string text, Patient patient)
    {
        string?[] known =
        [
            patient.Email, patient.Address, patient.NextOfKinName, patient.NhsNumber, patient.Phone, patient.NextOfKinPhone, patient.ClinicId,
            .. $"{patient.FirstName} {patient.LastName} {patient.NextOfKinName}".Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Where(n => n.Length > 1),
        ];
        foreach (var value in known.OfType<string>().Where(v => !string.IsNullOrWhiteSpace(v)))
        {
            // Numbers may be written with spaces in other places.
            var isNumber = value.All(c => char.IsDigit(c) || c is ' ' or '+');
            var pattern = isNumber ? string.Join(@"\s*", value.Where(c => c is not ' ').Select(c => Regex.Escape(c.ToString()))) : Regex.Escape(value);
            text = Regex.Replace(text, $@"(?<!\w){pattern}(?!\w)", "[removed]", RegexOptions.IgnoreCase);
        }
        return text;
    }

    /// <summary>Whether every number in the text is also in its source. A made-up dose, date or result is the most dangerous mistake.</summary>
    public static bool HasOnlyNumbersFrom(string text, string source)
    {
        var known = Numbers(source).ToHashSet();
        return Numbers(text).All(known.Contains);
    }

    private static IEnumerable<decimal> Numbers(string text) =>
        Number().Matches(NumberWord().Replace(text, m => $"{Array.IndexOf(Words, m.Value.ToLowerInvariant()) + 2}")).Select(m => decimal.TryParse(m.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : -1);

    private static readonly string[] Words = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    /// <summary>Writes out the shorthand that doctors use most. An AI once read "rv 6/12", review in 6 months, as a result of an eye test.</summary>
    public static string Expand(string points)
    {
        if (!Eyes().IsMatch(points))
            points = Period().Replace(points, m => $"{m.Groups[1].Value} {(m.Groups[2].Value switch { "7" => "day", "52" => "week", _ => "month" })}{(m.Groups[1].Value is "1" ? "" : "s")}");
        foreach (var (pattern, words) in Shorthand) points = Regex.Replace(points, $@"(?<!\w){pattern}(?!\w)", words, RegexOptions.IgnoreCase);
        return points;
    }

    private static readonly (string Pattern, string Words)[] Shorthand =
    [
        ("rv", "review"), ("r/v", "review"), ("f/u", "follow-up"), ("rpt", "repeat"), ("meds", "medicines"), ("abx", "antibiotics"), ("appt", "appointment"), ("bloods", "blood tests"),
        ("w/", "with "), ("d/w", "discuss with"), ("bp", "blood pressure"),
    ];

    /// <summary>Whether a message leaves out something its doctor wrote: a number, a treatment, or something to do next.</summary>
    public static bool Loses(string text, string points) =>
        !HasOnlyNumbersFrom(points, text) || new[] { Treatment(), NextStep() }.Any(kind => kind.IsMatch(points) && !kind.IsMatch(text));

    /// <summary>Whether a summary line tells the doctor what to do.</summary>
    public static bool IsAdvice(string text) => Advice().IsMatch(text);

    /// <summary>Whether a message to a patient says something that its doctor did not. Each kind of statement needs a word of the same kind
    /// in the doctor's own points: comfort, alarm, an illness, a treatment, or something to do next.</summary>
    public static bool GoesBeyond(string text, string points, IReadOnlyCollection<LabFlag> flags)
    {
        // "Not worried" and "no cause for concern" are comfort, and "worried" alone is alarm. "Listed below" is a place, not a result.
        (text, points) = (Place().Replace(NoWorry().Replace(text, "fine"), ""), NoWorry().Replace(points, "fine"));
        return !HasOnlyNumbersFrom(text, points)
            || new[] { Comfort(), Alarm(), Illness(), Treatment(), NextStep() }.Any(kind => kind.IsMatch(text) && !kind.IsMatch(points))
            || (!flags.Contains(LabFlag.High) && Above().IsMatch(text) && !Above().IsMatch(points))
            || (!flags.Contains(LabFlag.Low) && Below().IsMatch(text) && !Below().IsMatch(points));
    }

    /// <summary>Sentences and lines, in order.</summary>
    public static List<string> Pieces(string text) => [.. PieceEnd().Split(text).Select(p => p.Trim()).Where(p => p.Length > 0)];

    [GeneratedRegex(@"\b(two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWord();

    /// <summary>"3/7" is 3 days, "2/52" is 2 weeks and "6/12" is 6 months.</summary>
    [GeneratedRegex(@"(?<![\d/.])(\d{1,2})/(7|52|12)(?![\d/.]*\d)")]
    private static partial Regex Period();

    [GeneratedRegex(@"\b(va|vision|visual|eyes?|acuity)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Eyes();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex Number();

    [GeneratedRegex(@"\b(recommend\w*|advis\w*|suggest\w*|consider\w*|should|must|needs? to)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Advice();

    [GeneratedRegex(@"\b(ab)?(normal\w*|fine|ok|okay|good|great|excellent|healthy|clear|reassur\w*|satisfactory|nothing wrong)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Comfort();

    [GeneratedRegex(@"\b(serious\w*|danger\w*|urgent\w*|severe\w*|concern\w*|worr\w*|emergency|immediately|risk\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Alarm();

    [GeneratedRegex(@"\b(diagnos\w*|disease\w*|infect\w*|cancer\w*|tumou?r\w*|diabet\w*|an(a)?emi\w*|illness\w*|disorder\w*|deficien\w*|failure)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Illness();

    [GeneratedRegex(@"\b(medicin\w*|medication\w*|meds|tablets?|pills?|dos(e|es|age)|treat\w*|drugs?|antibiotic\w*|supplement\w*|diet\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Treatment();

    [GeneratedRegex(@"\b(appointment\w*|book\w*|repeat\w*|retest\w*|refer\w*|follow[- ]?up|come back|see (you|me)|again|review\w*|hospital)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NextStep();

    [GeneratedRegex(@"\b(high\w*|above|raised|elevated|over)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Above();

    [GeneratedRegex(@"\b(low|lower|below|under|reduced)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Below();

    [GeneratedRegex(@"(\b(not|no|nothing|never|without)\b|n['’]t\b)\s+(\w+\s+){0,3}(worr|concern)\w*", RegexOptions.IgnoreCase)]
    private static partial Regex NoWorry();

    [GeneratedRegex(@"\b(listed|shown|given|see|set out)\s+(above|below)\b(?!\s+(the|its|your|usual|normal|range))", RegexOptions.IgnoreCase)]
    private static partial Regex Place();

    [GeneratedRegex(@"(?<=[.!?;])\s+|\r?\n")]
    private static partial Regex PieceEnd();
}
