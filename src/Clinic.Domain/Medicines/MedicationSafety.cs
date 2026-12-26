using Clinic.Domain.Patients;

namespace Clinic.Domain.Medicines;

public sealed record AllergyMatch(Guid MedicationId, string Medicine, Guid AllergyId, string Allergy);

public sealed record InteractionWarning(string First, string Second, string Text);

/// <param name="Source">Where the data comes from, shown beside every result.</param>
/// <param name="NotChecked">Recorded allergies that the data knows nothing about. Shown to the prescriber, because "no match"
/// must never be read as "checked and safe".</param>
public sealed record SafetyReport(
    string Source, bool IsSample, IReadOnlyList<AllergyMatch> Allergies, IReadOnlyList<InteractionWarning> Interactions, IReadOnlyList<string> NotChecked);

/// <summary>Replace the sample version with a licensed medicines database before any real use. If a check cannot run
/// it must throw, so that nothing is issued. It must never return an empty report instead.</summary>
public interface IMedicationSafetyProvider
{
    Task<SafetyReport> CheckAsync(
        IReadOnlyCollection<Medication> prescribing, IReadOnlyCollection<Medication> alreadyTaking, IReadOnlyCollection<Allergy> allergies, CancellationToken ct);
}

/// <summary>Works only on the invented medicines in the sample list. Contains no medical knowledge.</summary>
public sealed class SampleMedicationSafety : IMedicationSafetyProvider
{
    public const string SourceName = "Sample data, not for clinical use";

    /// <summary>One invented pair, to show how a warning looks and is handled.</summary>
    private static readonly (string First, string Second, string Text)[] Pairs =
        [("Demoprofen", "Fictapine", "Invented example of an interaction between two invented medicines.")];

    private static readonly string[] Known = ["penicillin", "ibuprofen"];

    public Task<SafetyReport> CheckAsync(
        IReadOnlyCollection<Medication> prescribing, IReadOnlyCollection<Medication> alreadyTaking, IReadOnlyCollection<Allergy> allergies, CancellationToken ct)
    {
        var matches = from m in prescribing
                      from a in allergies
                      where m.AllergyGroups.Any(g => Mentions(a.Substance, g)) || Mentions(a.Substance, m.Name)
                      select new AllergyMatch(m.Id, m.FullName, a.Id, $"{a.Substance}: {a.Reaction} ({a.Severity.ToString().ToLowerInvariant()})");

        var names = prescribing.Concat(alreadyTaking).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = prescribing.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var interactions = Pairs.Where(p => names.Contains(p.First) && names.Contains(p.Second) && (added.Contains(p.First) || added.Contains(p.Second)))
            .Select(p => new InteractionWarning(p.First, p.Second, p.Text));

        var notChecked = allergies.Where(a => !Known.Any(k => Mentions(a.Substance, k))).Select(a => a.Substance).Distinct();
        return Task.FromResult(new SafetyReport(SourceName, true, [.. matches.DistinctBy(m => (m.MedicationId, m.AllergyId))], [.. interactions], [.. notChecked]));
    }

    /// <summary>Loose on purpose: "Penicillin V" and "penicillins" both count. A false match costs a sentence, a missed one costs more.</summary>
    private static bool Mentions(string substance, string word) => substance.Contains(word, StringComparison.OrdinalIgnoreCase);
}
