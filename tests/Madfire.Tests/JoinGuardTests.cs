using System.Net;
using Madfire.Core.Rooms;
using Madfire.Server;

namespace Madfire.Tests;

public sealed class JoinGuardTests
{
    private static readonly IPAddress Attacker = IPAddress.Parse("192.168.0.66");
    private static readonly IPAddress Player = IPAddress.Parse("192.168.0.10");
    private readonly ManualClock _clock = new();
    private readonly JoinGuard _guard;

    public JoinGuardTests() => _guard = new JoinGuard(_clock);

    private void Fail(int times)
    {
        for (var i = 0; i < times; i++)
            Assert.Equal(ErrorCodes.WrongPassword, CodeOf(Attacker, isCorrect: false));
    }

    private string CodeOf(IPAddress address, bool isCorrect) =>
        Assert.Throws<RoomException>(() => _guard.CheckPassword(address, () => isCorrect)).Code;

    private void AssertBlocked() =>
        Assert.Equal(ErrorCodes.TooManyAttempts, CodeOf(Attacker, isCorrect: true));

    [Fact]
    public void Blocks_only_the_address_that_keeps_failing()
    {
        Fail(JoinGuard.FreeAttempts);
        AssertBlocked();
        _guard.CheckPassword(Player, () => true);
    }

    [Fact]
    public void Wait_grows_with_each_new_failure()
    {
        Fail(JoinGuard.FreeAttempts);
        _clock.Advance(TimeSpan.FromSeconds(2));
        Fail(1);
        _clock.Advance(TimeSpan.FromSeconds(2));
        AssertBlocked();
        _clock.Advance(TimeSpan.FromSeconds(2));
        Fail(1);
    }

    [Fact]
    public void Success_and_time_clear_the_count()
    {
        Fail(JoinGuard.FreeAttempts - 1);
        _guard.CheckPassword(Attacker, () => true);
        Fail(JoinGuard.FreeAttempts - 1);
        _clock.Advance(TimeSpan.FromMinutes(6));
        Fail(JoinGuard.FreeAttempts - 1);
    }

    [Fact]
    public void Limits_connections_that_never_join()
    {
        for (var i = 0; i < JoinGuard.MaxWaitingPerAddress; i++)
            Assert.True(_guard.TryWait(Attacker));
        Assert.False(_guard.TryWait(Attacker));
        Assert.True(_guard.TryWait(Player));
        _guard.StopWaiting(Attacker);
        Assert.True(_guard.TryWait(Attacker));
    }
}
