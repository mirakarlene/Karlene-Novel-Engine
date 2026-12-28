// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace KNE;

public partial class AppearanceEditor : UserControl
{
    private AppearanceSession? session;
    private readonly TextBox[] texts;
    private readonly ComboBox[] choices;
    private bool filling;
    internal AppearanceSession Session => session ?? throw new InvalidOperationException();
    public AppearanceDocument? Document => session?.Document;
    public bool IsDirty => session?.Dirty == true;

    public AppearanceEditor()
    {
        InitializeComponent();
        ElementAction.ItemsSource = AppearanceSession.ElementAction;
        ScreenRole.ItemsSource = AppearanceSession.ScreenRole;
        PaletteChoice.ItemsSource = AppearanceSession.PaletteChoice;
        PatternChoice.ItemsSource = AppearanceSession.PatternChoice;
        texts = [ScreenName, ElementText, ElementImage, ElementX, ElementY, ElementWidth, ElementHeight, ElementFont, ElementOpacity,
            MotionOrder, MotionX, MotionY, MotionDelay, MotionDuration, BackgroundColor, PatternColor, BackgroundPath, AnimationSpeed, WaveAmplitude];
        choices = [ElementAction, TargetScreen, PaletteChoice, PatternChoice, ScreenRole];
        foreach (var text in texts)
            text.TextChanged += (_, _) => { if (!filling) session?.Edit(text.Name, text.Text); };
        foreach (var choice in choices)
            choice.SelectionChanged += (_, _) =>
            {
                if (filling || session == null) return;
                session.Edit(choice.Name, choice.SelectedValue as string ?? "");
                if (choice == PaletteChoice)
                {
                    BackgroundColor.Text = session["BackgroundColor"];
                    PatternColor.Text = session["PatternColor"];
                }
            };
        foreach (var box in new[] { MotionLoop, AnimateBackground })
        {
            void Changed(object sender, RoutedEventArgs e)
            {
                if (!filling) session?.Edit(box.Name, (box.IsChecked == true).ToString());
            }
            box.Checked += Changed;
            box.Unchecked += Changed;
        }
        NewElementType.SelectionChanged += (_, _) =>
        {
            if (!filling && session != null && NewElementType.SelectedItem is ComboBoxItem { Tag: string value })
                session.NewType = value;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || session?.Gesture == null) return;
            CancelDrag();
            DesignCanvas.ReleaseMouseCapture();
            e.Handled = true;
        };
    }

    public async Task OpenAsync(ProjectInfo value) => Attach(new(value, await AppearanceDocument.OpenAsync(value)));

    internal void Attach(AppearanceSession value)
    {
        session?.Cancel();
        session = value;
        session.Cancel();
        Refresh();
    }

    public async Task<bool> CanLeaveAsync()
    {
        if (session?.Saving == true) return false;
        if (!IsDirty) return true;
        var choice = KneMessageBox.Show(Window.GetWindow(this), "Сохранить изменения оформления?", "Оформление", MessageBoxButton.YesNoCancel);
        if (choice == MessageBoxResult.Cancel) return false;
        if (choice == MessageBoxResult.No) return true;
        var document = Document;
        await SaveAsync();
        return ReferenceEquals(document, Document) && !IsDirty;
    }

    public async Task SaveAsync()
    {
        if (session is not {} current) return;
        // Rebind after synchronous validation, before the write yields. Never
        // overwrite a later edit or another document when the write completes.
        var save = current.SaveAsync();
        Refresh();
        try { await save; }
        finally { if (session == current) EditorStatus.Text = current.Status; }
    }

    private void Refresh()
    {
        if (session == null) return;
        filling = true;
        try
        {
            ScreensList.ItemsSource = null;
            ScreensList.ItemsSource = session.Document.Layout.Screens;
            ScreensList.SelectedItem = session.Screen;
            ElementsList.ItemsSource = null;
            ElementsList.ItemsSource = session.Screen?.Elements;
            ElementsList.SelectedItem = session.Selected;
            TargetScreen.ItemsSource = session.Targets;
            foreach (var text in texts) text.Text = session[text.Name];
            foreach (var choice in choices) choice.SelectedValue = session[choice.Name];
            MotionLoop.IsChecked = bool.Parse(session["MotionLoop"]);
            AnimateBackground.IsChecked = bool.Parse(session["AnimateBackground"]);
            ScreenRole.IsEnabled = session.Screen?.Kind != "gameplay";
            HistoryListElementType.Visibility = session.Screen?.Kind == "history" ? Visibility.Visible : Visibility.Collapsed;
            NewElementType.SelectedItem = NewElementType.Items.Cast<ComboBoxItem>().First(i => Equals(i.Tag, session.NewType));
            ElementOpacityField.Visibility = session.Selected?.SupportsOpacity == true ? Visibility.Visible : Visibility.Collapsed;
            ApplyElementButton.IsEnabled = session.Selected != null && session.Screen?.Kind != "gameplay";
            EditorStatus.Text = session.Status;
        }
        finally { filling = false; }
        Draw(false);
    }

    private void Draw(bool animate)
    {
        DesignCanvas.Children.Clear();
        if (session?.Screen is not {} screen) return;
        var project = session.Project;
        var selected = session.Selected;
        var theme = session.Document.Layout.Theme!;
        PreviewBackground.Background = EnginePresentation.CreateBackground(theme);
        AnimatedPreview.Configure(theme, animate);
        try
        {
            var imageElement = new ScreenElement { Type = "image", Image = theme.BackgroundImage };
            PreviewImage.Source = ((Image)ScreenRenderer.Create(imageElement, theme, project.Path, session.Resolve)).Source;
            AnimatedPreview.Visibility = theme.BackgroundImage == null ? Visibility.Visible : Visibility.Collapsed;
            foreach (var element in screen.Elements)
            {
                var view = ScreenRenderer.Create(element, theme, project.Path, session.Resolve);
                if (!animate) view.IsHitTestVisible = false;
                (double left, double top) = element == selected && session.Gesture != null
                    ? session.Gesture.Position : (element.X, element.Y);
                Canvas.SetLeft(view, left);
                Canvas.SetTop(view, top);
                DesignCanvas.Children.Add(view);
                if (animate) ScreenRenderer.Animate(view, element, theme.AnimationEnabled);
                if (element == selected && !animate)
                {
                    var outline = new Rectangle { Width = element.Width, Height = element.Height, Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = [4, 3], IsHitTestVisible = false };
                    Canvas.SetLeft(outline, left); Canvas.SetTop(outline, top); DesignCanvas.Children.Add(outline);
                    if (element.MotionX != 0 || element.MotionY != 0)
                    {
                        double x = left + element.Width / 2, y = top + element.Height / 2;
                        DesignCanvas.Children.Add(new Line { X1 = x + element.MotionX, Y1 = y + element.MotionY, X2 = x, Y2 = y,
                            Stroke = Brushes.LightSkyBlue, StrokeThickness = 3, StrokeDashArray = [3, 2], IsHitTestVisible = false });
                        var endpoint = new Ellipse { Width = 10, Height = 10, Fill = Brushes.LightSkyBlue, IsHitTestVisible = false };
                        Canvas.SetLeft(endpoint, x - 5); Canvas.SetTop(endpoint, y - 5); DesignCanvas.Children.Add(endpoint);
                    }
                }
            }
            if (screen.Kind == "gameplay")
            {
                DesignCanvas.Children.Add(new TextBlock { Text = "Игровой текст и визуал редактируются в Lua / блок-схемах.\nДля оформления меню выберите другой экран.", Foreground = Brushes.White, FontSize = 26, Margin = new Thickness(100, 300, 0, 0) });
            }
        }
        catch (Exception ex) { EditorStatus.Text = ex.Message; }
    }

    private void Screens_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (filling || session == null) return;
        session.Choose((ScreensList.SelectedItem as GameScreen)?.Id);
        Refresh();
    }

    private void Elements_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (filling || session == null) return;
        session.Choose(session.Screen?.Id, (ElementsList.SelectedItem as ScreenElement)?.Id);
        Refresh();
    }

    private bool Execute(string command)
    {
        bool ok = session?.Command(command) == true;
        Refresh();
        return ok;
    }

    private async void Save_Click(object sender, RoutedEventArgs e) { try { await SaveAsync(); } catch (Exception ex) { EditorStatus.Text = ex.Message; } }
    private void AddScreen_Click(object sender, RoutedEventArgs e)
    {
        if (Execute("addScreen")) { ScreenName.Focus(); ScreenName.SelectAll(); }
    }
    private void ApplyElement_Click(object sender, RoutedEventArgs e) => Execute("apply");
    private void ApplyTheme_Click(object sender, RoutedEventArgs e) => Execute("apply");
    private void RenameScreen_Click(object sender, RoutedEventArgs e) => Execute("apply");
    private void DeleteScreen_Click(object sender, RoutedEventArgs e) => Execute("deleteScreen");
    private void AddElement_Click(object sender, RoutedEventArgs e) => Execute("addElement");
    private void DeleteElement_Click(object sender, RoutedEventArgs e) => Execute("deleteElement");
    private void RaiseLayer_Click(object sender, RoutedEventArgs e) => Execute("raise");
    private void LowerLayer_Click(object sender, RoutedEventArgs e) => Execute("lower");
    private void Undo_Click(object sender, RoutedEventArgs e) => Execute("undo");
    private void Redo_Click(object sender, RoutedEventArgs e) => Execute("redo");
    private void PreviewMotion_Click(object sender, RoutedEventArgs e)
    {
        bool ok = session?.ApplyPending() == true;
        Refresh();
        if (ok) Draw(true);
    }

    private void Canvas_Down(object sender, MouseButtonEventArgs e)
    {
        if (session == null || session.Screen?.Kind == "gameplay") return;
        Point point = e.GetPosition(DesignCanvas);
        if (session.Begin(point.X, point.Y))
        {
            DesignCanvas.Focusable = true;
            DesignCanvas.Focus();
            if (!DesignCanvas.CaptureMouse()) session.Cancel();
        }
        Refresh();
        e.Handled = true;
    }

    public void MoveSelected(double x, double y)
    {
        session?.MoveSelected(x, y);
        Refresh();
    }

    private void Canvas_Move(object sender, MouseEventArgs e)
    {
        if (session?.Gesture is not {} drag || e.LeftButton != MouseButtonState.Pressed) return;
        Point point = e.GetPosition(DesignCanvas);
        drag.Move(point.X, point.Y);
        Draw(false);
    }

    private void Canvas_Up(object sender, MouseButtonEventArgs e)
    {
        if (session?.Gesture == null) return;
        session.Finish();
        DesignCanvas.ReleaseMouseCapture();
        Refresh();
    }

    private void CancelDrag()
    {
        if (session?.Gesture == null) return;
        session.Cancel();
        Draw(false);
    }

    private void Canvas_LostCapture(object sender, MouseEventArgs e) => CancelDrag();
}
