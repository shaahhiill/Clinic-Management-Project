namespace Clinic.Domain.Visits;

public enum AppointmentType { Consultation, FollowUp, Procedure, HealthCheck }

public enum AppointmentStatus { Scheduled, Arrived, InConsultation, Completed, Cancelled, DidNotAttend }

public sealed class Appointment : Entity, IAudited, IPatientOwned, IVersioned
{
    public required Guid PatientId { get; init; }
    public required Guid ClinicianId { get; set; }
    public required Guid SiteId { get; init; }
    public Guid? RoomId { get; set; }
    public required DateTimeOffset Start { get; set; }
    public required DateTimeOffset End { get; set; }
    public required AppointmentType Type { get; set; }
    public AppointmentStatus Status { get; private set; } = AppointmentStatus.Scheduled;

    /// <summary>Why the patient is coming. Shown only to reception and to people who may open the record.</summary>
    public string? Reason { get; set; }

    /// <summary>Why it was booked outside the clinician's shift.</summary>
    public string? OutsideRotaReason { get; set; }
    public DateTimeOffset? ArrivedAt { get; private set; }

    /// <summary>Who last chose the clinician and time. A booking that clinicians made for themselves cannot be their reason to book again.</summary>
    public Guid? SlotSetBy { get; set; }
    public uint Version { get; init; }
    public List<AppointmentStatusChange> Changes { get; } = [];

    /// <summary>The only way to change the status. Every change is kept.</summary>
    /// <returns>Why this is not allowed, or null once done.</returns>
    public string? MoveTo(AppointmentStatus next, Guid by, DateTimeOffset at, string? reason = null)
    {
        var problem = (Status, next) switch
        {
            (AppointmentStatus.Scheduled, AppointmentStatus.Arrived) when ClinicTime.Date(Start) != ClinicTime.Date(at) =>
                "Patients can be checked in only on the day of the appointment.",
            (AppointmentStatus.Scheduled, AppointmentStatus.DidNotAttend) when at < Start => "This appointment has not started yet.",
            (AppointmentStatus.Scheduled or AppointmentStatus.Arrived, AppointmentStatus.Cancelled) when string.IsNullOrWhiteSpace(reason) =>
                "Enter a reason for cancelling.",
            (AppointmentStatus.Scheduled, AppointmentStatus.Arrived or AppointmentStatus.Cancelled or AppointmentStatus.DidNotAttend) => null,
            (AppointmentStatus.Arrived, AppointmentStatus.InConsultation or AppointmentStatus.Cancelled) => null,
            (AppointmentStatus.InConsultation, AppointmentStatus.Completed) => null,
            _ => "This appointment has already moved on. Reload to see its current status.",
        };
        if (problem is not null) return problem;

        Changes.Add(new AppointmentStatusChange { AppointmentId = Id, From = Status, To = next, By = by, At = at, Reason = reason });
        Status = next;
        if (next is AppointmentStatus.Arrived) ArrivedAt = at;
        return null;
    }
}

/// <summary>Never changed or deleted. The database enforces this.</summary>
public sealed class AppointmentStatusChange : Entity
{
    public required Guid AppointmentId { get; init; }
    public required AppointmentStatus From { get; init; }
    public required AppointmentStatus To { get; init; }
    public required Guid By { get; init; }
    public required DateTimeOffset At { get; init; }
    public string? Reason { get; init; }
}

public static class FreeTimes
{
    public static readonly TimeSpan Step = TimeSpan.FromMinutes(15);

    /// <summary>Start times, on quarter hours from the start of the shift, where the whole appointment fits without touching a busy period.</summary>
    public static IEnumerable<DateTimeOffset> Find(
        DateTimeOffset from, DateTimeOffset to, TimeSpan length, IReadOnlyCollection<(DateTimeOffset Start, DateTimeOffset End)> busy)
    {
        for (var start = from; start + length <= to; start += Step)
            if (!busy.Any(b => b.Start < start + length && start < b.End)) yield return start;
    }
}
