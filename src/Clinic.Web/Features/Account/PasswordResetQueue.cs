using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Clinic.Domain.Access;
using Clinic.Web.Data;
using Clinic.Web.Messaging;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Account;

/// <summary>Handles reset requests after the response is sent, so response time does not reveal which emails exist.</summary>
public sealed partial class PasswordResetQueue(IServiceScopeFactory scopes, IConfiguration config, TimeProvider clock, ILogger<PasswordResetQueue> log)
    : BackgroundService
{
    /// <summary>The shortest time between two links to one account, so that nobody can fill a mailbox.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(2);

    /// <summary>How long a link works.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    // Anyone can ask for a reset. Those requests wait apart, so they cannot crowd out work that staff asked for.
    private readonly Channel<Func<CancellationToken, Task>> _public = New(), _staff = New();

    private static Channel<Func<CancellationToken, Task>> New() =>
        Channel.CreateBounded<Func<CancellationToken, Task>>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Request(string email) => _public.Writer.TryWrite(ct => SendLinkAsync(email, false, ct));

    /// <summary>Sends someone a link to choose their first password.</summary>
    public void Invite(string email) => _staff.Writer.TryWrite(ct => SendLinkAsync(email, true, ct));

    public void Tell(string email, string subject, string text) => _staff.Writer.TryWrite(async ct =>
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMessageSender>().SendAsync(email, subject, text, ct);
    });

    /// <summary>What a link is remembered by. Only the latest one works.</summary>
    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>Whether this is the newest link of an open account, in time. The database is the only thing that has to remember it,
    /// so links go on working when the server restarts.</summary>
    public bool IsValid(User user, string token) => user is { IsActive: true, LinkHash: { } hash, LinkSentAt: { } sent }
        && sent > clock.GetUtcNow() - Lifetime && CryptographicOperations.FixedTimeEquals(hash, Hash(token));

    /// <summary>Whether a link went to this account a moment ago.</summary>
    public bool IsTooSoon(User user) => user.LinkSentAt > clock.GetUtcNow() - Pause;

    public static ProblemHttpResult TooSoon() => TypedResults.Problem("A link was sent a moment ago. Wait two minutes before sending another.", statusCode: StatusCodes.Status409Conflict);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(RunAsync(_public, stoppingToken), RunAsync(_staff, stoppingToken));

    private async Task RunAsync(Channel<Func<CancellationToken, Task>> work, CancellationToken ct)
    {
        await foreach (var send in work.Reader.ReadAllAsync(ct))
        {
            // Only the kind of error is logged. The text of a mail error can contain the person's address.
            try { await send(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { SendFailed(log, ex.GetType().Name); }
        }
    }

    private async Task SendLinkAsync(string email, bool isInvitation, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        if (await users.FindByEmailAsync(email) is not { IsActive: true } user) return;

        var db = scope.ServiceProvider.GetRequiredService<ClinicDb>();
        var now = clock.GetUtcNow();
        var tokenText = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var (hash, earlier) = (Hash(tokenText), now - Pause);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.Users.Where(u => u.Id == user.Id && (u.LinkSentAt == null || u.LinkSentAt <= earlier))
                .ExecuteUpdateAsync(x => x.SetProperty(u => u.LinkSentAt, now).SetProperty(u => u.LinkHash, hash), ct) == 0) return;
        db.Audit(isInvitation ? AuditActions.Invited : AuditActions.PasswordResetRequested, nameof(User), user.Id, userId: user.Id, role: user.Role);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        // The token is in the fragment, which browsers never send to a server, so it cannot reach access logs.
        var link = $"{config["PublicUrl"]}/reset-password#user={user.Id}&token={tokenText}";
        await scope.ServiceProvider.GetRequiredService<IMessageSender>().SendAsync(user.Email!,
            isInvitation ? "Your VitaLoom account" : "Reset your password",
            isInvitation
                ? $"An account has been made for you. Use this link within one hour to choose a password:\n\n{link}\n\nIf the link has expired, choose \"Forgotten your password?\" on the sign-in page."
                : $"Use this link within one hour to choose a new password. Links sent earlier no longer work.\n\n{link}\n\nIf you did not ask for this, you can ignore this message.",
            ct);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "An account message could not be sent: {Kind}.")]
    private static partial void SendFailed(ILogger logger, string kind);
}
