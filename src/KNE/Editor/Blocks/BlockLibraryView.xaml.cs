// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KNE;

/// <summary>Fixed-size, paged command picker hosted by the main window's modal overlay.</summary>
public partial class BlockLibraryView : UserControl
{
    /// <summary>The four-column, three-row page capacity.</summary>
    public const int PageSize = 12;
    private BlockLibraryPreferenceStore preferenceStore;
    private BlockLibraryPreferences preferences = new();
    private Task? loading;
    private Task saving = Task.CompletedTask;
    private readonly List<Task> preferenceEdits = [];
    private Func<ScriptNodeKind, bool> canAdd = _ => true;
    private Func<ScriptNodeKind, string?>? unavailableReason;
    private bool luaMode;
    private IEnumerable<BlockDefinition> Definitions => luaMode ? VisualLuaCatalog.Definitions : BlockLibrary.Definitions;
    private int page;
    /// <summary>Raised when a selectable command is chosen.</summary>
    public event EventHandler<BlockDefinition>? BlockSelected;
    /// <summary>Raised when the picker is dismissed without a selection.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Builds the picker with per-user catalog preferences.</summary>
    public BlockLibraryView() : this(new BlockLibraryPreferenceStore()) { }
    /// <summary>Builds the picker with an isolated preference store.</summary>
    public BlockLibraryView(BlockLibraryPreferenceStore preferenceStore)
    {
        ArgumentNullException.ThrowIfNull(preferenceStore);
        this.preferenceStore = preferenceStore;
        InitializeComponent();
        BlockGroups.ItemsSource = new[] { new BlockGroup("favorites", "Избранное", "#B58B20"), new BlockGroup("recent", "Недавнее", "#697384") }
            .Concat(BlockLibrary.Groups).ToArray();
    }

    /// <summary>Configures an isolated preference location before the picker is first opened.</summary>
    public void ConfigurePreferenceStore(BlockLibraryPreferenceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (loading != null) throw new InvalidOperationException("Хранилище нельзя менять после загрузки каталога.");
        preferenceStore = store;
    }

    internal bool AnimateVisualLua { get; set; } = true;

    /// <summary>Resets search and page while loading preferences without blocking the UI thread.</summary>
    public void Open(Func<ScriptNodeKind, bool> availability, bool visualLua = false) => Open(availability, visualLua, null);

    internal void Open(Func<ScriptNodeKind, bool> availability, bool visualLua, Func<ScriptNodeKind, string?>? reason)
    {
        ArgumentNullException.ThrowIfNull(availability);
        luaMode = visualLua;
        SetLuaMotion(visualLua && AnimateVisualLua && SystemParameters.ClientAreaAnimation);
        LuaVersionNote.Visibility = visualLua ? Visibility.Visible : Visibility.Collapsed;
        canAdd = availability; unavailableReason = reason; BlockSearch.Clear(); page = 0;
        ScrollViewer.SetVerticalScrollBarVisibility(BlockGroups, PluginCatalog.Current?.Groups.Count > 0 ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled);
        BlockGroups.ItemsSource = new[] { new BlockGroup("favorites", "Избранное", "#B58B20"), new BlockGroup("recent", "Недавнее", "#697384") }
            .Concat(luaMode ? VisualLuaCatalog.Groups : BlockLibrary.Groups).ToArray();
        BlockGroups.SelectedItem = BlockGroups.Items.Cast<BlockGroup>().First(group => group.Id == (luaMode ? "lua_flow" :
            availability(ScriptNodeKind.ShaderOutput) && !availability(ScriptNodeKind.Dialogue) ? "shaders" : "narrative"));
        Render(); BlockSearch.Focus(); _ = LoadPreferencesAsync();
    }

    /// <summary>Loads persisted favorites and recent entries once for this view.</summary>
    public Task LoadPreferencesAsync() => loading ??= LoadCoreAsync();
    private async Task LoadCoreAsync() { preferences = await preferenceStore.LoadAsync(); Render(); }

    /// <summary>Whether a preference read, edit or write still needs to complete before shutdown.</summary>
    public bool HasPendingPreferenceSave => (loading is { IsCompleted: false }) || !saving.IsCompleted || preferenceEdits.Any(task => !task.IsCompleted);

