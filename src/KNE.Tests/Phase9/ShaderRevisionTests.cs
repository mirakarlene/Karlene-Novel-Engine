// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase2;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed class ShaderRevisionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReverseCompletionsAndLateFailureCannotPublish(bool fail)
    {
        using var lifetime=new CancellationTokenSource();
        var revisions=new ShaderPreviewRevision(lifetime.Token);
        var published=new List<string>();
        var pending=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Request(Task<string> task)=>revisions.RunAsync(_=>task,published.Add,e=>published.Add(e.Message));
        Task old=Request(pending.Task);
        await Request(Task.FromResult("latest"));
        if (fail) pending.SetException(new InvalidDataException("late"));
        else pending.SetResult("obsolete");
        await old;
        Assert.Equal("latest",Assert.Single(published));

        var next=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing=Request(next.Task);
        lifetime.Cancel();
        next.SetResult("closed");
        await closing;
        Assert.Equal("latest",Assert.Single(published));
    }

    [Fact]
    public async Task InvalidatingDuringDebounceRetiresPendingProgramImmediately()
    {
        var revisions=new ShaderPreviewRevision(default);
        var pending=new TaskCompletionSource<int>();
        var compile=revisions.RunAsync(_=>pending.Task,_=>Assert.Fail("stale program"),_=>Assert.Fail("late failure"));
        revisions.Invalidate();
        pending.SetResult(1);
        await compile;
    }

    [Fact]
    public void NestedDiagnosticSelectsTheOuterContainer()
    {
        using var copy=new CompatibilityProject("C");
        var graph=VisualScript.Parse(GraphBaselineTests.Input("nested.kneshader"));
        File.WriteAllText(Path.Combine(copy.Root,"game","negative.kneshader"),GraphBaselineTests.Input("loop.kneshader"));
        var error=Assert.Throws<InvalidDataException>(()=>ShaderGraphCompiler.Compile(graph,copy.Root));
        Assert.Equal("inner",ShaderPreviewRevision.Node(error));
        Assert.Equal(File.ReadAllText(Path.Combine(GraphBaselineTests.DirectoryPath,"Expected","loop.error.txt")),error.Message);
    }
}
