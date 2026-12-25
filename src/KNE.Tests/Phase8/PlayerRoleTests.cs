// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Threading.Channels;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase8;

// No Application or HWND. The role must live exactly as long as its host,
// including asynchronous cleanup after the editor or the game closes first.
public sealed class PlayerRoleTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData("close")]
    [InlineData(null)]
    public async Task EditorExitDuringLoadCancelsBeforeAdoption(string? command)
    {
        var host = new Host();
        using var input = new Pipe();
        var loading = Signal();
        var role = new PlayerRoles(host.OpenAsync).RunPlaytestAsync(async token =>
        {
            loading.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }, input, UnexpectedReady, default);

        await loading.Task.WaitAsync(Limit);
        input.Send("performance");
        input.Send("clear-cache");
        input.Send(command);
        await role.WaitAsync(Limit);
        Assert.Null(host.Launch);
        Assert.Equal(0, host.Closes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoReadyOrShutdownUntilCancelledOpeningReleases(bool cancellable)
    {
        using var project = new CompatibilityProject("A");
        var launch = new PlayerLaunch(await project.LoadAsync(), "10,20,800,600");
        using var input = new Pipe();
        var host = new Host { Cancellable = cancellable };
        var role = new PlayerRoles(host.OpenAsync).RunPlaytestAsync(_ => Task.FromResult(launch), input, UnexpectedReady, default);
        await host.Opening.Task.WaitAsync(Limit);
        input.Send("close");
        await host.Closing.Task.WaitAsync(Limit);
        Assert.False(role.IsCompleted);
        host.Released.SetResult();
        await role.WaitAsync(Limit);
        Assert.Same(launch, host.Launch);
        Assert.Equal(1, host.Closes);
    }

    [Fact]
    public async Task HostCreatedAfterCancellationIsReleasedWithoutShowing()
    {
        using var project = new CompatibilityProject("A");
        var launch = new PlayerLaunch(await project.LoadAsync());
        var host = new Host { Creation = Signal() };
        using var input = new Pipe();
        using var cancel = new CancellationTokenSource();
        var role = new PlayerRoles(host.OpenAsync).RunPlaytestAsync(_ => Task.FromResult(launch), input, UnexpectedReady, cancel.Token);
        Assert.Same(launch, host.Launch);
        cancel.Cancel();
        host.Creation.SetResult();
        await host.Closing.Task.WaitAsync(Limit);
        Assert.False(host.Opening.Task.IsCompleted);
        host.Released.SetResult();
        await role.WaitAsync(Limit);
        Assert.Equal(1, host.Closes);
    }

    [Fact]
    public async Task EarlyRequestsReachTheOwnerWithoutWaitingForAnotherLine()
    {
        using var project = new CompatibilityProject("A");
        var launch = new PlayerLaunch(await project.LoadAsync());
        using var input = new Pipe();
        var host = new Host();
        var load = new TaskCompletionSource<PlayerLaunch>(TaskCreationOptions.RunContinuationsAsynchronously);
        input.Send("clear-cache");
        input.Send("performance");
        input.Send("clear-cache");
        var role = new PlayerRoles(host.OpenAsync).RunPlaytestAsync(_ => load.Task, input, UnexpectedReady, default);
        load.SetResult(launch);
        await host.Reloaded.Task.WaitAsync(Limit);
        Assert.Equal(new[] { "clear-cache", "performance" }, host.Commands);
        input.Send("close");
        input.Send("close");
        await host.Closing.Task.WaitAsync(Limit);
        host.Released.SetResult();
        await role.WaitAsync(Limit);
        Assert.Equal(1, host.Closes);
    }

    [Fact]
    public async Task ReadyThenCommandsAndEofWaitForFinalOwner()
    {
        using var project = new CompatibilityProject("A");
        var launch = new PlayerLaunch(await project.LoadAsync(), "0,0,1280,720");
        var host = new Host();
        using var input = new Pipe();
        var ready = Signal();
        var role = new PlayerRoles(host.OpenAsync).RunPlaytestAsync(_ => Task.FromResult(launch), input, ready.SetResult, default);
        await host.Opening.Task.WaitAsync(Limit);
        Assert.False(ready.Task.IsCompleted);
        host.Shown.SetResult();
        await ready.Task.WaitAsync(Limit);
        input.Send("performance");
        input.Send("unknown");
        input.Send("clear-cache");
        input.Send(null);
        await host.Closing.Task.WaitAsync(Limit);
        Assert.Equal(new[] { "performance", "clear-cache" }, host.Commands);
        Assert.False(role.IsCompleted);
        host.Released.SetResult();
        await role.WaitAsync(Limit);
        Assert.Equal(1, host.Closes);
    }

    [Fact]
    public async Task PlayerExitDrainsEvenWhenSystemReadIgnoresCancellation()
    {
        using var project = new CompatibilityProject("A");
        var launch = new PlayerLaunch(await project.LoadAsync());
        var host = new Host();
        using var input = new Pipe();
        var ready = Signal();
        host.Shown.SetResult();
        var role = new PlayerRoles(host.OpenAsync).RunPlaytestAsync(_ => Task.FromResult(launch), input, ready.SetResult, default);
        await ready.Task.WaitAsync(Limit);
        host.Released.SetResult();
        await role.WaitAsync(Limit);
        input.Send("performance");
        Assert.Empty(host.Commands);
        Assert.Equal(0, host.Closes);
    }

    [Fact]
    public async Task UnsupportedOperationAfterStartClosesAndWaitsWithoutReplay()
    {
        var host = new Host();
        var game = new ReviewedGame("A-min", GameFeature.Dialogue | GameFeature.Menu | GameFeature.Choice);
        await game.RequireAsync(GameFeature.Choice, host);
        Assert.Equal(0, host.Closes);
        var failure = game.RequireAsync(GameFeature.Video, host).AsTask();
        await host.Closing.Task.WaitAsync(Limit);
        Assert.False(failure.IsCompleted);
        host.Released.SetResult();
        var error = await Assert.ThrowsAsync<PlayerShellException>(() => failure.WaitAsync(Limit));
        Assert.Contains("Video", error.Message);
        Assert.Equal(1, host.Closes);
    }

    [Fact]
    public async Task StartupErrorSurvivesDelayedCleanup()
    {
        using var project = new CompatibilityProject("A");
        var launch = new PlayerLaunch(await project.LoadAsync());
        var host = new Host();
        using var input = new Pipe();
        var role = new PlayerRoles(host.OpenAsync).RunPlaytestAsync(_ => Task.FromResult(launch), input, UnexpectedReady, default);
        var failure = new IOException("opening");
        host.Shown.SetException(failure);
        await host.Closing.Task.WaitAsync(Limit);
        Assert.False(role.IsCompleted);
        host.Released.SetResult();
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => role.WaitAsync(Limit)));
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void UnexpectedReady() => throw new InvalidOperationException("Unexpected ready");

    private sealed class Pipe : TextReader
    {
        private readonly Channel<string?> lines = Channel.CreateUnbounded<string?>();
        public void Send(string? line) => Assert.True(lines.Writer.TryWrite(line));
        public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => lines.Reader.ReadAsync();
        protected override void Dispose(bool disposing)
        {
            lines.Writer.TryWrite(null);
            base.Dispose(disposing);
        }
    }

    private sealed class Host : IPlayerHost
    {
        internal readonly TaskCompletionSource Opening = Signal(), Shown = Signal(), Closing = Signal(), Released = Signal();
        internal readonly List<string> Commands = [];
        internal PlayerLaunch? Launch;
        internal TaskCompletionSource? Creation;
        internal bool Cancellable = true;
        internal int Closes;
        internal readonly TaskCompletionSource Reloaded = Signal();

        public async ValueTask<IPlayerHost> OpenAsync(PlayerLaunch launch, CancellationToken token)
        {
            Assert.Null(Launch);
            Launch = launch;
            if (Creation != null) await Creation.Task;
            return this;
        }
        public Task ShowAsync(CancellationToken token)
        {
            Opening.SetResult();
            return Cancellable ? Shown.Task.WaitAsync(token) : Shown.Task;
        }
        public Task WhenReleased => Released.Task;
        public Task CloseAsync()
        {
            Closes++;
            Closing.SetResult();
            Shown.TrySetResult();
            return Task.CompletedTask;
        }
        public void ReloadPerformanceSettings() { Commands.Add("performance"); Reloaded.TrySetResult(); }
        public void ClearResourceCache() => Commands.Add("clear-cache");
    }
}