    /// <summary>Loads preferences when needed and waits for pending edits to be published.</summary>
    public async Task SavePreferencesAsync() { await LoadPreferencesAsync(); await FlushPendingPreferencesAsync(); }

    /// <summary>Finishes existing preference work without starting a read or creating a preferences file.</summary>
    public async Task FlushPendingPreferencesAsync()
    {
        if (loading != null) await loading;
        while (true)
        {
            var pending = preferenceEdits.Append(saving).Where(task => !task.IsCompleted).ToArray();
            if (pending.Length == 0) return;
            await Task.WhenAll(pending);
        }
    }

    /// <summary>Records an insertion after the editor has successfully added the block.</summary>
    public Task RecordUseAsync(BlockDefinition entry) => EditPreferencesAsync(() => preferences.RecordUse(entry));

    internal Task<bool> ClearRecentAsync() => EditPreferencesAsync(() => preferences.Recent.Clear());

    private Task<bool> EditPreferencesAsync(Action edit)
    {
        preferenceEdits.RemoveAll(task => task.IsCompleted);
        var pending = ApplyEditAsync(edit);
        preferenceEdits.Add(pending);
        return pending;
    }
    private async Task<bool> ApplyEditAsync(Action edit)
    {
        await LoadPreferencesAsync();
        edit();
        Render();
        return await QueueSave();
    }

