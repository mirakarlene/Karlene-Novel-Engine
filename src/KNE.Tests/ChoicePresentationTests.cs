// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;

namespace KNE.Tests;

public sealed class ChoicePresentationTests
{
    [Theory]
    [InlineData("dim")]
    [InlineData("strike")]
    [InlineData("glitch")]
    [InlineData("hide")]
    [InlineData("scramble")]
    public Task LockedChoice_AllEffectsAreVisibleAndCannotActivate_WhileOriginalIndicesRemainStable(string effect) => TextInputPresentationTests.Sta(async () =>
    {
        var panel = new StackPanel(); var timer = new ChoiceTimerPresenter(); int selected = 0;
        var presenter = new ChoicePresentation(panel, timer, _ => { }, (sender, _) => selected = (int)((Button)sender).Tag);
        var story = new StoryFrame("choice", "", "Choose", ["Locked", "Open"])
        { ChoiceOptions = [new("Locked", false, effect), new("Open", true)], PresentationId = 1 };
        presenter.Display(story, true, Brushes.Purple);
        var locked = Assert.IsType<ChoiceOptionButton>(panel.Children[0]); var available = Assert.IsType<ChoiceOptionButton>(panel.Children[1]);
        Assert.False(locked.IsEnabled); Assert.True(available.IsEnabled); Assert.Equal(2, available.Tag);
        locked.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(0, selected);
        TextInputPresentationTests.RaiseKey(locked, Key.Enter); TextInputPresentationTests.RaiseKey(locked, Key.Space); Assert.Equal(0, selected);
        available.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(2, selected);
        var label = Assert.IsType<TextBlock>(locked.Content);
        presenter.AdvanceAnimation(.8);
        switch (effect)
        {
            case "dim": Assert.Equal(.45, label.Opacity); break;
            case "strike": Assert.Same(TextDecorations.Strikethrough, label.TextDecorations); break;
            case "glitch": Assert.IsType<TranslateTransform>(label.RenderTransform); Assert.NotEqual(0, ((TranslateTransform)label.RenderTransform).X); break;
            case "hide":
            case "scramble":
                Assert.Equal("Locked", label.Text); presenter.AdvanceAnimation(2); Assert.NotEqual("Locked", label.Text);
                presenter.AdvanceAnimation(.8); Assert.Equal("Locked", label.Text); break;
        }
        presenter.Display(story with { HasBackgroundTasks = true, ChoiceTimer = new(10, 8.5, "numeric") }, true, Brushes.Purple);
        Assert.Same(locked, panel.Children[0]); Assert.Equal("8.5 с", timer.Number.Text);
        presenter.Reset(); Assert.Empty(panel.Children); Assert.Equal(Visibility.Collapsed, timer.Visibility);
        await Task.CompletedTask;
    });

    [Theory]
    [InlineData("overlay", PlacementMode.Center)]
    [InlineData("side", PlacementMode.Right)]
    public Task LockedChoice_HoverExplanationWorksOnDisabledButton_AndHasRequestedPlacement(string placement, PlacementMode expected) => TextInputPresentationTests.Sta(async () =>
    {
        var button = new ChoiceOptionButton(new("Недоступно", false, "dim", "Нужен ключ", placement), 1);
        Assert.True(ToolTipService.GetShowOnDisabled(button));
        var tooltip = Assert.IsType<ToolTip>(button.ToolTip); Assert.Equal(expected, tooltip.Placement); Assert.Same(button, tooltip.PlacementTarget);
        Assert.Equal("Нужен ключ", Assert.IsType<TextBlock>(tooltip.Content).Text);
        var host = Host(button);
        try
        {
            host.Show(); tooltip.IsOpen = true; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(tooltip.IsOpen); Assert.True(tooltip.IsVisible); Assert.False(button.IsEnabled);
        }
        finally { tooltip.IsOpen = false; host.Close(); }
        Assert.Null(new ChoiceOptionButton(new("Disabled", false), 2).ToolTip);
    });

