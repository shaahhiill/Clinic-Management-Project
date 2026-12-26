using System.Threading.Channels;
using Clinic.Domain.Access;
using Clinic.Web.Data;
using Clinic.Web.Messaging;
using Microsoft.AspNetCore.Identity;

namespace Clinic.Web.Features.Account;

/// <summary>Handles reset requests after the response is sent, so response time does not reveal which emails exist.</summary>
public sealed partial class PasswordResetQueue(IServiceScopeFactory scopes, IConfiguration config, ILogger<PasswordResetQueue> log)
    : BackgroundService
{
    private readonly Channel<string> _emails = Channel.CreateBounded<string>(
        new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Request(string email) => _emails.Writer.TryWrite(email);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in _emails.Reader.ReadAllAsync(stoppingToken))
        {
            try { await SendLinkAsync(email, stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { ResetFailed(log, ex); }
        }
    }

    private async Task SendLinkAsync(string email, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        if (await users.FindByEmailAsync(email) is not { IsActive: true } user) return;

        var db = scope.ServiceProvider.GetRequiredService<ClinicDb>();
        db.Audit(AuditActions.PasswordResetRequested, nameof(User), user.Id, userId: user.Id, role: user.Role);
        await db.SaveChangesAsync(ct);

        // The token is in the fragment, which browsers never send to a server, so it cannot reach access logs.
        var token = Uri.EscapeDataString(await users.GeneratePasswordResetTokenAsync(user));
        var link = $"{config["PublicUrl"]}/reset-password#user={user.Id}&token={token}";
        await scope.ServiceProvider.GetRequiredService<IMessageSender>().SendAsync(user.Email!,
            "Reset your password",
            $"Use this link within one hour to choose a new password:\n\n{link}\n\nIf you did not ask for this, you can ignore this message.",
            ct);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A password reset message could not be sent.")]
    private static partial void ResetFailed(ILogger logger, Exception ex);
}
