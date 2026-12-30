// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using KNE.Editing;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using Host = KNE.Editor.Sdl.EditorSurface<KNE.Workspace,KNE.Artwork>;
using Key = KNE.Graphics.Sdl.PhysicalKey;

namespace KNE;

internal static partial class EditorHotkeys
{
    [Flags] internal enum ModifierKeys { None=0, Control=1, Alt=2, Shift=4, Windows=8 }

    internal static Dictionary<(Key,ModifierKeys),string> Lookup(Dictionary<string,string> profile)=>
        Actions.SelectMany(a=>Keys(a,profile).Split(';',StringSplitOptions.RemoveEmptyEntries)
            .Select(chord=>(Key:Parse(chord),a.Id))).ToDictionary(item=>item.Key,item=>item.Id);

    internal static (Key,ModifierKeys) Translate(WindowInput input)
    {
        var key = TriggerKeys.Physical(input);
        ModifierKeys modifiers = (input.Control ? ModifierKeys.Control : 0) |
            (input.Shift ? ModifierKeys.Shift : 0) | (input.Alt ? ModifierKeys.Alt : 0) |
            (input.Win ? ModifierKeys.Windows : 0);
        return (key,modifiers);
    }
}

internal sealed partial class Workspace
{
    private Dictionary<(Key,EditorHotkeys.ModifierKeys),string> shortcuts=EditorHotkeys.Lookup([]);

    private void Shortcuts(SettingsBinding parent)
    {
        var draft=new HotkeyDraft(EditorHotkeys.Actions.Select(a=>new ShortcutAction(a.Id,a.Category,a.Title,a.DefaultKeys)).ToArray(),
            parent.Keys,EditorHotkeys.Validate);
        string? command=null;
        var sheet=new HotkeySheet(draft,parent.Sheet.Colors,id=>command=id);
        Dialog(sheet,850,600,620,420,Apply,Record,()=>command);

        bool Record(WindowInput e)
        {
            if (e.Action!=WindowAction.Key || draft.Recording==null || e.Key is WindowKey.Escape or WindowKey.Tab) return false;
            if (!e.Repeat && e.ScanCode is not (>=224 and <=231))
            {
                var (key,mods)=EditorHotkeys.Translate(e);
                draft.Capture(()=>EditorHotkeys.Format(key,mods));
                command="redraw";
            }
            return true;
        }

        bool Apply(string action,Host child)
        {
            command=null;
            if (action=="reject") return true;
            if (action=="accept") { parent.Keys=draft.Snapshot(); return true; }
            if (action=="redraw") return false;
            try
            {
                const string filter="Профиль клавиш (*.json)|*.json";
                if (action=="export" && PickFile(child.Handle,"Экспорт",filter,"kne-hotkeys.json") is {} path)
                    File.WriteAllText(path,EditorHotkeys.Export(draft.Snapshot()));
                if (action=="import" && PickFile(child.Handle,"Импорт",filter) is {} source)
                {
                    if (new FileInfo(source).Length>32768) throw new InvalidDataException("Профиль больше 32 КБ.");
                    draft.Import(EditorHotkeys.Import(File.ReadAllText(source)));
                }
            }
            catch(Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            { sheet.Error=e.Message; }
            return false;
        }
    }

    private bool Shortcut(WindowInput input)
    {
        var graph=Panel.Graph as GraphSession;
        bool canvas=graph!=null && !Panel.Typing && Panel.Focused==null;
        // Never reinterpret cut or a field's navigation keys as graph commands.
        if (Panel.Typing && input.Control && input.Shortcut=='X') return false;
        var action=shortcuts.GetValueOrDefault(EditorHotkeys.Translate(input));
        if (action==null)
        {
            // Suppress hardcoded defaults in the shared test host once remapped.
            return (canvas && input.Key is WindowKey.Delete or WindowKey.Tab) ||
                ((canvas || Panel.InCode) && input.Control && input.Shortcut is 'C' or 'V' or 'Y' or 'Z');
        }
        if (session.Project==null && action is not ("file.open" or "general.settings" or "general.help")) return false;
        var id=Panel.Code?.Id;
        if (action.StartsWith("blocks.") && !canvas) return false;
        if (action.StartsWith("edit.") && !canvas)
        {
            if (!Panel.Typing) return false;
            Panel.Key(action switch
            {
                "edit.copy"=>UiKey.Copy,"edit.paste"=>UiKey.Paste,"edit.undo"=>UiKey.Undo,_=>UiKey.Redo
            },clipboard:window.Clipboard);
            window.Refresh();
            return true;
        }
        if (input.Repeat) return true;
        Queue(()=>
        {
            switch(action)
            {
                case "blocks.search": case "blocks.library": graph!.ShowLibrary(action=="blocks.search"); break;
                case "blocks.delete": graph!.Delete(); break;
                case "edit.undo": case "edit.redo": graph!.History(action=="edit.redo"); break;
                case "blocks.duplicate": case "edit.copy": case "edit.paste": graph!.Transfer(action,window.Clipboard); break;
                case "file.save": Command("code.save",id); break;
                case "file.close":
                    if (Panel.Scenes!=null) Panel.ShowFiles();
                    else Command("dismiss",id??Panel.Testing??Panel.Debug?.Id??(Panel.ShowingAnalysis ? Panel.Analysis?.Id : null));
                    break;
                case "debug.test": Command("code.test",id); break;
                case "navigation.scenes": session.Select(null); Panel.ShowFiles(); Navigate(); break;
                default: Command(action,null); break;
            }
            Panel.Layout();
        });
        return true;
    }
}

internal sealed partial class GraphSession
{
    internal void Transfer(string action,IUiClipboard clipboard)
    {
        string? fragment=action=="edit.paste"?clipboard.Read():GraphEdits.Portable.Copy(graph,Canvas.Selection,out _);
        if (string.IsNullOrEmpty(fragment)) return;
        if (action=="edit.copy")
        {
            if (!clipboard.Write(fragment)) throw new IOException("Буфер обмена недоступен.");
            return;
        }
        var size=Canvas.View.Viewport.LogicalSize;
        var (x,y)=Canvas.View.Camera.ToLocal(size.Width/2,size.Height/2);
        var result=GraphEdits.Portable.Paste(graph,fragment,Capacity,action=="edit.paste"?new GraphPoint(x,y):null,
            node=>node.Height??136,_=>{});
        if (result==null) return;
        Change(()=>graph=result.Graph,true);
        Select(result.Selection.ToArray());
    }
}
