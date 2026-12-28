using Clinic.Domain.Access;

namespace Clinic.Tests.Access;

public sealed class UserSessionTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 5, 8, 0, 0, TimeSpan.Zero);

    private static UserSession Session(SessionStage stage, DateTimeOffset lastActive) => new()
    {
        UserId = Guid.NewGuid(), TokenHash = [], CreatedAt = Start, LastActiveAt = lastActive, Stage = stage, SecurityStamp = "",
    };

    [Theory]
    [InlineData(14, true)]
    [InlineData(15, false)]
    public void Ends_after_fifteen_idle_minutes(int minutes, bool usable) =>
        Assert.Equal(usable, Session(SessionStage.Active, Start).IsUsable(Start.AddMinutes(minutes)));

    [Fact]
    public void Ends_after_twelve_hours_even_when_busy()
    {
        var now = Start.AddHours(12);
        Assert.False(Session(SessionStage.Active, now.AddSeconds(-1)).IsUsable(now));
    }

    [Theory]
    [InlineData(SessionStage.NeedsCode)]
    [InlineData(SessionStage.NeedsAuthenticatorSetup)]
    public void Unfinished_sign_in_ends_after_five_minutes(SessionStage stage)
    {
        var now = Start.AddMinutes(5);
        Assert.False(Session(stage, now.AddSeconds(-1)).IsUsable(now));
    }

    [Fact]
    public void Revoked_session_is_refused()
    {
        var session = Session(SessionStage.Active, Start);
        session.RevokedAt = Start;
        Assert.False(session.IsUsable(Start));
    }
}
