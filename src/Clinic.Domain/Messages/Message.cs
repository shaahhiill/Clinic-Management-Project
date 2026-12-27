namespace Clinic.Domain.Messages;

public enum MessageKind { AppointmentReminder, AskToCall, AskToBook }

/// <summary>Sent means that the mail server accepted it. Recorded means that there is no mail server, so nothing was sent.</summary>
public enum MessageStatus { Queued, Sent, Recorded, Failed }

/// <summary>An email to a patient. The words come from <see cref="Compose"/> and nowhere else, so nobody can put clinical information in one.</summary>
public sealed class Message : Entity, IAudited, IPatientOwned
{
    public const int MaxAttempts = 3;

    public required Guid PatientId { get; init; }
    public required Guid SiteId { get; init; }
    public required MessageKind Kind { get; init; }
    public required string Recipient { get; init; }
    public required string Subject { get; init; }
    public required string Body { get; init; }

    /// <summary>Null when the system sent it by itself.</summary>
    public Guid? CreatedBy { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>For a reminder: which appointment, and when it was then. A moved appointment gets a new reminder.</summary>
    public Guid? AppointmentId { get; init; }
    public DateTimeOffset? AppointmentStart { get; init; }

    public MessageStatus Status { get; private set; } = MessageStatus.Queued;
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public string? Problem { get; private set; }

    public void Finish(MessageStatus status, DateTimeOffset at, string? problem = null) => (Status, FinishedAt, Problem) = (status, at, problem);

    /// <summary>Waits longer each time, then gives up.</summary>
    public void AttemptFailed(DateTimeOffset at)
    {
        Attempts++;
        if (Attempts >= MaxAttempts) Finish(MessageStatus.Failed, at, "The mail server could not be reached or refused it.");
        else NextAttemptAt = at + TimeSpan.FromMinutes(5 * Attempts);
    }

    /// <returns>Why this is not allowed, or null once done.</returns>
    public string? TryAgain(DateTimeOffset at)
    {
        if (Status is not MessageStatus.Failed) return "Only a message that failed can be sent again.";
        (Status, Attempts, NextAttemptAt, FinishedAt, Problem) = (MessageStatus.Queued, 0, at, null, null);
        return null;
    }

    /// <summary>The time and place of a visit are not clinical. Who it is with and what it is for could be.</summary>
    public static (string Subject, string Body) Compose(MessageKind kind, string site, string phone, string? when) => kind switch
    {
        MessageKind.AppointmentReminder => ("Your appointment", $"This is a reminder of your appointment at {site} on {when}.\n\nIf you cannot come, please call us on {phone}.{Footer}"),
        MessageKind.AskToBook => ("Please book an appointment", $"Please call {site} on {phone} to book an appointment.{Footer}"),
        _ => ("Please call us", $"Please call {site} on {phone}. We would like to speak to you.{Footer}"),
    };

    private const string Footer = "\n\nPlease do not reply to this email. Nobody reads the replies.";
}
