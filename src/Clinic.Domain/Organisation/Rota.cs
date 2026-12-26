namespace Clinic.Domain.Organisation;

/// <summary>Local date and time, so a 09:00 shift stays at 09:00 when the clocks change. A shift ends on the day it starts.</summary>
public sealed class RotaShift : Entity, IAudited
{
    public required Guid UserId { get; init; }
    public required Guid SiteId { get; init; }
    public Guid? RoomId { get; init; }
    public required DateOnly Date { get; init; }
    public required TimeOnly Start { get; init; }
    public required TimeOnly End { get; init; }

    public bool Covers(TimeOnly start, TimeOnly end) => Start <= start && end <= End;
}

public enum AbsenceType { AnnualLeave, Sickness, Training, Other }

public sealed class StaffAbsence : Entity, IAudited
{
    public required Guid UserId { get; init; }
    public required DateOnly From { get; init; }

    /// <summary>The last day away.</summary>
    public required DateOnly To { get; init; }
    public required AbsenceType Type { get; init; }
}
