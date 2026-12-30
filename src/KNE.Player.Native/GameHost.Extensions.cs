// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using KNE.Plugins.Sdk;
using KNE.Player.UI;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private ExtensionSession? gameModules;
    private JsonElement? beforeScreen;
    private GameExtensionView? extensionView;
    private TaskCompletionSource<string>? extensionAction;

    private async Task<SessionCheckpoint> CapturePlayer(SessionCheckpoint point,CancellationToken token) =>
        gameModules==null ? point : point with { State=await gameModules.CaptureAsync(point.State,token) };

    private async Task<SystemReply> OpenScreen(SystemCall call,CancellationToken token)
    {
        if (gameModules==null || call.Arguments.GetArrayLength()!=1 || call.Arguments[0].GetString() is not {} id)
            return SystemReply.Failure("Экран SDK v2 недоступен.");
        // The worker captures rollback before executing the turn. Match that
        // boundary even when a nested screen alters player state during IPC.
        beforeScreen??=await gameModules.CaptureAsync(JsonElement.Parse("{}"),token);
        var entry=gameModules.Screen(id);
        var title=entry.Title??entry.Id;
        try
        {
            // The worker is suspended in a system request. No ticks, shortcuts
            // or scene actions may pass through the modal until it releases focus.
            while (true)
            {
                if (entry.View==ViewMode.Lidara)
                    extensionView=new(title,[],await gameModules.ComponentAsync(id,token));
                else
                {
                    var fields=await gameModules.DescribeAsync(id,token);
                    extensionView=new(title,fields.Select(i=>new GameField(i.Id,i.Kind switch
                    {
                        ViewItemKind.Input=>"edit", ViewItemKind.Action=>"button", _=>"text"
                    },i.Text,i.Enabled)).ToArray());
                }
                extensionAction=new(TaskCreationOptions.RunContinuationsAsynchronously);
                pump.BeginInputScope();
                ready=true;
                Paint();
                // A preview can reach this blocking call before its first line.
                // Attach the surface now, otherwise the editor waits for ready
                // while the script waits for input in the hidden window.
                if (project.Draft!=null) AnnounceOutput();
                var action=await extensionAction.Task.WaitAsync(token);
                ready=false;
                if (action=="back") return SystemReply.From(true);
                if (action.StartsWith("field/",StringComparison.Ordinal))
                {
                    var data=JsonSerializer.SerializeToElement(new {itemId=action[6..],values=extensionView.Values()});
                    await gameModules.InvokeAsync(ExtensionKind.GameScreen,id,"invoke",data,token);
                }
            }
        }
        finally
        {
            ready=false;
            extensionView=null;
            extensionAction=null;
            ReleaseDocument();
            menu.DetachExtension();
            pump.BeginInputScope();
        }
    }

    private async Task AuthorizeGame(ExtensionCatalog player,ExtensionCatalog worker,string folder,CancellationToken token)
    {
        async Task<bool> Ask(ExtensionRequest request,bool trust)
        {
            string message=trust
                ? project.Window.Title+"\nКод C# выполняется с правами текущего пользователя. Доверяйте только знакомому автору.\n"+request.Source
                : request.Description;
            var pages=menu.ExtensionPrompts(trust?"Доверять игре?":"Права расширения",message,
                trust?"Доверять":"Разрешить",theme);
            if (verification!=null) throw new InvalidOperationException("Стенд не выдаёт разрешения расширениям.");
            foreach (var items in pages)
            {
                if (!await AskOnOwner(token,items)) return false;
            }
            return true;
        }
        await ExtensionCatalog.AuthorizeAsync([player,worker],new(folder,project.SaveIdentity),Ask,true,token,
            project.RevisionId+"|"+Installation.Manifest?.Version+"|"+Installation.Manifest?.ContentRevision);
    }

    private async Task<ExtensionCatalog> PrepareModules(ExtensionCatalog player,ExtensionCatalog worker,CancellationToken token)
    {
        if (controlled)
        {
            // The editor already prompted before creating the preview process.
            // Exported games never consult a development launch ticket.
            var grants=JsonSerializer.Deserialize<Dictionary<string,string>[]>(
                Environment.GetEnvironmentVariable("KNE_EDITOR_EXTENSIONS")??"null");
            if (grants is not [var ui,var logic]) throw new InvalidDataException("Нет допуска редактора.");
            player.Accept(ui);
            worker.Accept(logic);
        }
        else
        {
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KNE","player-sdk-v2");
            await AuthorizeGame(player,worker,folder,token);
        }
        gameModules=await player.StartAsync(token);
        return worker;
    }
}
