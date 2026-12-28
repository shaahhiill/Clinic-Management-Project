namespace Clinic.Domain.Visits;

/// <summary>One visit from start to finish. Its patient and appointment never change.</summary>
public sealed class Consultation : Entity, IAudited, IPatientOwned
{
    public required Guid AppointmentId { get; init; }
    public required Guid PatientId { get; init; }

    /// <summary>Who saw the patient. Usually, but not always, the person booked.</summary>
    public required Guid ClinicianId { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; set; }
    public List<ClinicalNote> Notes { get; } = [];
    public List<Diagnosis> Diagnoses { get; } = [];

    /// <returns>Why it cannot be finished yet, or null.</returns>
    public string? WhyNotComplete() =>
        CompletedAt is not null ? "This consultation is already finished."
        : Notes.Count == 0 ? "Write and sign a note first."
        : Notes.Any(n => n.SignedAt is null) ? "There is an unsigned note. Sign it first."
        : null;
}

public enum NoteType { Medical, Nursing }

/// <summary>A draft until its author signs it. After that the database refuses every change, and corrections are added as amendments.</summary>
public sealed class ClinicalNote : Entity, IAudited, IPatientOwned, IVersioned
{
    public const int MaxSection = 8000;

    public required Guid ConsultationId { get; init; }
    public required Guid PatientId { get; init; }
    public required Guid AuthorId { get; init; }
    public required NoteType Type { get; init; }

    /// <summary>What the patient reports. In a nursing note, the whole note.</summary>
    public string? History { get; set; }
    public string? Examination { get; set; }
    public string? Assessment { get; set; }
    public string? Plan { get; set; }
    public string? Advice { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? SignedAt { get; private set; }

    /// <summary>An unsigned note is an open task that keeps the record open to its author. False when it was started under emergency access,
    /// which must end on time.</summary>
    public bool KeepsRecordOpen { get; init; } = true;
    public uint Version { get; init; }
    public List<NoteAmendment> Amendments { get; } = [];

    public bool IsEmpty => new[] { History, Examination, Assessment, Plan, Advice }.All(string.IsNullOrWhiteSpace);

    /// <returns>Why this is not allowed, or null once done.</returns>
    public string? Sign(DateTimeOffset at)
    {
        if (SignedAt is not null) return "This note is already signed.";
        if (IsEmpty) return "The note is empty.";
        SignedAt = at;
        return null;
    }
}

/// <summary>Never changed or deleted. The database enforces this.</summary>
public sealed class NoteAmendment : Entity, IAudited, IPatientOwned
{
    public required Guid NoteId { get; init; }
    public required Guid PatientId { get; init; }
    public required Guid AuthorId { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string Text { get; init; }
    public required string Reason { get; init; }
}

public enum Certainty { Suspected, Confirmed }

/// <summary>Part of the medical note, so it is locked with it.</summary>
public sealed class Diagnosis : Entity, IAudited, IPatientOwned
{
    public required Guid ConsultationId { get; init; }
    public required Guid PatientId { get; init; }
    public required string Description { get; init; }

    /// <summary>Free text. No coding system is supplied or checked.</summary>
    public string? Code { get; init; }
    public required Certainty Certainty { get; init; }
    public required Guid RecordedBy { get; init; }
    public required DateTimeOffset RecordedAt { get; init; }
}
