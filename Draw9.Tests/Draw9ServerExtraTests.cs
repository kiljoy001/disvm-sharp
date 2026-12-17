using Draw9;

namespace Draw9.Tests;

public sealed class Draw9ServerExtraTests
{
    private sealed class MinimalTarget : Draw9Target
    {
        public override int Visible() => 0;
    }

    [Fact]
    public void Server_validates_dimensions_and_finds_and_removes_sessions()
    {
        Assert.Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Server(0, 10)).ParamName);
        Assert.Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Server(10, 0)).ParamName);
        Assert.Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Server(-1, 10)).ParamName);
        Assert.Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => new Draw9Server(10, -1)).ParamName);

        var custom = new MinimalTarget();
        var server = new Draw9Server(12, 8, () => custom);
        var privateSession = server.NewSession("Player", false);
        Assert.Equal("Player", privateSession.Name);
        Assert.False(privateSession.IsScreen);
        Assert.Same(custom, privateSession.Target);
        Assert.Single(server.Sessions);
        Assert.Same(privateSession, server.Find("Player"));
        Assert.Null(server.Find("player"));

        var shared = server.NewSession("screen", true);
        Assert.True(shared.IsScreen);
        Assert.Same(server.Screen, shared.Target);
        Assert.Equal(2, server.Sessions.Count);

        var unnamed = server.NewSession(null!, false);
        Assert.Equal("", unnamed.Name);

        var plain = new Draw9Server(5, 5);
        var plainSession = plain.NewSession("plain", false);
        Assert.IsType<Draw9MemoryTarget>(plainSession.Target);

        Assert.True(server.Remove(privateSession));
        Assert.False(server.Remove(privateSession));
        Assert.Null(server.Find("Player"));
    }

    [Fact]
    public void Session_execute_counts_only_success_and_snapshot_counts()
    {
        var target = new MinimalTarget();
        var server = new Draw9Server(4, 4, () => target);
        var session = server.NewSession("s", false);
        var b = new Draw9Buffer();
        Draw9Codec.EncodeVisible(b);
        Assert.Equal(0, session.Execute(b.ToArray(), out var error));
        Assert.Null(error);
        Assert.Equal(1, session.Commands);
        Assert.True(session.LastExecuteMs >= 0);

        Assert.NotEqual(0, session.Execute(new byte[] { 0xFF }, out error));
        Assert.Equal("unknown command", error);
        Assert.Equal(1, session.Commands);
        Assert.Null(session.Snapshot(out int w, out int h));
        Assert.Equal(0, w);
        Assert.Equal(0, h);
        Assert.Equal(0, session.Snaps);

        var mem = Draw9MemoryTarget.Create(3, 2);
        var memServer = new Draw9Server(3, 2, () => mem);
        var memSession = memServer.NewSession("mem", false);
        Assert.NotNull(memSession.Snapshot(out w, out h));
        Assert.Equal(3, w);
        Assert.Equal(2, h);
        Assert.Equal(1, memSession.Snaps);
        Assert.NotNull(memSession.Snapshot(out _, out _));
        Assert.Equal(2, memSession.Snaps);

        var gpu = new Draw9WebGpuTarget(4, 3);
        var gpuServer = new Draw9Server(4, 3, () => gpu);
        var gpuSession = gpuServer.NewSession("gpu", false);
        Assert.NotNull(gpuSession.Snapshot(out w, out h));
        Assert.Equal(4, w);
        Assert.Equal(3, h);
        Assert.Equal(1, gpuSession.Snaps);

        var missing = new MinimalTarget();
        var missingSession = new Draw9Server(2, 2, () => missing).NewSession("x", false);
        Assert.Null(missingSession.Snapshot(out _, out _));
    }
}
