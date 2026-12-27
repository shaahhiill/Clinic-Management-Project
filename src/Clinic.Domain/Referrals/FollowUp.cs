namespace Clinic.Domain.Referrals;

public enum FollowUpStatus { Open, Done, Cancelled }

/// <summary>Something one person has promised to do for a patient by a date.</summary>
public sealed class FollowUp : Entity, IAudited, IPatientOwned, IVersioned
{
    /// <summary>How long before the date it appears as work, and opens the record to the person responsible, unless the organisation has chosen something else.</summary>
    public const int DaysAhead = 7;

    public required Guid PatientId { get; init; }
    public required Guid SiteId { get; init; }
    public required string Reason { get; init; }
    public required DateOnly DueOn { get; set; }
    public required Guid ResponsibleId { get; set; }
    public required Guid CreatedBy { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public FollowUpStatus Status { get; private set; } = FollowUpStatus.Open;

    /// <summary>What was done, or why it was cancelled.</summary>
    public string? Outcome { get; private set; }
    public Guid? ClosedBy { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public uint Version { get; init; }

    public bool IsOverdue(DateOnly today) => Status is FollowUpStatus.Open && DueOn < today;

    /// <returns>Why this is not allowed, or null once done.</returns>
    public string? Close(FollowUpStatus status, string outcome, Guid by, DateTimeOffset at)
    {
        if (Status is not FollowUpStatus.Open) return "This follow-up is already closed.";
        (Status, Outcome, ClosedBy, ClosedAt) = (status, outcome, by, at);
        return null;
    }
}
