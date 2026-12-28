using Clinic.Domain.Patients;

namespace Clinic.Domain.Medicines;

/// <summary>A medicine that can be prescribed.</summary>
public sealed class Medication : Entity, IAudited
{
    public required string Name { get; init; }
    public required string Form { get; init; }
    public required string Strength { get; init; }

    /// <summary>Substances that an allergy is matched against, in lower case.</summary>
    public required string[] AllergyGroups { get; init; }

    /// <summary>Not a real medicine. Screens and documents say so.</summary>
    public required bool IsSample { get; init; }
    public bool IsActive { get; set; } = true;

    public string FullName => $"{Name} {Strength} {Form}";
}

/// <summary>Issued in one step and never edited. A wrong one is cancelled and replaced.</summary>
public sealed class Prescription : Entity, IAudited, IPatientOwned, IVersioned
{
    public const int MaxRepeats = 12;

    public required Guid PatientId { get; init; }
    public required Guid PrescriberId { get; init; }
    public Guid? ConsultationId { get; init; }
    public required DateTimeOffset IssuedAt { get; init; }

    /// <summary>How many times it may be issued again without a new prescription.</summary>
    public required int RepeatsAllowed { get; init; }
    public DateOnly? ReviewDate { get; init; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public Guid? CancelledBy { get; private set; }
    public string? CancelReason { get; private set; }
    public uint Version { get; init; }
    public List<PrescriptionItem> Items { get; } = [];
    public List<RepeatIssue> Repeats { get; } = [];

    /// <returns>Why it cannot be issued again today, or null.</returns>
    public string? WhyNoRepeat(DateOnly today) =>
        CancelledAt is not null ? "This prescription is cancelled."
        : RepeatsAllowed == 0 ? "This prescription has no repeats."
        : Repeats.Count >= RepeatsAllowed ? "All repeats have been issued. Review the patient and prescribe again."
        : ReviewDate < today ? "The review date has passed. Review the patient and prescribe again."
        : null;

    /// <summary>Whether the patient is probably still taking it: not cancelled, and either still repeating or within the longest course.</summary>
    public bool IsCurrent(DateOnly today)
    {
        if (CancelledAt is not null) return false;
        if (WhyNoRepeat(today) is null || Items.Any(i => i.DurationDays is null)) return true;
        var last = Repeats.Count > 0 ? Repeats.Max(r => r.At) : IssuedAt;
        return ClinicTime.Date(last).AddDays(Items.Max(i => i.DurationDays!.Value)) >= today;
    }

    /// <summary>Stock may be given only for a course that a doctor has issued and that is still running. A repeat that nobody has issued yet does not count.</summary>
    /// <returns>Why nothing can be given today, or null.</returns>
    public string? WhyNoSupply(DateOnly today)
    {
        if (CancelledAt is not null) return "This prescription is cancelled.";
        if (ReviewDate < today) return "The review date has passed. A doctor must review the patient and prescribe again.";
        if (Items.Any(i => i.DurationDays is null)) return null;
        var last = Repeats.Count > 0 ? Repeats.Max(r => r.At) : IssuedAt;
        return ClinicTime.Date(last).AddDays(Items.Max(i => i.DurationDays!.Value)) >= today ? null : "This course has ended. A doctor must issue a repeat or prescribe again.";
    }

    public string? Cancel(string reason, Guid by, DateTimeOffset at)
    {
        if (CancelledAt is not null) return "This prescription is already cancelled.";
        (CancelledAt, CancelledBy, CancelReason) = (at, by, reason);
        return null;
    }
}

/// <summary>The words as issued. The medicine's name is copied, so later changes to the list do not alter it.</summary>
public sealed class PrescriptionItem : Entity, IPatientOwned
{
    public required Guid PrescriptionId { get; init; }
    public required Guid PatientId { get; init; }
    public required Guid MedicationId { get; init; }
    public required string Medicine { get; init; }
    public required string Dose { get; init; }
    public required string Frequency { get; init; }
    public required string Route { get; init; }

    /// <summary>Null when it continues until stopped.</summary>
    public int? DurationDays { get; init; }
    public required string Quantity { get; init; }
    public string? Instructions { get; init; }
    public List<AllergyOverride> Overrides { get; } = [];
}

/// <summary>Why a doctor prescribed a medicine that matches a recorded allergy.</summary>
public sealed class AllergyOverride : Entity, IAudited, IPatientOwned
{
    public required Guid ItemId { get; init; }
    public required Guid PatientId { get; init; }
    public required Guid AllergyId { get; init; }
    public required string Allergy { get; init; }
    public required string Reason { get; init; }
    public required Guid DoctorId { get; init; }
    public required DateTimeOffset At { get; init; }
}

public sealed class RepeatIssue : Entity, IAudited, IPatientOwned
{
    public required Guid PrescriptionId { get; init; }
    public required Guid PatientId { get; init; }

    /// <summary>1 for the first repeat. Unique, so a repeated click cannot issue twice.</summary>
    public required int Number { get; init; }
    public required Guid IssuedBy { get; init; }
    public required DateTimeOffset At { get; init; }
}
