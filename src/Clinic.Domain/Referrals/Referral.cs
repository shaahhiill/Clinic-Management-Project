namespace Clinic.Domain.Referrals;

public enum ReferralUrgency { Routine, Urgent }

public enum ReferralStatus { Written, Sent, Booked, Closed, Cancelled }

/// <summary>A letter asking another service to see the patient. The letter is never edited. A wrong one is cancelled and written again.</summary>
public sealed class Referral : Entity, IAudited, IPatientOwned, IVersioned
{
    public required Guid PatientId { get; init; }
    public required Guid SiteId { get; init; }
    public required Guid AuthorId { get; init; }
    public required string Specialty { get; init; }

    /// <summary>The hospital, clinic or person it is addressed to.</summary>
    public required string Destination { get; init; }
    public required ReferralUrgency Urgency { get; init; }
    public required string Letter { get; init; }
    public required DateTimeOffset WrittenAt { get; init; }
    public ReferralStatus Status { get; private set; } = ReferralStatus.Written;

    /// <summary>When the other service will see the patient.</summary>
    public DateOnly? AppointmentOn { get; private set; }

    /// <summary>Changes with every step, so that the version does too.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint Version { get; init; }
    public List<ReferralStep> Steps { get; } = [];

    public bool IsOpen => Status is ReferralStatus.Written or ReferralStatus.Sent or ReferralStatus.Booked;

    /// <summary>The first step. Call it once, when the letter is written.</summary>
    public Referral Begin()
    {
        Record(ReferralStatus.Written, AuthorId, WrittenAt, null);
        return this;
    }

    /// <returns>Why this is not allowed, or null once done. The same goes for every step below.</returns>
    public string? Send(string? how, Guid by, DateTimeOffset at) => Status is not ReferralStatus.Written ? MovedOn : Record(ReferralStatus.Sent, by, at, how);

    /// <summary>Can be repeated, because the other service may move the appointment.</summary>
    public string? Book(DateOnly on, Guid by, DateTimeOffset at)
    {
        if (Status is ReferralStatus.Written) return "Record that the letter was sent first.";
        if (Status is not (ReferralStatus.Sent or ReferralStatus.Booked)) return MovedOn;
        AppointmentOn = on;
        return Record(ReferralStatus.Booked, by, at, null);
    }

    /// <param name="outcome">What came of it, such as the advice received.</param>
    public string? Close(string outcome, Guid by, DateTimeOffset at) =>
        Status is ReferralStatus.Written ? "Record that the letter was sent, or cancel it."
        : !IsOpen ? MovedOn
        : Record(ReferralStatus.Closed, by, at, outcome);

    public string? Cancel(string reason, Guid by, DateTimeOffset at) => !IsOpen ? MovedOn : Record(ReferralStatus.Cancelled, by, at, reason);

    private const string MovedOn = "This referral has already moved on. Reload to see its current step.";

    private string? Record(ReferralStatus status, Guid by, DateTimeOffset at, string? note)
    {
        Steps.Add(new ReferralStep
        {
            ReferralId = Id, PatientId = PatientId, Number = Steps.Count + 1, Status = status, By = by, At = at, Note = note,
            AppointmentOn = status is ReferralStatus.Booked ? AppointmentOn : null,
        });
        (Status, UpdatedAt) = (status, at);
        return null;
    }
}

/// <summary>Never changed or deleted.</summary>
public sealed class ReferralStep : Entity, IPatientOwned
{
    public required Guid ReferralId { get; init; }
    public required Guid PatientId { get; init; }
    public required int Number { get; init; }
    public required ReferralStatus Status { get; init; }
    public required Guid By { get; init; }
    public required DateTimeOffset At { get; init; }
    public string? Note { get; init; }
    public DateOnly? AppointmentOn { get; init; }
}
