// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    private SettingsBinding? settings;
    internal BrowserHost? Modal { get; private set; }
    internal bool MinimumDialog { get; init; }

    private static (Key,ModifierKeys) Translate(WindowInput input)
    {
        // USB positions are invariant under a switch between RU and EN.
        var key = input.ScanCode switch
        {
            >= 4 and <= 29 => Key.A+(input.ScanCode-4),
            >= 30 and <= 38 => Key.D1+(input.ScanCode-30),
            39 => Key.D0,
            45 => Key.OemMinus,46 => Key.OemPlus,47 => Key.OemOpenBrackets,48 => Key.OemCloseBrackets,
            49 => Key.OemPipe,51 => Key.OemSemicolon,52 => Key.OemQuotes,53 => Key.OemTilde,
            54 => Key.OemComma,55 => Key.OemPeriod,56 => Key.OemQuestion,
            >= 58 and <= 69 => Key.F1+(input.ScanCode-58),
            >= 104 and <= 115 => Key.F13+(input.ScanCode-104),
            73 => Key.Insert,84 => Key.Divide,85 => Key.Multiply,86 => Key.Subtract,87 => Key.Add,
            >= 89 and <= 97 => Key.NumPad1+(input.ScanCode-89),
            98 => Key.NumPad0,99 => Key.Decimal,
            _ => Enum.TryParse<Key>(input.Key.ToString(),out var parsed) ? parsed : Key.None
        };
        ModifierKeys modifiers = (input.Control ? ModifierKeys.Control : 0) |
            (input.Shift ? ModifierKeys.Shift : 0) | (input.Alt ? ModifierKeys.Alt : 0) |
            (input.Win ? ModifierKeys.Windows : 0);
        return (key,modifiers);
    }

    internal Func<string[]?>? PickPlugins { get; init; }
    internal Func<string,string?>? NewPluginPath { get; init; }
    private static string? ChoosePluginPath(string extension)
    {
        var save = new SaveFileDialog { Title="Создать плагин", Filter=$"Плагин KNE (*{extension})|*{extension}",
            DefaultExt=extension,AddExtension=true,OverwritePrompt=false };
        return save.ShowDialog()==true ? save.FileName : null;
    }

    private async Task<bool> ConfirmPluginsAsync() =>
        await NoticeAsync(new("Перезагрузка плагинов",MainWindow.ReloadNotice,NoticeIcon.Warning,NoticeButtons.OkCancel),
            Host.Panel.Focused ?? "save")=="ok";

    private async Task SettingsAsync(string action,SettingsBinding draft)
    {
        // Finish dispatch of the initiating pointer-up before opening another
        // native window. Only one SDL pump may own the event queue at a time.
        await Task.Yield();
        if (disposed || workspace.ShellClosed) return;
        try
        {
            if (action == "back")
            {
                settings = null;
                Host.Panel.PresentForm(null);
                Host.Panel.Focus("general.settings");
                return;
            }
            if (action == "keysOpen") await ShortcutsAsync(draft);
            else if (action == "versionsOpen") await HistoryAsync(draft.Sheet);
            else if (action == "createPlugin")
            {
                if (draft.Sheet.Plugins!.Rows.Length >= ApplicationPluginFiles.MaximumCount)
                    draft.Sheet.Status = "Можно подключить не более 64 плагинов KNE.";
                else if (await LanguageAsync(draft) is (".cs" or ".lua") and var extension)
                    await draft.ExecuteAsync(extension);
            }
            else
            {
                await draft.ExecuteAsync(action);
                if (action == "save")
                {
                    Host.Panel.LongNames = workspace.BrowserLongNames;
                    Host.Binding.Model.Table = workspace.BrowserTable;
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        { draft.Sheet.Status = e.Message; }
        if (!disposed) Host.Panel.Layout();
    }

    private async Task<string?> LanguageAsync(SettingsBinding parent)
    {
        string? selected = null;
        var sheet = new PluginLanguageSheet(parent.Sheet.Colors,id=>selected=id){NextFocus=".cs"};
        var scale = Host.Panel.View.Projection.Scale;
        using var child = Host.OpenModal(sheet,new((int)(220*scale),(int)(82*scale),96*scale),220,82);
        await RunModalAsync(child,parent.Sheet,"createPlugin",()=>Task.FromResult(selected != null));
        return selected;
    }

    private async Task ShortcutsAsync(SettingsBinding parent)
    {
        var draft = new HotkeyDraft(EditorHotkeys.Actions.Select(a=>new ShortcutAction(a.Id,a.Category,a.Title,a.DefaultKeys)).ToArray(),
            parent.Keys,EditorHotkeys.Validate);
        var scale = Host.Panel.View.Projection.Scale;
        var view = new UiViewport((int)((MinimumDialog?620:850)*scale),(int)((MinimumDialog?420:600)*scale),96*scale);
        string? command = null;
        var sheet = new HotkeySheet(draft,parent.Sheet.Colors,id=>command=id);
        using var child = Host.OpenModal(sheet,view,620,420);
        child.ShellInput = input =>
        {
            if (command != null) return true;
            if (input.Action != WindowAction.Key || draft.Recording == null ||
                child.Panel.Focused?.StartsWith("bind/") != true || input.Key is WindowKey.Escape or WindowKey.Tab) return false;
            if (!input.Repeat && input.ScanCode is not (>=224 and <=231))
            {
                var (key,mods) = Translate(input);
                draft.Capture(()=>EditorHotkeys.Format(key,mods));
                child.Panel.Layout();
                child.Refresh();
            }
            return true;
        };
        await RunModalAsync(child,parent.Sheet,"keysOpen",async () =>
        {
            if (command == "reject") return true;
            if (command == "accept") { parent.Keys = draft.Snapshot(); return true; }
            if (command == null) return false;
            try { await ProfileFileAsync(command,draft); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            { sheet.Error = e.Message; }
            command = null;
            child.Panel.Layout();
            return false;
        });
    }

    private string? restoreAfterModal;

    private async Task RunModalAsync(BrowserHost child,FormSheet? parent,string opener,Func<Task<bool>> complete)
    {
        var previous = Modal;
        try
        {
            Modal = child;
            child.Enabled = ()=>ReferenceEquals(Modal,child);
            child.Draw();
            if (interactive) child.Visible(true);
            while (!disposed && !child.Closed && !workspace.ShellClosed)
            {
                if (useBreaks && workspace.SessionClock.IsOnBreak)
                {
                    await PauseModalAsync(child);
                    continue;
                }
                Host.Pump();
                child.Pump();
                if (child.Closed || await complete()) break;
                child.Draw();
                await Task.Delay(16);
            }
        }
        finally
        {
            // Restore nested dialogs in their owner. The workspace recreates
            // its toolbar after saving, so its focus must wait for SyncAsync.
            Modal = previous;
            if (parent!=null) parent.NextFocus = opener;
            else if (!disposed) restoreAfterModal = opener;
        }
    }

    private static async Task ProfileFileAsync(string action,HotkeyDraft draft)
    {
        const string filter = "Профиль клавиш (*.json)|*.json";
        if (action == "export")
        {
            var save = new SaveFileDialog { Filter=filter,FileName="kne-hotkeys.json" };
            if (save.ShowDialog()==true) await File.WriteAllTextAsync(save.FileName,EditorHotkeys.Export(draft.Snapshot()));
        }
        else if (action == "import")
        {
            var open = new OpenFileDialog { Filter=filter };
            if (open.ShowDialog()!=true) return;
            if (new FileInfo(open.FileName).Length>32768) throw new InvalidDataException("Профиль больше 32 КБ.");
            draft.Import(EditorHotkeys.Import(await File.ReadAllTextAsync(open.FileName)));
        }
    }
}
#endif