    [Fact]
    public Task ChoiceAnimation_StartsOnlyWhenVisible_StopsOnPauseUnloadAndReset_AndSnapshotIsStatic() => TextInputPresentationTests.Sta(async () =>
    {
        var panel = new StackPanel(); var presenter = new ChoicePresentation(panel, new(), _ => { }, (_, _) => { });
        var story = new StoryFrame("choice", "", "", ["Hidden", "Open"]) { ChoiceOptions = [new("Hidden", false, "scramble"), new("Open", true)] };
        var host = Host(panel);
        try
        {
            presenter.Display(story, true, Brushes.Purple); Assert.False(presenter.IsAnimating);
            host.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); Assert.True(presenter.IsAnimating);
            panel.Visibility = Visibility.Collapsed; Assert.False(presenter.IsAnimating);
            panel.Visibility = Visibility.Visible; Assert.True(presenter.IsAnimating);
            presenter.Stop(); Assert.False(presenter.IsAnimating);
            presenter.Display(story, false, Brushes.Purple); Assert.False(presenter.IsAnimating);
            var label = Assert.IsType<TextBlock>(Assert.IsType<ChoiceOptionButton>(panel.Children[0]).Content);
            string frozen = label.Text; presenter.AdvanceAnimation(.8); Assert.Equal(frozen, label.Text);
            presenter.Display(story, true, Brushes.Purple); Assert.True(presenter.IsAnimating);
            host.Content = null; Assert.False(presenter.IsAnimating);
        }
        finally { presenter.Reset(); host.Close(); }
    });

    [Fact]
    public Task ChoiceTimer_UsesAuthoritativeTime_ForTopBarAndNumber_AndNeverSelectsLocally() => TextInputPresentationTests.Sta(async () =>
    {
        int selected = 0; var timer = new ChoiceTimerPresenter(); var panel = new StackPanel();
        var presenter = new ChoicePresentation(panel, timer, _ => { }, (_, _) => selected++);
        var story = new StoryFrame("choice", "", "", ["A"]) { ChoiceTimer = new(10, 7.25, "bar") };
        presenter.Display(story, true, Brushes.Orange);
        Assert.Equal(.725, timer.Bar.Value); Assert.Equal(Visibility.Visible, timer.Bar.Visibility); Assert.Equal(Visibility.Collapsed, timer.Number.Visibility);
        Assert.Equal(VerticalAlignment.Top, timer.VerticalAlignment); Assert.Equal(HorizontalAlignment.Stretch, timer.HorizontalAlignment);
        presenter.Display(story with { ChoiceTimer = new(10, 0, "numeric") }, true, Brushes.Orange);
        Assert.Equal("0.0 с", timer.Number.Text); Assert.Equal(Visibility.Visible, timer.Number.Visibility); Assert.Equal(Visibility.Collapsed, timer.Bar.Visibility); Assert.Equal(0, selected);
        presenter.Display(new("dialogue", "", "Continue", []), true, Brushes.Orange); Assert.Equal(Visibility.Collapsed, timer.Visibility);
        await Task.CompletedTask;
    });

    [Fact]
    public Task ChoiceEditor_EditsLockAndTimerFieldsLive_AndPersistsThem() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject(); string path = fixture.Write("game/scenes/choices.knegraph", VisualScript.Create().Serialize());
        var editor = new ScriptEditor(); await editor.OpenAsync(fixture.ProjectPath, path); editor.AddBlock(ScriptNodeKind.TimedChoice);
        var node = editor.Document!.Graph!.Nodes.Last(); string id = node.Id; node.Options[0].Target = "dialogue"; node.Options[0].Weight = 7;
        var row = ChoiceRow(editor, 0);
        Named<CheckBox>(row, "Блокировать при выполнении условия").IsChecked = true;
        Named<TextBox>(row, "Переменная для проверки").Text = "coins";
        var comparison = Named<ComboBox>(row, "Оператор сравнения");
        Assert.Equal(new[] { "==", "!=", ">", "<", ">=", "<=" }, comparison.Items.Cast<string>());
        comparison.SelectedIndex = (int)ScriptComparison.Less;
        var operand = Named<ComboBox>(row, "Второй операнд");
        operand.SelectedIndex = 1;
        Assert.Equal(new[] { "==", "!=" }, comparison.Items.Cast<string>());
        Assert.Equal("==", comparison.SelectedItem);
        Named<TextBox>(row, "Вторая переменная").Text = "price";
        comparison.SelectedItem = "!=";
        operand.SelectedIndex = 0;
        Assert.Contains("!=", comparison.Items.Cast<string>());
        Assert.Equal("!=", comparison.SelectedItem);
        operand.SelectedIndex = 1;
        Assert.Equal("!=", comparison.SelectedItem);
        Named<ComboBox>(row, "Тип значения").SelectedIndex = 1;
        Named<TextBox>(row, "Значение").Text = "15";
        var effect = Named<ComboBox>(row, "Вид блокировки");
        Assert.Equal("dim", effect.SelectedValue);
        effect.SelectedValue = "scramble";
        Named<CheckBox>(row, "Показать пояснение при наведении").IsChecked = true;
        Named<TextBox>(row, "Пояснение").Text = "Недостаточно монет";
        Descendants(row).OfType<RadioButton>().Single(button => Equals(button.Content, "Поверх варианта")).IsChecked = true;
        FindDynamic<TextBox>(editor, "ChoiceSeconds").Text = "2.5";
        FindDynamic<TextBox>(editor, "ChoiceDefaultOption").Text = "2";
        FindDynamic<ComboBox>(editor, "ChoiceTimerDisplay").SelectedIndex = 1;
        FindDynamic<TextBox>(editor, "ChoiceSeconds").Text = "3.5";
        Named<TextBox>(row, "Вариант 1").Text = "Купить";
        Named<TextBox>(ChoiceRow(editor, 1), "Вариант 2").Text = "Уйти";
        node = editor.Document.Graph.Nodes.Single(n => n.Id == id);
        var expected = new OptionLockSettings { Variable = "coins", Operator = ScriptComparison.NotEqual, CompareVariable = "price", ValueType = "number", Value = "15", Effect = "scramble", ShowHint = true, Hint = "Недостаточно монет", HintPlacement = "overlay" };
        Assert.Equal(expected, node.Options[0].Lock); Assert.Equal(new ChoiceSettings { Seconds = 3.5, DefaultOption = 2, TimerDisplay = "numeric" }, node.ChoiceSettings);
        Assert.Equal("dialogue", node.Options[0].Target); Assert.Equal(7, node.Options[0].Weight); Assert.Equal("Купить", node.Options[0].Text);
        Assert.Equal("Купить", node.Outputs().First().Label);
        await editor.SaveAsync(); await editor.OpenAsync(fixture.ProjectPath, path); Assert.Equal(expected, editor.Document.Graph!.Nodes.Single(n => n.Id == id).Options[0].Lock);
        editor.Clear();
    });

    [Fact]
    public Task ChoiceEditor_PreservesOlderComparisonUntilAnOperatorIsChosen() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        var graph = VisualScript.Create();
        var optionLock = new OptionLockSettings { Variable = "coins", CompareVariable = "price", Operator = ScriptComparison.Greater };
        var choice = new ScriptNode
        {
            Id = "choice", Kind = ScriptNodeKind.Choice,
            Options = [new ScriptOption { Text = "Купить", Lock = optionLock }, new ScriptOption { Text = "Уйти" }]
        };
        graph.Nodes.Add(choice);
        string path = fixture.Write("game/scenes/legacy-choice.knegraph", graph.Serialize());
        var editor = new ScriptEditor();
        await editor.OpenAsync(fixture.ProjectPath, path);
        editor.SelectGraphBlocks([choice.Id]);
        Assert.Equal(1, ((ComboBox)editor.FindName("ChoicePlacementInput")).SelectedIndex);
        Assert.Null(editor.Document!.Graph!.Nodes.Single(node => node.Id == choice.Id).ChoicePlacement);
        var row = ChoiceRow(editor, 0);
        var comparison = Named<ComboBox>(row, "Оператор сравнения");
        Assert.Equal(new[] { "==", "!=" }, comparison.Items.Cast<string>());
        var effect = Named<ComboBox>(row, "Вид блокировки");
        effect.SelectedValue = "strike";
        await editor.SaveAsync();
        Assert.Equal(optionLock with { Effect = "strike" }, Current());
        Named<ComboBox>(ChoiceRow(editor, 0), "Оператор сравнения").SelectedItem = "!=";
        Assert.Equal(ScriptComparison.NotEqual, Current()!.Operator);
        editor.Clear();

        OptionLockSettings? Current() => editor.Document!.Graph!.Nodes.Single(node => node.Id == choice.Id).Options[0].Lock;
    });

    [Fact]
    public Task ChoiceEditor_EffectDropdownDisplaysTheRuntimeSamples() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        var editor = new ScriptEditor();
        var host = Host(editor);
        EditorTheme.Apply(host, "kne");
        host.Width = 1100;
        host.Height = 700;
        try
        {
            host.Show();
            await editor.OpenAsync(fixture.ProjectPath, fixture.Write("game/scenes/effects.knegraph", VisualScript.Create().Serialize()));
            editor.AddBlock(ScriptNodeKind.Choice);
            var row = ChoiceRow(editor, 0);
            Press(Named<Button>(row, "Раскрыть настройки. Вариант 1"));
            var effect = Named<ComboBox>(row, "Вид блокировки");
            effect.BringIntoView();
            host.UpdateLayout();
            Assert.Equal("dim", effect.SelectedValue);
            effect.IsDropDownOpen = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            var popup = Assert.IsType<Popup>(effect.Template.FindName("PART_Popup", effect));
            var surface = Assert.IsAssignableFrom<FrameworkElement>(popup.Child);
            var samples = AccessibilityPresentationTests.Descendants(surface).OfType<ChoiceLockEffectPreview>().ToArray();
            Assert.Equal(new[] { "dim", "strike", "glitch", "hide", "scramble" }, samples.Select(sample => sample.EffectKey));
            Assert.Equal(.45, samples[0].Opacity);
            Assert.Same(TextDecorations.Strikethrough, samples[1].TextDecorations);
            Assert.All(samples, sample => Assert.True(sample.Animate));
            CaptureChoiceEditor(surface, "choice-effect-dropdown.png");
            effect.IsDropDownOpen = false;
        }
        finally { host.Close(); }
    });

    [Fact]
    public Task ChoiceEditor_RejectsInvalidDraftWithoutDamage_AndDisablingLockRetainsOtherOptions() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject(); string path = fixture.Write("game/scenes/choices.knegraph", VisualScript.Create().Serialize());
        var editor = new ScriptEditor(); await editor.OpenAsync(fixture.ProjectPath, path); editor.AddBlock(ScriptNodeKind.Choice); string id = editor.Document!.Graph!.Nodes.Last().Id;
        var row = ChoiceRow(editor, 0);
        var enable = Named<CheckBox>(row, "Блокировать при выполнении условия");
        var variable = Named<TextBox>(row, "Переменная для проверки");
        variable.Text = "bad-name";
        enable.IsChecked = true;
        Click(editor, "ApplyPropertiesButton"); Assert.Null(editor.Document.Graph.Nodes.Single(n => n.Id == id).Options[0].Lock);
        Assert.Contains("Переменные блокировки", ((TextBlock)editor.FindName("EditorStatus")).Text);
        variable.Text = "flag";
        Assert.Equal("flag", editor.Document.Graph.Nodes.Single(n => n.Id == id).Options[0].Lock?.Variable);
        enable.IsChecked = false;
        Assert.Null(editor.Document.Graph.Nodes.Single(n => n.Id == id).Options[0].Lock);
        Assert.Equal(2, editor.Document.Graph.Nodes.Single(n => n.Id == id).Options.Count);
        editor.Clear();
    });

    [Fact]
    public Task ChoiceEditor_LiveRowsKeepWiresAndTimerDefaultTogether_AndUndoWireDeletion() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        string path = fixture.Write("game/scenes/choices.knegraph", VisualScript.Create().Serialize());
        var editor = new ScriptEditor();
        await editor.OpenAsync(fixture.ProjectPath, path);
        editor.AddBlock(ScriptNodeKind.TimedChoice);
        string id = editor.Document!.Graph!.Nodes.Last().Id;
        ScriptNode Current() => editor.Document!.Graph!.Nodes.Single(node => node.Id == id);
        GraphPort Port(int index) => Descendants((Canvas)editor.FindName("GraphCanvas")).OfType<GraphPort>()
            .Single(port => port.NodeId == id && port.OutputIndex == index);
        void RightClickPort(int index) => Port(index).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right)
        {
            RoutedEvent = UIElement.MouseRightButtonUpEvent
        });

        Assert.False(Named<Button>(ChoiceRow(editor, 0), "Удалить вариант").IsEnabled);
        Assert.True(editor.ConnectGraphPorts(id, 0, "dialogue", null));
        RightClickPort(0);
        Assert.Null(Current().Options[0].Target);
        Assert.Equal(2, Current().Options.Count);
        Press((Button)editor.FindName("AddChoiceOptionButton"));
        Assert.Equal("", Current().Options[2].Text);
        var newAnswer = Named<TextBox>(ChoiceRow(editor, 2), "Вариант 3");
        newAnswer.Text = "Н";
        Assert.Equal("Н", Port(2).Content);
        newAnswer.Text = "Новый вариант";
        Assert.Equal("Новый вариант", Port(2).Content);
        Assert.True(editor.ConnectGraphPorts(id, 2, "dialogue", null));
        FindDynamic<TextBox>(editor, "ChoiceDefaultOption").Text = "3";
        Assert.True(editor.ConnectGraphPorts(id, 2, id, 0));
        Assert.Equal("Новый вариант", Named<TextBox>(ChoiceRow(editor, 0), "Вариант 1").Text);
        Assert.Equal("dialogue", Current().Options[0].Target);
        Assert.Equal(1, Current().ChoiceSettings!.DefaultOption);
        RightClickPort(0);
        Assert.Equal(2, Current().Options.Count);
        Assert.DoesNotContain(Current().Options, option => option.Target == "dialogue");
        Assert.True(await editor.ExecuteEditorActionAsync("edit.undo", Named<TextBox>(ChoiceRow(editor, 0), "Вариант 1")));
        Assert.Equal(3, Current().Options.Count);
        Assert.Equal("dialogue", Current().Options[0].Target);
        Assert.Equal("Новый вариант", Port(0).Content);
        Press(Named<Button>(ChoiceRow(editor, 0), "Удалить вариант"));
        Assert.Equal(2, Current().Options.Count);
        Click(editor, "UndoButton");
        Assert.Equal("dialogue", Current().Options[0].Target);
        editor.Clear();
    });

    [Fact]
    public Task BlockProperties_TextUpdatesNonDialogueCardsAndUndoesContinuousTyping() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        var editor = new ScriptEditor();
        await editor.OpenAsync(fixture.ProjectPath, fixture.Write("game/scenes/live.knegraph", VisualScript.Create().Serialize()));
        editor.AddBlock(ScriptNodeKind.Background);
        var id = editor.Document!.Graph!.Nodes.Last().Id;
        var path = (TextBox)editor.FindName("PathInput");
        path.Text = "g";
        Assert.Equal("g", editor.Document.Graph!.Nodes.Single(node => node.Id == id).Path);
        path.Text = "game/background.png";
        var canvas = (Canvas)editor.FindName("GraphCanvas");
        var card = canvas.Children.OfType<Border>().Single(item => Equals(item.Tag, id));
        Assert.Contains(Descendants(card).OfType<TextBlock>(), text => text.Text == path.Text);
        Assert.True(await editor.ExecuteEditorActionAsync("edit.undo", path));
        Assert.Empty(editor.Document.Graph!.Nodes.Single(node => node.Id == id).Path);
        editor.Clear();
    });

    [Theory]
    [InlineData(1500, 950, ScriptNodeKind.Choice)]
    [InlineData(1100, 700, ScriptNodeKind.TimedChoice)]
    public Task ChoiceEditor_AnswerExpansionKeepsSettingsAndBadgesIndependent(int width, int height, ScriptNodeKind kind) => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        var editor = new ScriptEditor();
        var host = Host(editor);
        EditorTheme.Apply(host, "kne");
        host.Width = width;
        host.Height = height;
        try
        {
            host.Show();
            await editor.OpenAsync(fixture.ProjectPath, fixture.Write("game/scenes/layout.knegraph", VisualScript.Create().Serialize()));
            editor.AddBlock(kind);
            string id = editor.Document!.Graph!.Nodes.Last().Id;
            Assert.True(editor.ConnectGraphPorts(id, 0, "dialogue", null));
            editor.ApplyChoicePresentation(true, false);
            var first = ChoiceRow(editor, 0);
            var second = ChoiceRow(editor, 1);
            var name = Named<TextBox>(first, "Вариант 1");
            string answer = "Попросить проводника открыть дверь в Восточное крыло";
            name.Text = answer;
            ((TextBox)editor.FindName("SceneTextInput")).Text = "Как попасть в Восточное крыло?";
            host.UpdateLayout();
            var placement = (ComboBox)editor.FindName("ChoicePlacementInput");
            var alignment = (ComboBox)editor.FindName("ChoiceAlignmentInput");
            double Top(FrameworkElement element) => element.TranslatePoint(new Point(), editor).Y;
            Assert.True(alignment.IsVisible);
            Assert.True(Top(placement) + placement.ActualHeight <= Top(alignment));
            Assert.True(Top(alignment) + alignment.ActualHeight <= Top(name));
            Assert.Equal(new[] { "По левому краю", "По правому краю", "По центру", "По ширине" }, alignment.Items.Cast<string>());
            alignment.SelectedIndex = 2;
            Assert.Equal(ChoiceTextAlignment.Center, editor.Document.Graph.Nodes.Last().ChoiceTextAlignment);
            var arrow = Named<Button>(first, "Развернуть текст ответа");
            Assert.True(arrow.IsVisible);
            var shortArrow = Named<Button>(second, "Развернуть текст ответа");
            Assert.True(shortArrow.IsVisible);
            Assert.False(shortArrow.IsEnabled);
            Assert.Equal(1, name.LineCount);
            var badge = Named<Border>(first, "Вариант 1, ярлык");
            Assert.Equal(new Thickness(0), badge.BorderThickness);
            var badgeColor = Assert.IsType<Border>(badge.Child);
            Assert.Equal("1", Assert.IsType<TextBlock>(badgeColor.Child).Text);
            badge.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            badge.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
            var firstLock = Named<CheckBox>(first, "Блокировать при выполнении условия");
            Assert.False(firstLock.IsVisible);
            Press(arrow);
            host.UpdateLayout();
            Assert.Equal("Свернуть текст ответа", AutomationProperties.GetName(arrow));
            Assert.True(name.LineCount > 1);
            Assert.False(firstLock.IsVisible);
            Assert.Equal(answer, editor.Document.Graph!.Nodes.Last().Options[0].Text);
            CaptureChoiceEditor(editor, $"choice-editor-expanded-{width}.png");
            Press(arrow);
            host.UpdateLayout();
            Assert.Equal(1, name.LineCount);
            Press(Named<Button>(first, "Раскрыть настройки. Вариант 1"));
            Press(Named<Button>(second, "Раскрыть настройки. Вариант 2"));
            Assert.False(firstLock.IsVisible);
            Press(Named<Button>(first, "Раскрыть настройки. Вариант 1"));
            Assert.False(Named<CheckBox>(second, "Блокировать при выполнении условия").IsVisible);
            firstLock.IsChecked = true;
            host.UpdateLayout();
            var expand = Named<Button>(first, "Свернуть настройки. Вариант 1");
            var delete = Named<Button>(first, "Удалить вариант");
            Assert.Equal("\uE713", Assert.IsType<TextBlock>(expand.Content).Text);
            Assert.Equal(name.ActualHeight, expand.ActualHeight, 1);
            Assert.Equal(expand.ActualHeight, delete.ActualHeight);
            Assert.Equal(expand.ActualHeight, expand.ActualWidth);
            Assert.True(arrow.TranslatePoint(new Point(), editor).X < expand.TranslatePoint(new Point(), editor).X);
            var add = (Button)editor.FindName("AddChoiceOptionButton");
            var apply = (Button)editor.FindName("ApplyPropertiesButton");
            Assert.Equal(apply.ActualWidth, add.ActualWidth, 1);
            Assert.True(firstLock.IsVisible);
            var graph = (Canvas)editor.FindName("GraphCanvas");
            var port = Descendants(graph).OfType<GraphPort>().Single(item => item.NodeId == id && item.OutputIndex == 0);
            Assert.Equal(((SolidColorBrush)port.Foreground).Color, ((SolidColorBrush)badgeColor.Background).Color);
            Assert.InRange(name.ActualWidth, 90, width);
            Assert.True(name.TranslatePoint(new Point(name.ActualWidth, 0), editor).X <= expand.TranslatePoint(new Point(), editor).X);
            Assert.True(firstLock.ActualWidth <= ((FrameworkElement)first).ActualWidth);

            CaptureChoiceEditor(editor, $"choice-editor-{width}.png");
            Press(arrow);
            name.Text = "Да";
            host.UpdateLayout();
            Assert.True(arrow.IsVisible);
            Assert.False(arrow.IsEnabled);
            Assert.Equal(TextWrapping.NoWrap, name.TextWrapping);
            editor.ApplyChoicePresentation(false, true);
            Assert.Empty(Assert.IsType<TextBlock>(badgeColor.Child).Text);
            Assert.Equal("\uE70E", Assert.IsType<TextBlock>(expand.Content).Text);
        }
        finally { host.Close(); }
    });

    [Fact]
    public Task ScenePreview_AboveCenterChoicesScrollAndSwitchBackWithoutMovingQuestion() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var preview = new ScenePreview();
        var scene = (Grid)preview.FindName("SceneArea");
        var dialogue = (Border)preview.FindName("DialoguePanel");
        var question = (TextBlock)preview.FindName("DialogueText");
        var answers = (StackPanel)preview.FindName("ChoicePanel");
        var labels = Enumerable.Range(1, 20).Select(index => "Вариант " + index).ToArray();
        var story = new StoryFrame("choice", "", "Выберите ответ", labels) { ChoicePlacement = ChoicePlacement.AboveCenter };
        try
        {
            Display(story);
            Assert.Equal(story.Text, question.Text);
            Assert.True(dialogue.IsAncestorOf(question));
            Assert.False(dialogue.IsAncestorOf(answers));
            var scroll = Assert.IsType<ScrollViewer>(((Grid)answers.Parent).Parent);
            Assert.True(scroll.ScrollableHeight > 0);
            Assert.Equal(20, answers.Children.Count);
            var areaTop = scroll.TranslatePoint(new Point(), scene).Y;
            Assert.InRange(areaTop + scroll.ActualHeight / 2, 275, 315);
            Assert.True(areaTop + scroll.ActualHeight <= dialogue.TranslatePoint(new Point(), scene).Y);
            CaptureChoiceEditor(scene, "runtime-choices-above-center.png");
            var second = answers.Children[1];

            Display(story with { ChoicePlacement = ChoicePlacement.Dialogue });
            Assert.Same(second, answers.Children[1]);
            Assert.True(dialogue.IsAncestorOf(answers));
            Assert.Equal(story.Text, question.Text);
            CaptureChoiceEditor(scene, "runtime-choices-dialogue.png");
        }
        finally { preview.Stop(); }

        void Display(StoryFrame frame)
        {
            preview.DisplayScene(project, project.Engine.RuntimeDefaults(project.Title), SceneVisuals.Empty, frame, false, true);
            scene.Measure(new Size(1280, 720));
            scene.Arrange(new Rect(0, 0, 1280, 720));
            scene.UpdateLayout();
        }
    });

    [Theory]
    [InlineData(ChoicePlacement.AboveCenter)]
    [InlineData(ChoicePlacement.Dialogue)]
    public Task ScenePreview_AlignmentOverridesOnlyAnswerTextAndResetsBetweenChoices(ChoicePlacement placement) => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var preview = new ScenePreview();
        var scene = (Grid)preview.FindName("SceneArea");
        var panel = (StackPanel)preview.FindName("ChoicePanel");
        var question = (TextBlock)preview.FindName("DialogueText");
        var style = GameplayUiStyle.ForTarget("choice") with { Width = 440, Height = 96, TextAlignment = "right" };
        var visuals = SceneVisuals.Empty with { UiConfigurations = [new("choice", style)] };
        const string answer = "Открыть дверь в Восточное крыло и внимательно осмотреть коридор, прежде чем сделать следующий шаг";
        var story = new StoryFrame("choice", "", "Ваш выбор", [answer]) { ChoicePlacement = placement };
        try
        {
            Display(story);
            var button = Assert.IsType<ChoiceOptionButton>(Assert.Single(panel.Children));
            var label = Assert.IsType<TextBlock>(button.Content);
            var questionAlignment = question.TextAlignment;
            Assert.Equal(TextAlignment.Right, label.TextAlignment);
            foreach (var (alignment, expected) in new[]
            {
                (ChoiceTextAlignment.Left, TextAlignment.Left), (ChoiceTextAlignment.Right, TextAlignment.Right),
                (ChoiceTextAlignment.Center, TextAlignment.Center), (ChoiceTextAlignment.Justify, TextAlignment.Justify)
            })
            {
                Display(story with { ChoiceTextAlignment = alignment });
                Assert.Same(button, panel.Children[0]);
                Assert.Equal(expected, label.TextAlignment);
                Assert.Equal(HorizontalAlignment.Stretch, button.HorizontalContentAlignment);
                Assert.InRange(label.ActualWidth, button.ActualWidth - button.Padding.Left - button.Padding.Right - 4, button.ActualWidth);
                Assert.Equal(questionAlignment, question.TextAlignment);
                CaptureChoiceEditor(scene, $"choice-alignment-{placement}-{alignment}.png");
            }
            Display(story);
            Assert.Equal(TextAlignment.Right, label.TextAlignment);
            Assert.Equal(HorizontalAlignment.Right, button.HorizontalContentAlignment);
        }
        finally { preview.Stop(); }

        void Display(StoryFrame frame)
        {
            preview.DisplayScene(project, project.Engine.RuntimeDefaults(project.Title), visuals, frame, false, true);
            scene.Measure(new Size(1280, 720));
            scene.Arrange(new Rect(0, 0, 1280, 720));
            scene.UpdateLayout();
        }
    });

    [Fact]
    public Task ScenePreview_LockedOptionsAndTimerPreserveControlsAndConfiguredStyle_AndFrozenPreviewCannotChoose() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject(); var project = await fixture.LoadAsync(); var preview = new ScenePreview(); int selected = 0;
        preview.SceneChoiceRequested += (_, option) => selected = option;
        var story = new StoryFrame("choice", "", "Ваш выбор", ["Купить", "Уйти"]) { PresentationId = 8, ChoiceOptions = [new("Купить", false, "strike", "Нужны монеты", "side"), new("Уйти", true)], ChoiceTimer = new(10, 9, "bar") };
        var style = GameplayUiStyle.ForTarget("choice") with { FontFamily = "Consolas", FontSize = 22, Width = 500, Height = 55, X = 80, Y = 180 };
        var visuals = SceneVisuals.Empty with { UiConfigurations = [new("choice", style)] };
        try
        {
            preview.DisplayScene(project, project.Engine.RuntimeDefaults(project.Title), visuals, story, false, true);
            var panel = (StackPanel)preview.FindName("ChoicePanel"); var blocked = Assert.IsType<ChoiceOptionButton>(panel.Children[0]); var open = Assert.IsType<ChoiceOptionButton>(panel.Children[1]);
            Assert.False(blocked.IsEnabled); Assert.Equal("Consolas", open.FontFamily.Source); Assert.Equal(22, open.FontSize); Assert.Equal(500, open.Width);
            blocked.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(0, selected); open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(2, selected);
            preview.DisplayScene(project, project.Engine.RuntimeDefaults(project.Title), visuals, story with { ChoiceTimer = new(10, 5, "numeric") }, false, true);
            Assert.Same(blocked, panel.Children[0]); Assert.Same(open, panel.Children[1]); Assert.Equal("5.0 с", ((ChoiceTimerPresenter)preview.FindName("ChoiceTimer")).Number.Text);
            preview.DisplayScene(project, project.Engine.RuntimeDefaults(project.Title), visuals, story, false, false); Assert.False(panel.IsHitTestVisible);
            selected = 0; open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(0, selected);
            preview.ResetPresentation(); Assert.Equal(Visibility.Collapsed, ((ChoiceTimerPresenter)preview.FindName("ChoiceTimer")).Visibility);
        }
        finally { preview.Stop(); }
    });

    [Fact]
    public Task ChoiceScenes_RasterShowsAllEffectsHoverAndTimerAtTop_WithDialogueUncovered() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject(); var project = await fixture.LoadAsync(); var preview = new ScenePreview();
        var labels = new[] { "Затемнение", "Зачёркивание", "Глитч", "Скрытие букв", "Превращение букв", "Доступный ответ" };
        var effects = new[] { "dim", "strike", "glitch", "hide", "scramble" };
        var story = new StoryFrame("choice", "", "Выберите путь", labels) { ChoiceOptions = labels.Select((text, i) => new ChoiceOptionState(text, i == 5, i < 5 ? effects[i] : "dim", i < 5 ? "Требуется ключ" : "", "overlay")).ToArray(), ChoiceTimer = new(15, 9, "bar") };
        var style = GameplayUiStyle.ForTarget("choice") with { Width = 550, Height = 48, X = 365, Y = 180 };
        try
        {
            preview.DisplayScene(project, project.Engine.RuntimeDefaults(project.Title), SceneVisuals.Empty with { UiConfigurations = [new("choice", style)] }, story, false, true);
            var scene = (Grid)preview.FindName("SceneArea"); scene.Measure(new Size(1280, 720)); scene.Arrange(new Rect(0, 0, 1280, 720)); scene.UpdateLayout();
            var timer = (ChoiceTimerPresenter)preview.FindName("ChoiceTimer"); Assert.True(timer.ActualWidth > 1100); Assert.InRange(timer.TranslatePoint(new Point(), scene).Y, 0, 40);
            var panel = (StackPanel)preview.FindName("ChoicePanel"); Assert.Equal(6, panel.Children.Count); var last = (Button)panel.Children[5];
            Assert.True(last.TranslatePoint(new Point(), scene).Y + last.ActualHeight < 650);
            if (Environment.GetEnvironmentVariable("KNE_CHOICE_RENDER") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory); var bitmap = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32); bitmap.Render(scene);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var output = File.Create(Path.Combine(directory, "choices.png")); encoder.Save(output);
            }
        }
        finally { preview.Stop(); }
        await Task.CompletedTask;
    });

    [Fact]
    public Task GameWindow_TimedChoiceTickKeepsControlsAndLocks_AndClickSubmitsOriginalIndex() => TextInputPresentationTests.Sta(async () =>
    {
        using var fixture = new TempProject(); var project = await fixture.LoadAsync(); project.Engine.Game.AutoSave = false;
        var session = new ChoiceSession(project.Engine.RuntimeDefaults(project.Title));
        var window = new GameWindow(project) { ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
        var field = typeof(GameWindow).GetField("runtime", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await ((IGameSession)field.GetValue(window)!).DisposeAsync(); field.SetValue(window, session);
        typeof(GameWindow).GetField("ready", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, true);
        typeof(GameWindow).GetField("loaded", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, true);
        ((DispatcherTimer)typeof(GameWindow).GetField("renderTimer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!).Stop();
        try
        {
            window.Show(); Invoke("ShowGameplay"); Invoke("RenderOutput");
            var panel = (StackPanel)window.FindName("ChoicePanel"); var locked = Assert.IsType<ChoiceOptionButton>(panel.Children[0]); var open = Assert.IsType<ChoiceOptionButton>(panel.Children[1]);
            Assert.Equal(TextAlignment.Right, Assert.IsType<TextBlock>(locked.Content).TextAlignment);
            Assert.False(locked.IsEnabled); locked.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(0, session.Selected);
            await (Task)Invoke("PumpSceneTimeAsync", 2d)!;
            Assert.Equal("8.0 с", ((ChoiceTimerPresenter)window.FindName("ChoiceTimer")).Number.Text); Assert.Same(open, panel.Children[1]);
            Assert.Equal(TextAlignment.Right, Assert.IsType<TextBlock>(open.Content).TextAlignment);
            var scene = (Grid)window.FindName("SceneArea"); var timer = (ChoiceTimerPresenter)window.FindName("ChoiceTimer"); scene.UpdateLayout();
            Assert.InRange(timer.TranslatePoint(new Point(), scene).Y, 0, 40);
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(2, session.Selected); Assert.Equal("Accepted", session.Story.Text);
            Assert.Equal(Visibility.Collapsed, timer.Visibility);
        }
        finally { window.Close(); }
        object? Invoke(string name, params object[] arguments) => typeof(GameWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, arguments);
    });

    [Fact]
    public async Task SceneTest_TimedChoiceBackAndRestartRestoreWholeFrameAndCountdownWithoutSaves()
    {
        using var fixture = new TempProject();
        const string source = "function main()\n local n=kne_choice('{\"prompt\":\"Pick\",\"options\":[{\"text\":\"A\"},{\"text\":\"B\"}],\"timer\":{\"seconds\":2,\"default_option\":2,\"timer_display\":\"bar\"}}')\n d(nil,'chosen:'..n)\nend";
        fixture.Write("game/scenes/main.krl", source); var project = await fixture.LoadAsync();
        await using var session = new SceneTestSession(project, new(project.MainScenePath, source, 1, null, false, "main", false));
        await session.RestartAsync(); Assert.Equal(2, session.Story.ChoiceTimer!.RemainingSeconds);
        await session.TickAsync(.5); Assert.Equal(1.5, session.Story.ChoiceTimer!.RemainingSeconds); Assert.False(session.CanGoBack);
        await session.TickAsync(1.5); Assert.Equal("chosen:2", session.Story.Text); Assert.True(session.CanGoBack);
        await session.BackAsync(); Assert.Equal("choice", session.Story.Kind); Assert.Equal(2, session.Story.ChoiceTimer!.RemainingSeconds);
        await session.ChooseAsync(1); Assert.Equal("chosen:1", session.Story.Text);
        await session.RestartAsync(); Assert.Equal(2, session.Story.ChoiceTimer!.RemainingSeconds);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(project.Path, "saves"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task EditorPreview_RejectsLockedChoiceWithoutRememberingIt_AndReplaysAvailableChoice()
    {
        using var fixture = new TempProject(); var graph = VisualScript.Create(); graph.FunctionName = "chapter";
        fixture.Write("engine/state.json", """{"score":0}""");
        graph.Nodes[1].Kind = ScriptNodeKind.Choice; graph.Nodes[1].Options = [new() { Text = "Locked", Target = "end", Lock = new() { Variable = "score", ValueType = "number", Value = "0" } }, new() { Text = "Open", Target = "end" }];
        string path = fixture.Write("game/scenes/choice.knegraph", graph.Serialize()); var project = await fixture.LoadAsync();
        var target = new EditorSelection(path, graph.Compile(editorPreview: true), 1, "end", false, "chapter", false);
        await using var preview = new EditorPreview(project, _ => { }); await preview.SeekAsync(target);
        Assert.True(preview.NeedsChoice); Assert.False(preview.Story.ChoiceOptions![0].IsEnabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => preview.ChooseAsync(1)); Assert.True(preview.NeedsChoice);
        await preview.ChooseAsync(2); Assert.True(preview.Reached);
        await preview.SeekAsync(target); Assert.True(preview.Reached);
        preview.ResetChoices(); await preview.SeekAsync(target); Assert.True(preview.NeedsChoice);
    }

    private sealed class ChoiceSession(RuntimeWindowSettings settings) : IGameSession
    {
        public RuntimeWindowSettings WindowSettings => settings;
        public StoryFrame Story { get; private set; } = new("choice", "", "Choose", ["Locked", "Open"])
        {
            ChoiceOptions = [new("Locked", false, "glitch"), new("Open", true)], ChoiceTimer = new(10, 10, "numeric"),
            ChoicePlacement = ChoicePlacement.AboveCenter, ChoiceTextAlignment = ChoiceTextAlignment.Right, PresentationId = 1
        };
        public SceneVisuals Visuals => SceneVisuals.Empty;
        public int Selected { get; private set; }
        public Task StartAsync(CancellationToken token = default) => Task.CompletedTask;
        public Task AdvanceAsync(CancellationToken token = default) => Task.CompletedTask;
        public Task ChooseAsync(int option, CancellationToken token = default) { Selected = option; Story = new("dialogue", "", "Accepted", []); return Task.CompletedTask; }
        public Task TickAsync(double seconds, CancellationToken token = default) { Story = Story with { ChoiceTimer = Story.ChoiceTimer! with { RemainingSeconds = Story.ChoiceTimer.RemainingSeconds - seconds } }; return Task.CompletedTask; }
        public Task ProcessCommandAsync(string command, CancellationToken token = default) => Task.CompletedTask;
        public Task<GameCheckpoint> GetCheckpointAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken token = default) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static void CaptureChoiceEditor(FrameworkElement element, string fileName)
    {
        if (Environment.GetEnvironmentVariable("KNE_EDITOR_RENDER") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, fileName));
        encoder.Save(output);
    }

    private static Window Host(object content) => new() { Content = content, Width = 600, Height = 400, ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000 };
    private static DependencyObject ChoiceRow(ScriptEditor editor, int index) => ((StackPanel)editor.FindName("ChoiceRows")).Children[index];
    private static T Named<T>(DependencyObject parent, string name) where T : FrameworkElement => Descendants(parent).OfType<T>().Single(item => AutomationProperties.GetName(item) == name);
    private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static T FindDynamic<T>(ScriptEditor editor, string name) where T : FrameworkElement => Descendants((DependencyObject)editor.FindName("ExtendedProperties")).OfType<T>().Single(item => item.Name == name);
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (object value in LogicalTreeHelper.GetChildren(parent))
            if (value is DependencyObject child) { yield return child; foreach (var descendant in Descendants(child)) yield return descendant; }
    }
    private static void Click(FrameworkElement owner, string name) => ((Button)owner.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
