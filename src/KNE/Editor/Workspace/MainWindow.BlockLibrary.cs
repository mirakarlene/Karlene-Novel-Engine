// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Input;

namespace KNE;

public partial class MainWindow
{
    private void SceneEditor_BlockLibraryRequested(object? sender, EventArgs e)
    {
        if (busy || closed || ActiveEditor.Document?.Graph == null) return;
        BlockLibraryOverlay.Visibility = Visibility.Visible; ProjectPanel.IsEnabled = false;
        LibraryView.AnimateVisualLua = settings.Editor.LuaLibraryMotion;
        LibraryView.Open(kind => ShaderLibrary.IsShader(kind) && ActiveEditor.Document?.Graph is { IsShader: false, IsVisualLua: false } || ActiveEditor.CanAddBlock(kind),
            ActiveEditor.Document.Graph.IsVisualLua, ActiveEditor.GetBlockUnavailableReason);
    }
    private void CloseBlockLibrary()
    {
        LibraryView.SetLuaMotion(false);
        BlockLibraryOverlay.Visibility = Visibility.Collapsed;
        if (!closed) { ProjectPanel.IsEnabled = !busy; ActiveEditor.FocusAddBlock(); }
    }
    private async void Library_BlockSelected(object? sender, BlockDefinition entry)
    {
        try
        {
            if (ShaderLibrary.IsShader(entry.Kind) && entry.Kind != ScriptNodeKind.ShaderContainer && ActiveEditor.Document?.Graph?.IsShader != true)
            {
                var warning = new Window { Owner = this, Title = "Шейдерная блок-схема", Width = 480, Height = 220, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                var body = new System.Windows.Controls.StackPanel { Margin = new Thickness(24) };
                body.Children.Add(new System.Windows.Controls.TextBlock { Text = "Этот блок работает в файле .kneshader. Нажмите «Создать файл» и выберите формат «Шейдерная схема» (.kneshader).", TextWrapping = TextWrapping.Wrap, FontSize = 16 });
                var close = new System.Windows.Controls.Button { Content = "Понятно", Margin = new Thickness(0, 20, 0, 0), IsDefault = true, IsCancel = true }; close.Click += (_, _) => warning.Close(); body.Children.Add(close); warning.Content = body; EditorTheme.Apply(warning, settings.Theme); warning.ShowDialog(); return;
            }
            ActiveEditor.AddBlock(entry); CloseBlockLibrary();
            Task recordUse = LibraryView.RecordUseAsync(entry);
            if (entry.Kind == ScriptNodeKind.Script) SceneEditor_ProjectScriptRequested(ActiveEditor, EventArgs.Empty);
            await recordUse;
        }
        catch (Exception error) { OperationStatus.Text = "Блок не добавлен: " + error.Message; }
    }
    private void Library_CloseRequested(object? sender, EventArgs e) => CloseBlockLibrary();
    private void BlockLibraryBackdrop_Click(object sender, MouseButtonEventArgs e) { CloseBlockLibrary(); e.Handled = true; }
    private void BlockLibraryPanel_Click(object sender, MouseButtonEventArgs e) => e.Handled = true;
    private async void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && BlockLibraryOverlay.Visibility == Visibility.Visible) { CloseBlockLibrary(); e.Handled = true; }
        if (e.Handled || BlockLibraryOverlay.Visibility == Visibility.Visible) return;
        if (SessionClock.IsOnBreak) { e.Handled = !BreakOverlay.IsKeyboardFocusWithin; return; }
        string? action = EditorHotkeys.Match(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, settings.Hotkeys);
        if (action == null || action is "file.save" || action.StartsWith("edit.") || action is "blocks.search" or "blocks.delete" or "blocks.duplicate") return;
        e.Handled = true;
        await ExecuteWorkspaceActionAsync(action);
    }
}
