// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using Xunit;

namespace KNE.Player.Native.Tests;

public sealed class TriggerSessionTests
{
    private static StorySession Open(string nodes, string? target = null)
    {
        string source = $$"""
            {"Version":1,"FunctionName":"chapter","Nodes":[
              {"Id":"start","Kind":"Start","Next":"speed"},
              {"Id":"speed","Kind":"SetDialogueSpeed","Amount":0,"Next":"event"},
              {{nodes}},
              {"Id":"result","Kind":"Dialogue","Text":"Result","Next":"end"},
              {"Id":"end","Kind":"End"}
            ]}
            """;
        var project = new GameProject(Path.Combine(AppContext.BaseDirectory, "fixture"),
            new("game/scenes/chapter.knegraph", source, 1, target, "chapter", target == null));
        var session = new StorySession(project, _ => throw new InvalidOperationException(), null, null);
        session.Execute("prepare_opening", 0, null, 0);
        return session;
    }

    [Theory]
    [InlineData("TriggerKey","key","E","")]
    [InlineData("TriggerCombination","key","Ctrl+E","")]
    [InlineData("TriggerSequence","sequence","A,B","")]
    [InlineData("TriggerButton","button","","next")]
    [InlineData("TriggerHotspot","hotspot","","")]
    [InlineData("TriggerPointerMove","pointer_move","","")]
    [InlineData("TriggerPointerEnterZone","pointer_enter_zone","","")]
    [InlineData("TriggerPointerLeave","pointer_leave","","")]
    [InlineData("TriggerDoubleClick","double_click","","left",100d)]
    [InlineData("TriggerLongPress","long_press","E","",5d)]
    [InlineData("TriggerWheel","wheel","","up")]
    [InlineData("TriggerResize","resize","","finished")]
    [InlineData("TriggerFocus","focus","","lost")]
    [InlineData("TriggerClipboard","clipboard","","copy")]
    [InlineData("TriggerGesture","gesture","circle","left")]
    [InlineData("TriggerTextClosed","text_closed","","")]
    public void ConnectedEventAndCheckpoint(string node, string kind, string keys, string button, double? seconds = null)
    {
        var spec = new TriggerData { Kind = kind, Keys = keys, Button = button };
        string nodes = $$"""
            {"Id":"event","Kind":"{{node}}","Trigger":{{JsonSerializer.Serialize(spec)}},"Next":"result"}
            """;
        using var session = Open(nodes);
        StorySnapshot waiting = session.Execute("start", 0, null, 0).Story;
        Assert.Equal("wait", waiting.Kind);
        Assert.Equal(kind, Assert.Single(waiting.Triggers).Kind);
        var signal = StorySession.Encode(new(kind, keys, button, 20, 20, Elapsed: seconds));
        var frame = session.Execute("trigger", 0, signal, 0).Story;
        Assert.Equal("Result", frame.Text);
        Assert.Empty(frame.Triggers);
        var saved = session.Capture();
        Assert.Equal("trigger", Assert.Single(saved.History).Kind);
        using var restored = Open(nodes);
        Assert.Equal(frame.Text, restored.Restore(saved).Story.Text);
    }

    [Theory]
    [InlineData("screen:custom/start")]
    [InlineData("choice:2")]
    [InlineData("input_submit")]
    [InlineData("save")]
    public void UnreachableButtonsExplainTheWait(string id)
    {
        var error = Assert.Throws<UnsupportedProjectException>(() => Open($$"""
            {"Id":"event","Kind":"TriggerButton","Trigger":{"Kind":"button","Button":"{{id}}"},"Next":"result"}
            """));
        Assert.Contains("chapter.knegraph",error.Message);
        Assert.Contains("event",error.Message);
        Assert.Contains(id,error.Message);
    }

    [Fact]
    public void OneShotSubscriptionRestoresOriginalPresentation()
    {
        using var session = Open("""
            {"Id":"event","Kind":"Dialogue","Text":"Original","Next":"result"},
            {"Id":"key","Kind":"TriggerKey","Trigger":{"Kind":"key","Keys":"E","Once":true},"Next":"branch"},
            {"Id":"branch","Kind":"Dialogue","Text":"Event","Next":"return"},
            {"Id":"return","Kind":"End","EndAction":"Return"}
            """);
        var first = session.Execute("start", 0, null, 0).Story;
        Assert.Single(first.Triggers);
        var branch = session.Execute("trigger", 0, StorySession.Encode(new("key","E")), 0).Story;
        Assert.Equal("Event", branch.Text);
        var resumed = session.Execute("advance", 0, null, 0).Story;
        Assert.Equal("Original", resumed.Text);
        Assert.Equal(first.PresentationId, resumed.PresentationId);
        Assert.Empty(resumed.Triggers);
    }

    [Fact]
    public void ClosingDialogueIsRecordedOnlyOnce()
    {
        const string nodes = """
            {"Id":"event","Kind":"Dialogue","Text":"Before","Next":"close"},
            {"Id":"close","Kind":"TriggerTextClosed","Trigger":{"Kind":"text_closed"},"Next":"result"}
            """;
        using var session = Open(nodes);
        session.Execute("start", 0, null, 0);
        Assert.Equal("Result", session.Execute("advance", 0, null, 0).Story.Text);
        var point = session.Capture();
        Assert.Equal(["advance","trigger"], point.History.Select(a => a.Kind));
        using var restored = Open(nodes);
        Assert.Equal("Result", restored.Restore(point).Story.Text);
    }

    [Fact]
    public void FrameSeekCannotInventAnEvent()
    {
        using var session = Open("""
            {"Id":"event","Kind":"TriggerKey","Trigger":{"Kind":"key","Keys":"E"},"Next":"result"}
            """, "result");
        Assert.Equal("wait", session.Execute("start", 0, null, 0).Story.Kind);
        Assert.Null(session.PreviewStatus);
        Assert.Equal("Result", session.Execute("trigger", 0, StorySession.Encode(new("key","E")), 0).Story.Text);
        Assert.Contains("result",session.PreviewStatus);
    }
}