    private Task<bool> QueueSave()
    {
        var snapshot = new BlockLibraryPreferences { Favorites = preferences.Favorites.ToList(), Recent = preferences.Recent.ToList() };
        var pending = SaveAfterAsync(saving, snapshot);
        saving = pending;
        return pending;
    }
    private async Task<bool> SaveAfterAsync(Task previous, BlockLibraryPreferences snapshot)
    {
        await previous;
        try
        {
            await preferenceStore.SaveAsync(snapshot);
            PreferenceStatus.Text = "";
            return true;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            PreferenceStatus.Text = "Не удалось сохранить избранное и недавнее: " + error.Message;
            return false;
        }
    }
    private void Group_Changed(object sender, SelectionChangedEventArgs e) { page = 0; Render(); }
    private void Search_Changed(object sender, TextChangedEventArgs e) { page = 0; Render(); }
    private void Filters_Changed(object sender, RoutedEventArgs e) { page = 0; Render(); }
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void PreviousPage_Click(object sender, RoutedEventArgs e) { page--; Render(); }
    private void NextPage_Click(object sender, RoutedEventArgs e) { page++; Render(); }
    private IReadOnlyList<BlockDefinition> Entries(BlockGroup group)
    {
        var lookup = Definitions.ToDictionary(BlockLibraryPreferences.Key, StringComparer.Ordinal);
        IEnumerable<BlockDefinition> entries = group.Id switch
        {
            "favorites" => preferences.Favorites.Where(lookup.ContainsKey).Select(key => lookup[key]),
            "recent" => preferences.Recent.Where(lookup.ContainsKey).Select(key => lookup[key]),
            _ => Definitions.Where(entry => entry.Group == group.Id)
        };
        string search = BlockSearch.Text.Trim();
        entries = entries.Where(entry => entry.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            entry.Description.Contains(search, StringComparison.OrdinalIgnoreCase));
        if (OnlyAvailable.IsChecked == true)
            entries = entries.Where(entry => canAdd(entry.Kind) && unavailableReason?.Invoke(entry.Kind) == null);
        if (FavoritesFirst.IsChecked == true || RecentFirst.IsChecked == true)
        {
            var favorites = FavoritesFirst.IsChecked == true ? preferences.Favorites.ToHashSet(StringComparer.Ordinal) : null;
            entries = entries.OrderByDescending(entry => favorites?.Contains(BlockLibraryPreferences.Key(entry)) == true)
                .ThenBy(entry =>
                {
                    int rank = RecentFirst.IsChecked == true ? preferences.Recent.IndexOf(BlockLibraryPreferences.Key(entry)) : -1;
                    return rank < 0 ? int.MaxValue : rank;
                });
        }
        return entries.ToArray();
    }
    private void Render()
    {
        if (BlockCards == null || BlockGroups.SelectedItem is not BlockGroup group) return;
        var entries = Entries(group); int pages = Math.Max(1, (entries.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 0, pages - 1);
        BlockCards.Children.Clear();
        foreach (var entry in entries.Skip(page * PageSize).Take(PageSize)) BlockCards.Children.Add(CreateCard(entry));
        EmptyLibraryText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PluginWarning.Visibility = group.Id == "plugins" ? Visibility.Visible : Visibility.Hidden;
        PreviousPageButton.IsEnabled = page > 0; NextPageButton.IsEnabled = page + 1 < pages;
        PageStatus.Text = $"{page + 1} / {pages}";
    }
    private Button CreateCard(BlockDefinition entry)
    {
        var color = (Color)ColorConverter.ConvertFromString(entry.Color);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = (entry.Plugin == null ? "" : entry.Plugin.Icon + " ") + entry.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 25, 8), MaxHeight = 43 });
        var description = new TextBlock { Text = entry.Description, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 50, Opacity = .85 };
        if (luaMode) { description.FontFamily = new FontFamily("Consolas"); description.ToolTip = entry.Description; }
        text.Children.Add(description);
        var content = new Grid(); content.Children.Add(text);
        string key = BlockLibraryPreferences.Key(entry); bool favorite = preferences.Favorites.Contains(key, StringComparer.Ordinal);
        var star = new Button { Content = favorite ? "★" : "☆", Tag = key, Width = 26, Height = 26, Padding = new Thickness(0),
            FontSize = 20, Foreground = favorite ? Brushes.DarkGoldenrod : Brushes.DimGray, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, ToolTip = favorite ? "Убрать из избранного" : "В избранное" };
        System.Windows.Automation.AutomationProperties.SetName(star, "Избранное: " + entry.Title);
        star.Click += async (_, e) =>
        {
            e.Handled = true;
            await EditPreferencesAsync(() => { if (!preferences.Favorites.Remove(key)) preferences.Favorites.Add(key); });
        };
        content.Children.Add(star);
        var icon = new CategoryIcon { Group = entry.Group, Margin = new Thickness(0, 0, 30, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        icon.SetBinding(CategoryIcon.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) }); content.Children.Add(icon);
        var button = new Button { Tag = entry.Kind, Content = content, Width = 236, Height = 130, Margin = new Thickness(0, 0, 12, 12),
            Padding = new Thickness(14), Background = Brushes.White, BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(0, 5, 0, 1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
        button.SetResourceReference(StyleProperty, "CategoryHover.Button");
        button.SetResourceReference(BackgroundProperty, "Editor.Surface");
        BlockAccessibility.Decorate(button, entry.Group, presentation =>
        {
            Color tint = luaMode ? presentation.Color : entry.Kind == ScriptNodeKind.Start ? Colors.White : entry.Kind == ScriptNodeKind.End ? Colors.Black : presentation.Color;
            CategoryHover.SetColor(button, new SolidColorBrush(tint));
            CategoryHover.SetInk(button, luaMode ? new SolidColorBrush(presentation.Foreground) : entry.Kind == ScriptNodeKind.Start ? Brushes.Black :
                entry.Kind == ScriptNodeKind.End ? Brushes.White : new SolidColorBrush(presentation.Foreground));
            button.BorderBrush = new SolidColorBrush(tint);
            button.BorderThickness = presentation.BorderWidth == 3 ? new Thickness(3, 5, 3, 3) : new Thickness(0, 5, 0, 1);
            if (entry.Group == "shaders" && BlockAccessibility.GetMode(button) == "normal") { var rainbow = ShaderRainbow.Create(button); button.BorderBrush = rainbow; CategoryHover.SetColor(button, rainbow); CategoryHover.SetInk(button, Brushes.Black); }
            text.Children.OfType<TextBlock>().First().Margin = new Thickness(0, 0, presentation.Badges ? 52 : 25, 8);
        });
        // Keep starring available even when the command cannot currently be inserted.
        bool available = canAdd(entry.Kind);
        CategoryHover.SetAvailable(button, available);
        button.Focusable = available;
        if (!available)
        {
            text.Opacity = .5;
            button.ToolTip = unavailableReason?.Invoke(entry.Kind) ?? "Блок недоступен в этой схеме.";
        }
        button.Click += (_, e) => { if (ReferenceEquals(e.Source, button) && canAdd(entry.Kind)) BlockSelected?.Invoke(this, entry); };
        return button;
    }
}
