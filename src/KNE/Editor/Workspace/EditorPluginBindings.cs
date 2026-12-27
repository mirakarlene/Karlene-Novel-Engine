// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

/// <summary>One project's v1 commands and view factories on the editor dispatcher.</summary>
internal sealed class EditorPluginBindings(Panel toolbar, TabControl tabs, Panel workspace,
    Func<string, Action, Task> run, Func<PluginEditorContext> context, Action showActive,
    Action<TabItem> addTab, Action<TabItem> removeTab) : IDisposable
{
    private readonly List<Action> detach = [];
    private readonly Dictionary<TabItem, Action> open = [];
    private bool disposed;

    internal void Attach(IReadOnlyList<PluginEditorCommand> commands, IReadOnlyList<PluginEditorTab> definitions)
    {
        toolbar.Dispatcher.VerifyAccess();
        foreach (var command in commands.Where(c => c.Location == "toolbar"))
            AddButton(command.Title, () => command.Execute(context()));
        foreach (var tab in definitions) AddButton(tab.Title, () => Open(tab));

        if (!commands.Any(c => c.Location == "context")) return;
        var menu = new ContextMenu();
        foreach (var command in commands.Where(c => c.Location == "context"))
        {
            var item = new MenuItem { Header = command.Title };
            async void Click(object sender, RoutedEventArgs e) =>
                await run(command.Title, () => { if (!disposed) command.Execute(context()); });
            item.Click += Click;
            detach.Add(() => item.Click -= Click);
            menu.Items.Add(item);
        }
        workspace.ContextMenu = menu;
        detach.Add(() =>
        {
            menu.IsOpen = false;
            if (ReferenceEquals(workspace.ContextMenu, menu)) workspace.ContextMenu = null;
        });
    }

    internal static Button CreateButton(string title, double horizontalPadding) =>
        new() { Content = title, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(horizontalPadding, 6, horizontalPadding, 6) };

    private void AddButton(string title, Action execute)
    {
        var button = CreateButton(title, 14);
        async void Click(object sender, RoutedEventArgs e) =>
            await run(title, () => { if (!disposed) execute(); });
        button.Click += Click;
        detach.Add(() => { button.Click -= Click; toolbar.Children.Remove(button); });
        toolbar.Children.Add(button);
    }

    private void Open(PluginEditorTab definition)
    {
        tabs.Dispatcher.VerifyAccess();
        var existing = open.Keys.FirstOrDefault(t => t.Tag is PluginEditorTab d && d.Id == definition.Id);
        if (existing != null) { tabs.SelectedItem = existing; return; }
        FrameworkElement content = definition.Create();
        if (disposed) return; // A factory may pump the dispatcher and close the project.
        content.Tag = definition;
        var tab = new TabItem { Tag = definition };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { Text = definition.Title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) });
        var close = new Button { Content = "×", Padding = new Thickness(5, 0, 5, 0) };
        void Close(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            int index = tabs.Items.IndexOf(tab);
            if (!open.Remove(tab, out var remove)) return;
            remove();
            if (tabs.Items.Count > 0) tabs.SelectedIndex = Math.Min(index, tabs.Items.Count - 1);
            showActive();
        }
        close.Click += Close;
        // A detached header can outlive the project through focus or automation.
        // Release both event handlers and factory-bearing tags on every exit.
        open.Add(tab, () =>
        {
            close.Click -= Close;
            removeTab(tab);
            workspace.Children.Remove(content);
            content.Tag = tab.Tag = null;
        });
        header.Children.Add(close); tab.Header = header;
        workspace.Children.Add(content); addTab(tab); tabs.SelectedItem = tab; showActive();
    }

    internal void CloseTabs()
    {
        tabs.Dispatcher.VerifyAccess();
        var remove = open.Values.ToArray();
        open.Clear();
        foreach (var close in remove) close();
    }

    public void Dispose()
    {
        toolbar.Dispatcher.VerifyAccess();
        if (disposed) return;
        disposed = true;
        foreach (var remove in detach) remove();
        detach.Clear();
        CloseTabs();
    }
}
