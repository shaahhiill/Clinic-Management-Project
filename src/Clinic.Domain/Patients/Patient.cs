namespace Clinic.Domain.Patients;

public enum Sex { Female, Male, Indeterminate, NotKnown }

/// <summary>"Not recorded" must never be read as "none".</summary>
public enum AllergyStatus { NotRecorded, NoneKnown, Recorded }

/// <summary>Deactivated, never deleted.</summary>
public sealed class Patient : Entity, IAudited, IPatientOwned, IVersioned
{
    Guid IPatientOwned.PatientId => Id;

    /// <summary>Numbered by the database. Shown as C-001001.</summary>
    public int ClinicNumber { get; init; }
    public string? NhsNumber { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required DateOnly DateOfBirth { get; set; }
    public required Sex Sex { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }

    /// <summary>Who last changed the address of an existing patient. That person cannot also open the patient's account,
    /// because the address decides who receives the link.</summary>
    public Guid? EmailSetBy { get; set; }

    /// <summary>The patient was asked and agreed. Until then nothing is sent to them.</summary>
    public bool AllowsEmail { get; set; }
    public string? Address { get; set; }
    public string? NextOfKinName { get; set; }
    public string? NextOfKinPhone { get; set; }
    public AllergyStatus AllergyStatus { get; set; }
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset RegisteredAt { get; init; }
    public uint Version { get; init; }
    public List<Allergy> Allergies { get; } = [];

    public string ClinicId => $"C-{ClinicNumber:D6}";

    /// <returns>Why this is not allowed, or null once done.</returns>
    public string? RecordNoKnownAllergies()
    {
        if (Allergies.Any(a => a.EndedAt is null)) return "This patient has allergies on record. End them first if they are wrong.";
        AllergyStatus = AllergyStatus.NoneKnown;
        return null;
    }

    public void Add(Allergy allergy)
    {
        Allergies.Add(allergy);
        AllergyStatus = AllergyStatus.Recorded;
    }

    /// <summary>Ending the last allergy does not prove there are none, so the status goes back to "not recorded".</summary>
    public void End(Allergy allergy, string reason, Guid by, DateTimeOffset at)
    {
        (allergy.EndedAt, allergy.EndedBy, allergy.EndReason) = (at, by, reason);
        if (Allergies.All(a => a.EndedAt is not null)) AllergyStatus = AllergyStatus.NotRecorded;
    }
}

public enum Severity { Mild, Moderate, Severe }

/// <summary>Never edited. A wrong or outdated allergy is ended with a reason and stays in the history.</summary>
public sealed class Allergy : Entity, IAudited, IPatientOwned, IVersioned
{
    public required Guid PatientId { get; init; }
    public required string Substance { get; init; }
    public required string Reaction { get; init; }
    public required Severity Severity { get; init; }
    public required Guid RecordedBy { get; init; }
    public required DateTimeOffset RecordedAt { get; init; }
    public DateTimeOffset? EndedAt { get; set; }
    public Guid? EndedBy { get; set; }
    public string? EndReason { get; set; }
    public uint Version { get; init; }
}

public enum ConditionStatus { Active, Resolved }

public sealed class MedicalHistoryEntry : Entity, IAudited, IPatientOwned, IVersioned
{
    public required Guid PatientId { get; init; }
    public required string Condition { get; init; }
    public int? OnsetYear { get; init; }
    public required ConditionStatus Status { get; set; }
    public string? Notes { get; set; }
    public required Guid RecordedBy { get; init; }
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>Who wrote the text as it is now, if it was changed. Null while it is as first recorded.</summary>
    public Guid? UpdatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public uint Version { get; init; }
    public List<HistoryRevision> Revisions { get; } = [];

    /// <summary>The only way to change it. The earlier text is kept under the name of the person who wrote it.</summary>
    public void Change(ConditionStatus status, string? notes, Guid by, DateTimeOffset at)
    {
        Revisions.Add(new HistoryRevision { EntryId = Id, PatientId = PatientId, Status = Status, Notes = Notes, By = UpdatedBy ?? RecordedBy, At = UpdatedAt ?? RecordedAt });
        (Status, Notes, UpdatedBy, UpdatedAt) = (status, notes, by, at);
    }
}

/// <summary>What an entry said before it was changed. Never changed or deleted. The database enforces this.</summary>
public sealed class HistoryRevision : Entity, IPatientOwned
{
    public required Guid EntryId { get; init; }
    public required Guid PatientId { get; init; }
    public required ConditionStatus Status { get; init; }
    public string? Notes { get; init; }
    public required Guid By { get; init; }
    public required DateTimeOffset At { get; init; }
}

public enum DocumentCategory { Clinical, Administrative }

public sealed class PatientDocument : Entity, IAudited, IPatientOwned
{
    public const int MaxSize = 10 * 1024 * 1024;

    public required Guid PatientId { get; init; }
    public required DocumentCategory Category { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public required int Size { get; init; }
    public required byte[] Sha256 { get; init; }
    public required byte[] Content { get; init; }
    public required Guid UploadedBy { get; init; }
    public required DateTimeOffset UploadedAt { get; init; }

    /// <summary>The type shown by the first bytes, whatever the file claims to be. Null if it is not an accepted type.</summary>
    public static string? DetectType(ReadOnlySpan<byte> content) =>
        content.StartsWith("%PDF-"u8) ? "application/pdf"
        : content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : null;

    /// <summary>The file's own ending is not trusted, because it decides which program opens the download.</summary>
    public static string SafeName(string name, string contentType)
    {
        var ending = contentType switch { "application/pdf" => ".pdf", "image/png" => ".png", _ => ".jpg" };
        var stem = Path.GetFileNameWithoutExtension(name);
        return stem[^Math.Min(stem.Length, 190)..] + ending;
    }
}
