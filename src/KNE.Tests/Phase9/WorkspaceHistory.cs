// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    internal Func<Task<string?>>? PickSnapshotProject { get; init; }

    private async Task HistoryAsync(SettingsSheet parent)
    {
        if (await (PickSnapshotProject?.Invoke() ?? workspace.ShellSnapshotProjectAsync()) is not {} path) return;
        string title = await workspace.SnapshotTitleAsync(path);
        var store = workspace.ShellHistory;
        var versions = await Task.Run(()=>store.List(path,"history"));
        string? command = null;
        var sheet = new HistorySheet(title,versions.Select(s=>new SavedVersion(s.Label,
            s.Manifest.Files.Select(f=>f.Path).ToArray())).ToArray(),parent.Colors,action=>command=action);
        var scale = Host.Panel.View.Projection.Scale;
        using var child = Host.OpenModal(sheet,new((int)((MinimumDialog?620:850)*scale),
            (int)((MinimumDialog?400:550)*scale),96*scale),620,400);
        await RunModalAsync(child,parent,"versionsOpen",async () =>
        {
            if (command == "close") return true;
            if (command != "restore" || sheet.Selected<0) return false;
            command = null;
            // Bind the user's confirmation to this archive, not the current
            // index of a list that could have changed on disk between clicks.
            var snapshot = versions[sheet.Selected];
            string? answer = null;
            var question = new ConfirmRestoreSheet(sheet.Colors,value=>answer=value) { NextFocus="no" };
            using (var confirmation = child.OpenModal(question,new((int)(470*scale),(int)(148*scale),96*scale),470,148))
                await RunModalAsync(confirmation,sheet,"restore",()=>Task.FromResult(answer!=null));

            if (answer=="yes" && !workspace.ShellClosed)
            {
                child.Enabled = ()=>false;
                try
                {
                    if (await workspace.RestoreWorkspaceAsync(path,snapshot))
                    {
                        parent.Status = "Версия восстановлена.";
                        return true;
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                { sheet.Status = "Откат не выполнен: "+e.Message; }
                finally { child.Enabled = ()=>ReferenceEquals(Modal,child); }
            }
            child.Panel.Layout();
            return false;
        });
    }
}
#endif
