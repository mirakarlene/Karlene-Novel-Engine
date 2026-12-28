// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

// A non-null result represents an accepted dialog. A delete confirmation
// needs no text. Returning null from the prompt always cancels the command.
internal sealed record BrowserDialogResult(string Value = "");

public partial class MainWindow
{
    internal Dictionary<string,string> BrowserSources() =>
        OpenEditors.Where(e => e.Document != null).ToDictionary(e => e.Document!.FilePath,
            e => e.CaptureNavigationSource(),StringComparer.OrdinalIgnoreCase);

#if KNE_LIDARA_HOST
    // Transitional entry points for the SDL workspace. Keep tabs, file
    // policy, dialogs and editor lifetimes under the existing owner.
    internal Task<bool> OpenBrowserProjectAsync(string root) => OpenProjectAsync(root);
    internal ScriptEditor BrowserEditor => ActiveEditor;
    internal bool BrowserTable => settings.ProjectBrowserView == "table";
    internal bool BrowserLongNames => settings.ScrollLongProjectTreeNames;

    internal Task<string?> BrowserFileAsync(ProjectInfo owner,ProjectBrowserEntry entry,string action,
        Func<BrowserDialogResult?>? prompt)
    {
        if (closed || currentProject != owner) throw new OperationCanceledException();
        if (entry.File != null) return ExecuteFileActionAsync(entry.File,action,prompt);
        return PerformFolderActionAsync(entry,action);
    }

    internal Task BrowserSceneAsync(ProjectInfo owner, SceneNavigationNode node) =>
        currentProject == owner && !closed ? OpenNavigatedSceneAsync(node) : Task.CompletedTask;
#endif
}
