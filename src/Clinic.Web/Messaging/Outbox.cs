using System.Globalization;
using Clinic.Domain;
using Clinic.Domain.Messages;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Messaging;

/// <summary>Adds appointment reminders and sends whatever is waiting. Messages wait in the database, so a restart loses nothing.</summary>
public sealed partial class Outbox(IServiceScopeFactory scopes, IConfiguration config, TimeProvider clock, ILogger<Outbox> log) : BackgroundService
{
    /// <summary>The shortest notice worth giving. How early a reminder goes is a setting.</summary>
    private static readonly TimeSpan ShortestNotice = TimeSpan.FromHours(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Zero turns the timer off. Tests do that and call RunAsync themselves.
        if (config.GetValue("Mail:PollSeconds", 30) is not (> 0 and var seconds)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            // Only the kind of error is logged. The text of a mail error can contain the patient's address.
            try { await RunAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { RunFailed(log, ex.GetType().Name); }
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await AddRemindersAsync(ct);
        while (await SendNextAsync(ct)) { }
    }

    private async Task AddRemindersAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClinicDb>();
        var now = clock.GetUtcNow();
        var hours = await db.Settings.Select(s => s.ReminderHoursBefore).SingleAsync(ct);
        var (from, to) = (now + ShortestNotice, now.AddHours(hours));
        var due = await (from a in db.Appointments
                         join p in db.Patients on a.PatientId equals p.Id
                         join s in db.Sites on a.SiteId equals s.Id
                         where a.Status == AppointmentStatus.Scheduled && a.Start > @from && a.Start <= to && p.IsActive && p.AllowsEmail && p.Email != null
                             && !db.Messages.Any(m => m.AppointmentId == a.Id && m.AppointmentStart == a.Start)
                         orderby a.Start
                         select new { a.Id, a.Start, a.SiteId, a.PatientId, p.Email, s.Name, s.Phone }).Take(500).ToListAsync(ct);
        foreach (var x in due)
        {
            var when = ClinicTime.Local(x.Start).ToString("dddd d MMMM 'at' HH:mm", CultureInfo.GetCultureInfo("en-GB"));
            var (subject, body) = Message.Compose(MessageKind.AppointmentReminder, x.Name, x.Phone, when);
            db.Add(new Message
            {
                PatientId = x.PatientId, SiteId = x.SiteId, Kind = MessageKind.AppointmentReminder, Recipient = x.Email!, Subject = subject, Body = body,
                CreatedAt = now, AppointmentId = x.Id, AppointmentStart = x.Start,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>One at a time, each saved before the next, so that stopping half way repeats one message at most.</summary>
    private async Task<bool> SendNextAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClinicDb>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        // The lock keeps a second copy of the application from sending the same one.
        var message = (await db.Messages.FromSql($"SELECT * FROM message WHERE status = 'Queued' AND next_attempt_at <= {now} ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct)).SingleOrDefault();
        if (message is null) return false;

        if (await WhyNotAsync(message, db, now, ct) is { } reason) message.Finish(MessageStatus.Failed, now, reason);
        else
        {
            try
            {
                var outcome = await scope.ServiceProvider.GetRequiredService<IMessageSender>().SendAsync(message.Recipient, message.Subject, message.Body, ct);
                message.Finish(outcome is SendOutcome.Sent ? MessageStatus.Sent : MessageStatus.Recorded, clock.GetUtcNow());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.AttemptFailed(now);
                SendFailed(log, message.Id, ex.GetType().Name);
            }
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Things may have changed while it waited.</summary>
    private static async Task<string?> WhyNotAsync(Message message, ClinicDb db, DateTimeOffset now, CancellationToken ct)
    {
        if (!await db.Patients.AnyAsync(p => p.Id == message.PatientId && p.IsActive && p.AllowsEmail && p.Email == message.Recipient, ct))
            return "Not sent. The patient is inactive, no longer accepts email, or their address changed.";
        if (message.AppointmentId is { } id && (message.AppointmentStart <= now
                || !await db.Appointments.AnyAsync(a => a.Id == id && a.Status == AppointmentStatus.Scheduled && a.Start == message.AppointmentStart, ct)))
            return "Not sent. The appointment has been moved, cancelled or has started.";
        return null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The message job failed: {Kind}.")]
    private static partial void RunFailed(ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Message {Id} could not be sent: {Kind}.")]
    private static partial void SendFailed(ILogger logger, Guid id, string kind);
}
