// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.Player.UI;
using KNE.Plugins.Sdk;

namespace KNE;

// One player-side registry per worker lifetime. Only the screen ID travels
// via IPC. All controls, editors and UI callbacks stay on the video thread.
internal sealed class GameScreenSession : IAsyncDisposable
{
    private readonly PluginHost host;
    private readonly ExtensionSession session;
    private string? id;
    internal GameExtensionView? View { get; private set; }

    // The scene builder validates screen references even after dismissal.
    // These screens draw only in the modal pass, never in the scene layer.
    internal ImmutableDictionary<string,ImmutableArray<Draw>> Screens { get; }

    private GameScreenSession(PluginHost host,ExtensionSession session)
    {
        (this.host,this.session)=(host,session);
        Screens=session.EditorRegistrations.Where(c=>c.Kind==ExtensionKind.GameScreen)
            .ToImmutableDictionary(c=>c.Id,_=>ImmutableArray<Draw>.Empty);
    }

    internal static async Task<GameScreenSession> StartAsync(ProjectInfo project,CancellationToken token)
    {
        GameExtensionProfile.Demand(project,EngineLaunch.PluginsEnabled,token);
        var host=new PluginHost(project.Path,false,new object(),project.PluginSandboxMode,
            project.DisabledApplicationPlugins,project.Engine.Security,playerSurface:true);
        try { return new(host,await GameExtensionProfile.OpenAsync(host,project,token)); }
        catch { await host.DisposeAsync(); throw; }
    }

    internal async Task ShowAsync(string screen,CancellationToken token)
    {
        var entry=session.Screen(screen);
        string title=entry.Title ?? screen;
        GameExtensionView next;
        if (entry.View==ViewMode.Lidara)
            next=new(title,[],await session.ComponentAsync(screen,token));
        else
        {
            var fields=await session.DescribeAsync(screen,token);
            next=new(title,fields.Select(i=>new GameField(i.Id,i.Kind switch
            {
                ViewItemKind.Input => "edit", ViewItemKind.Action => "button", _ => "text"
            },i.Text,i.Enabled)).ToArray());
        }
        token.ThrowIfCancellationRequested();
        id=screen;
        View=next;
    }

    internal async Task InvokeAsync(string action,CancellationToken token)
    {
        if (View is not {} view || id is not {} screen || !action.StartsWith("field/",StringComparison.Ordinal)) return;
        var data=JsonSerializer.SerializeToElement(new {itemId=action[6..],values=view.Values()});
        await session.InvokeAsync(ExtensionKind.GameScreen,screen,"invoke",data,token);
        if (View==view) await ShowAsync(screen,token);
    }

    internal Task<GameCheckpoint> CaptureAsync(GameCheckpoint point,CancellationToken token) =>
        session.CaptureCheckpointAsync(point,token);

    // Worker owns unknown IDs. Reimport only this role's snapshots so the
    // player's next save cannot overwrite a more recent block update.
    internal Task RestoreAsync(GameCheckpoint point,CancellationToken token) =>
        session.RestoreSnapshotsAsync(point,false,token);

    internal void Close(LidaraPage page)
    {
        id=null;
        View=null;
        page.DetachExtension();
    }

    public ValueTask DisposeAsync() => host.DisposeAsync();
}
