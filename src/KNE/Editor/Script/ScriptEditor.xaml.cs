// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using KNE.Editing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace KNE;

public sealed partial class ScriptDocument
{
    // This partial is compiled only in the editor. Reusing the XAML view
    // for a different file cannot transfer history between drafts.
    internal GraphHistory<string> History { get; } = new(json => json.Length * 2L);
}

/// <summary>Code editing and visual scene authoring, with graph undo and generated-code preview.</summary>
public partial class ScriptEditor : UserControl
{
    /// <summary>The currently open source, or null when no scene is open.</summary>
    public ScriptDocument? Document { get; private set; }

    /// <summary>Requests a saved preview of the currently open scene.</summary>
    public event EventHandler? RunRequested;

    /// <summary>Requests persisting this scene as the project entry point.</summary>
    public event EventHandler? MainSceneRequested;

    /// <summary>Requests closing this document with an unsaved-change check.</summary>
    public event EventHandler? CloseRequested;

    public event EventHandler? PreviewRequested;
    public event EventHandler? ExternalEditorRequested;
    public event EventHandler? TestSceneRequested;
    /// <summary>Requests the block library overlay in the owning main window.</summary>
    public event EventHandler? BlockLibraryRequested;
    /// <summary>Requests creating or opening the selected project script in the configured external editor.</summary>
    public event EventHandler? ProjectScriptRequested;

    internal string CaptureNavigationSource()
    {
        ApplyProperties(); return Document?.Graph?.Serialize() ?? Document?.Code ?? "";
    }

    internal void NavigateToSceneLine(int line)
    {
        if (Document?.IsVisual != false) return;
#if KNE_LIDARA_HOST
        if (Draft!=null)
        {
            RequestedLine=Math.Clamp(line,1,Draft.Count);
            Draft.Move(Draft.Begin(RequestedLine.Value-1));
            return;
        }
#endif
        int target = Math.Clamp(line, 1, CodeEditor.Document.LineCount);
        CodeEditor.CaretIndex = CodeEditor.Document.GetLineByNumber(target).Offset;
        CodeEditor.ScrollToLine(target); CodeEditor.Focus();
    }

    /// <summary>Captures unsaved edits for an isolated editor worker.</summary>
    public EditorSelection? CapturePreview() => CapturePreview(false);
    public EditorSelection? CapturePreview(bool sceneTest) => CapturePreviewWork(sceneTest)?.Invoke();

    internal async Task<EditorSelection?> CapturePreviewAsync(bool sceneTest, CancellationToken token)
    {
        var compile = CapturePreviewWork(sceneTest);
        return compile == null ? null : await Task.Run(compile, token).ConfigureAwait(false);
    }

    private Func<EditorSelection>? CapturePreviewWork(bool sceneTest)
    {
        if (Document == null) return null;
        ApplyProperties();
        string path = Document.FilePath;
        if (Document.Graph is { } graph)
        {
            // Freeze the draft while on the dispatcher. Compilation and validation may walk
            // the whole graph and must not read mutable editor nodes on a background thread.
            var draft = graph.CaptureDraft();
            string? selected = Selected?.Id;
            bool initSelected = Selected?.Kind == ScriptNodeKind.Initialization;
            bool animate = Selected?.PreviewAnimation == true;
            return () =>
            {
                var snapshot = VisualScript.FromGraphDocument(draft);
                if (snapshot.IsVisualLua)
                {
                    var lines = new Dictionary<string, int>(StringComparer.Ordinal);
                    string lua = VisualLua.Compile(snapshot, lines);
                    int luaLine = selected == null ? 1 : lines.GetValueOrDefault(selected, 1);
                    string? luaFunction = LuaSource.Functions(lua).LastOrDefault(item => item.Line <= luaLine)?.Name;
                    return new(path, lua, luaLine, null, false, luaFunction);
                }
                string source = snapshot.Compile(editorPreview: !sceneTest);
                if (snapshot.InitPriority is int priority)
                    source = source.Insert(source.IndexOf('\n') + 1, FormattableString.Invariant($"init({priority})\n"));
                return new(path, source, 1, initSelected || selected == null
                    ? snapshot.Nodes.Single(node => node.Kind == ScriptNodeKind.Start).Id : selected, animate, snapshot.FunctionName) { GraphJson = draft.Serialize() };
            };
        }
        string code = Document.Code;
        int caret = Math.Min(CodeEditor.CaretIndex, code.Length);
#if KNE_LIDARA_HOST
        if (Draft!=null) caret=Draft.Caret;
#endif
        return () =>
        {
            int line = 1;
            foreach (char character in code.AsSpan(0, caret))
                if (character == '\n') line++;
            var functions = LuaSource.Functions(code);
            string? function = functions.LastOrDefault(f => f.Line <= line)?.Name ?? functions.FirstOrDefault()?.Name;
            return new(path, code, line, null, false, function);
        };
    }

    private void Code_SelectionChanged(object? sender, EventArgs e)
    {
        if (!updating && Document?.IsVisual == false) PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ExternalEditor_Click(object sender, RoutedEventArgs e) => ExternalEditorRequested?.Invoke(this, EventArgs.Empty);

    private string projectRoot = "";
    private FrameCatalog? frameCatalog;
    private CancellationToken documentLifetime;
    internal CancellationToken DocumentLifetime => documentLifetime;
    private bool updating;
    private bool saving;
    private bool propertyDraft;
    private TextBox? editingPropertyText;
    private TextBox? invalidPropertyText;
    private string? selectedId;
    private (string Id, int Port)? pendingConnection;
    private static readonly GraphEdits<VisualScript, ScriptNode> Edits = new(
        graph => graph.Nodes, node => node.Options, node => node.Character?.Id,
        (node, id) => node.Character = node.Character! with { Id = id },
        VisualScript.Parse, graph => graph.Serialize());
    private readonly Dictionary<string, Border> cards = new(StringComparer.Ordinal);
    private readonly List<UIElement> links = [];

    internal void ApplyGraphMinimap(GraphMinimapSettings settings) => GraphMinimap.Apply(settings);

    /// <summary>Creates the editing controls and command palette.</summary>
    public ScriptEditor()
    {
        InitializeComponent();
        CodeMinimap.Bind(CodeEditor);
        GraphMinimap.Bind(
            () => (Document?.Graph?.Nodes.Select(node => new MinimapNode(new Rect(node.X, node.Y, NodeWidth(node), NodeHeight(node)),
                    cards.TryGetValue(node.Id, out var card) ? BlockAccessibility.DecoratedGroup(card) : node.Category,
                    node.Kind == ScriptNodeKind.Start && Document.Graph is { IsShader: false, IsVisualLua: false })) ?? [],
                new Rect(-CanvasPan.X / ZoomSlider.Value, -CanvasPan.Y / ZoomSlider.Value,
                    GraphScroll.ActualWidth / ZoomSlider.Value, GraphScroll.ActualHeight / ZoomSlider.Value)),
            center =>
            {
                CanvasPan.X = GraphScroll.ActualWidth / 2 - center.X * ZoomSlider.Value;
                CanvasPan.Y = GraphScroll.ActualHeight / 2 - center.Y * ZoomSlider.Value;
            });
        CanvasPan.Changed += (_, _) => GraphMinimap.InvalidateVisual();
        CanvasScale.Changed += (_, _) => GraphMinimap.InvalidateVisual();
        GraphScroll.SizeChanged += (_, _) => GraphMinimap.InvalidateVisual();
        InitializeGraphSelection();
        ValueTypeInput.ItemsSource = new[]
        {
            new { Label = "Число", Value = ScriptValueKind.Number },
            new { Label = "Строка", Value = ScriptValueKind.String },
            new { Label = "Логическое", Value = ScriptValueKind.Boolean }
        };
        ComparisonInput.ItemsSource = Enum.GetValues<ScriptComparison>().Select((value, index) =>
            new { Label = new[] { "=", "≠", ">", "<", "≥", "≤" }[index], Value = value }).ToArray();
        foreach (var input in new[]
                     { SpeakerInput, OptionsInput, PathInput, VariableInput, ValueInput })
            input.TextChanged += (_, _) => TrackProperties();
        SceneTextInput.TextChanged += SceneText_Changed;
        FunctionNameInput.TextChanged += (_, _) => SyncPropertyText(FunctionNameInput);
        FunctionNameInput.LostKeyboardFocus += EndPropertyTextEdit;
        BlockPropertiesView.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(PropertyText_Changed));
        BlockPropertiesView.LostKeyboardFocus += EndPropertyTextEdit;
        BlockPropertiesView.PreviewKeyDown += PropertyUndo_KeyDown;
        FunctionNameInput.PreviewKeyDown += PropertyUndo_KeyDown;
        foreach (var input in new[] { PositionInput, ValueTypeInput, ComparisonInput })
            input.SelectionChanged += (_, _) => TrackProperties();
        SpeakerInput.TextChanged += (_, _) =>
        {
            if (!updating)
            {
                selectedSpeakerId = "";
                if (SpeakerInput.Text.Length > 0 && ExtendedProperties.Children.OfType<CheckBox>().FirstOrDefault(control => control.Name == "ExplicitNarratorInput") is { } narrator)
                    narrator.IsChecked = false;
                UpdateSpeakerReference();
            }
        };
        LoopInput.Checked += (_, _) => TrackProperties();
        LoopInput.Unchecked += (_, _) => TrackProperties();
    }

    private void TrackProperties()
    {
        if (updating || Selected == null) return;
        propertyDraft = true;
        UpdateTitle();
    }

    private void SceneText_Changed(object sender, TextChangedEventArgs args)
    {
        if (updating || Selected is not { } node) return;
        if (node.Text == SceneTextInput.Text) return;
        RememberPropertyText(SceneTextInput);
        node.Text = SceneTextInput.Text;
        RefreshCardText(node);
        UpdateTitle();
    }

    private void PropertyText_Changed(object sender, TextChangedEventArgs args)
    {
        if (updating || args.OriginalSource is not TextBox field || field == SceneTextInput) return;
        if (field.GetBindingExpression(TextBox.TextProperty) is { } binding)
        {
            for (DependencyObject? parent = VisualTreeHelper.GetParent(field); parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is not DataGridCell) continue;
                binding.UpdateSource();
                TrackProperties();
                break;
            }
        }
        if (propertyDraft) SyncPropertyText(field);
    }

    private void SyncPropertyText(TextBox field)
    {
        if (updating) return;
        try
        {
            ApplyProperties(liveField: field);
            if (invalidPropertyText == field)
            {
                invalidPropertyText = null;
                EditorStatus.Text = "";
            }
        }
        catch (Exception error) when (IsInvalidPropertyDraft(error))
        {
            // Intermediate input such as an empty number stays in the field until it becomes valid.
            invalidPropertyText = field;
            EditorStatus.Text = error.Message;
        }
    }

    private static bool IsInvalidPropertyDraft(Exception error) =>
        error is ArgumentException or InvalidDataException or FormatException or InvalidOperationException or OverflowException;

    private void EndPropertyTextEdit(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (args.OldFocus == editingPropertyText) editingPropertyText = null;
    }

    private void RememberPropertyText(TextBox field)
    {
        if (editingPropertyText != field) Remember();
        editingPropertyText = field;
    }

    private void PropertyUndo_KeyDown(object sender, KeyEventArgs args)
    {
        if (args.Handled || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || args.Key is not (Key.Z or Key.Y) ||
            !OwnsGraphUndo(args.OriginalSource as DependencyObject)) return;
        if (args.Key == Key.Z) Undo_Click(this, new RoutedEventArgs());
        else Redo_Click(this, new RoutedEventArgs());
        args.Handled = true;
    }

    private bool OwnsGraphUndo(DependencyObject? source)
    {
        if (Document?.IsVisual != true || source is not TextBox field) return false;
        if (field == FunctionNameInput) return true;
        // The logical inspector tree also exists before layout and after detaching it into its own window.
        for (DependencyObject? parent = field; parent != null; parent = LogicalTreeHelper.GetParent(parent) ??
                 (parent is Visual visual ? VisualTreeHelper.GetParent(visual) : null))
            if (parent == BlockPropertiesView) return true;
        return false;
    }

    /// <summary>Opens a scene after the caller has resolved unsaved changes.</summary>
    /// <param name="root">The project root directory.</param>
    /// <param name="path">Absolute path of the selected scenario.</param>
    /// <returns>A task that completes after both editing views are initialized.</returns>
    public Task OpenAsync(string root, string path) => OpenWorkspaceDocumentAsync(root, path, CancellationToken.None);

    internal async Task OpenWorkspaceDocumentAsync(string root, string path, CancellationToken token)
    {
        CloseKeyCapture();
        CloseQuickSearch();
        CloseCharacterPicker();
        FinishMarquee();
        ClearCanvasInteraction();
        var document = await ScriptDocument.OpenAsync(root, path, token);
        token.ThrowIfCancellationRequested();
        FrameCatalog? catalog = null;
        try
        {
            var project = await ProjectLoader.LoadProjectAsync(root, token);
            catalog = await Task.Run(() => FrameCatalog.Load(project), token);
        }
        catch (Exception) { /* Invalid drafts must remain editable; runtime and analysis report details. */ }
        // The first WPF editor can already belong to a different project.
        // Publish the document and its catalog together after the last await.
        token.ThrowIfCancellationRequested();
        EngineDiagnostics.Trace("Открытие сценария", path);
        projectRoot = root;
        documentLifetime = token;
        Document = document;
        frameCatalog = catalog;
        selectedId = null;
        selectedIds.Clear();
        pendingConnection = null;
        CanvasPan.X = CanvasPan.Y = 0;
        updating = true;
        // A tab can reuse the same XAML control after close or conversion.
        // AvalonEdit stores undo in TextDocument, never share it across drafts.
        string initialText=document.IsVisual ? "" : document.Code;
#if KNE_LIDARA_HOST
        SetDraft(NativeText && !document.IsVisual ? new(document.Code) : null);
        if (Draft!=null) initialText="";
#endif
        CodeEditor.Document = new ICSharpCode.AvalonEdit.Document.TextDocument(initialText);
        CodeEditor.IsReadOnly = document.IsVisual;
        bool luaFile = ScriptDocument.IsLuaPath(document.FilePath);
        ApplyLuaModeAppearance(true);
        CodeMode.IsEnabled = true;
        GraphMode.IsEnabled = document.IsVisual || luaFile;
        GraphMode.ToolTip = luaFile && !document.IsVisual ? "Преобразовать файл в .vlua" : document.IsVisual
            ? null
            : "Произвольный Lua/KRL не преобразуется в блоки. Создайте визуальную сцену.";
        ExportButton.IsEnabled = document.IsVisual && !luaFile;
        SetVisualLuaActions(luaFile);
        SaveButton.IsEnabled = RunButton.IsEnabled = TestSceneButton.IsEnabled = MainSceneButton.IsEnabled = CloseDocumentButton.IsEnabled = true;
        bool shader = document.Graph?.IsShader == true;
        FunctionNameInput.IsEnabled = !shader; RunButton.Content = shader ? "Предпросмотр шейдера" : "Предпросмотр фрейма";
        FunctionLabel.Visibility = FunctionNameInput.Visibility = shader || luaFile ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.Content = shader ? "Экспорт GLSL / HLSL…" : "Копия как KRL…";
        TestSceneButton.IsEnabled = MainSceneButton.IsEnabled = !shader;
        if (document.IsVisual)
        {
            GraphMode.IsChecked = true;
            CodeMode.IsChecked = false;
        }
        else
        {
            CodeMode.IsChecked = true;
            GraphMode.IsChecked = false;
        }

        updating = false;
        ShowMode();
        RenderGraph();
        UpdateProperties();
        UpdateTitle();
        EditorStatus.Text = document.IsVisual
            ? "Сохранение допускает незавершённую схему. Код и запуск проверяют все связи."
            : "Lua/KRL · Tab — 4 пробела · Shift+Tab — убрать отступ · Ctrl+S — сохранить.";
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Resets the editor when leaving a project, after checking unsaved changes.</summary>
    public void Clear()
    {
        CloseKeyCapture();
        CloseQuickSearch();
        CloseCharacterPicker();
        FinishMarquee();
        ClearCanvasInteraction();
        updating = true;
#if KNE_LIDARA_HOST
        SetDraft(null);
        NativeText=false;
#endif
        Document = null;
        frameCatalog = null;
        selectedId = null;
        selectedIds.Clear();
        pendingConnection = null;
        propertyDraft = false;
        editingPropertyText = null;
        invalidPropertyText = null;
        CodeEditor.Document = new ICSharpCode.AvalonEdit.Document.TextDocument();
        GraphCanvas.Children.Clear();
        UpdateChoiceRows(null);
        cards.Clear();
        links.Clear();
        CodeMode.IsEnabled = GraphMode.IsEnabled = SaveButton.IsEnabled = RunButton.IsEnabled =
            TestSceneButton.IsEnabled = MainSceneButton.IsEnabled = ExportButton.IsEnabled = CloseDocumentButton.IsEnabled = false;
        SetVisualLuaActions(false);
        CodeMode.IsChecked = GraphMode.IsChecked = false;
        ApplyLuaModeAppearance(false);
        CodeEditor.Visibility = GraphPanel.Visibility = Visibility.Collapsed;
        ExternalEditorButton.Visibility = Visibility.Collapsed;
        Visible(PropertiesPanel, false);
        Visible(NoBlockSelected, true);
        EditorStatus.Text = "";
        updating = false;
        UpdateTitle();
    }

    internal Func<string, MessageBoxResult>? ConfirmSave { get; set; }
    /// <summary>Includes both applied document edits and unapplied property drafts.</summary>
    public bool HasUnsavedChanges => Document?.IsDirty == true || propertyDraft;

    /// <summary>Prompts to save or discard edits before closing the document.</summary>
    /// <returns>True when the caller may leave; false when the user cancels.</returns>
    public async Task<bool> CanLeaveAsync()
    {
        if (saving) throw new InvalidOperationException("Дождитесь завершения сохранения.");
        if (Document == null || (!Document.IsDirty && !propertyDraft)) return true;
        var answer = ConfirmSave?.Invoke(Document.FilePath) ?? KneMessageBox.Show(Window.GetWindow(this), "Сохранить изменения в сценарии «" + System.IO.Path.GetFileName(Document.FilePath) + "»?",
            "Несохранённые изменения",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.No) return true;
        var document = Document;
        await SaveAsync();
        return ReferenceEquals(document, Document) && !HasUnsavedChanges;
    }

    /// <summary>Applies property edits and persists the current scene.</summary>
    /// <returns>A task that completes after saving, or faults on a conflict.</returns>
    public async Task SaveAsync()
    {
        if (Document is not { } document) return;
        if (saving) throw new InvalidOperationException("Сохранение ещё не завершено.");
        var lifetime = documentLifetime;
        var root = projectRoot;
        bool IsCurrent() => ReferenceEquals(document, Document) && !lifetime.IsCancellationRequested;
        bool changed = HasUnsavedChanges;
        saving = true;
        IsEnabled = false;
        try
        {
            ApplyProperties();
            await document.SaveAsync(lifetime);
            if (!IsCurrent()) return;
            EngineDiagnostics.Trace("Сценарий сохранён", document.FilePath);
            UpdateTitle();
            EditorStatus.Text = HasUnsavedChanges ? "Изменения не сохранены" : "Сценарий сохранён.";
            try
            {
                var catalog = await FrameCatalog.SynchronizeAsync(await ProjectLoader.LoadProjectAsync(root, lifetime));
                if (!IsCurrent()) return;
                frameCatalog = catalog;
                // A detached inspector may already hold a newer, unapplied value.
                if (!HasUnsavedChanges) { RenderGraph(); UpdateProperties(); }
            }
            catch (Exception error)
            {
                if (!IsCurrent()) return;
                EditorStatus.Text += " ID будут обновлены после исправления проекта: " + error.Message;
            }
        }
        finally
        {
            saving = false;
            IsEnabled = true;
        }
        if (IsCurrent()) Saved?.Invoke(this, changed);
    }
    internal bool IsSaving => saving;
    internal event Action<ScriptEditor, bool>? Saved;

    /// <summary>Notifies workspace tabs when a draft or its saved baseline changes.</summary>
    public event EventHandler? DocumentStateChanged;

    private void UpdateTitle()
    {
        DocumentStateChanged?.Invoke(this, EventArgs.Empty);
        DocumentTitle.Text = Document == null
            ? "Выберите сценарий в дереве и нажмите «Открыть сценарий»."
            : System.IO.Path.GetRelativePath(projectRoot, Document.FilePath) +
              (Document.IsDirty || propertyDraft ? " *" : "");
        UndoButton.IsEnabled = Document != null && (Document.IsVisual ? Document.History.UndoSnapshots.Count > 0 || propertyDraft : CodeEditor.CanUndo);
        RedoButton.IsEnabled = Document != null && (Document.IsVisual ? Document.History.RedoSnapshots.Count > 0 && !propertyDraft : CodeEditor.CanRedo);
    }

    private void Code_TextChanged(object? sender, EventArgs e)
    {
        if (updating || Document == null || Document.IsVisual) return;
        Document.Code = CodeEditor.Text;
        UpdateTitle();
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (updating || Document == null) return;
        if (ScriptDocument.IsLuaPath(Document.FilePath))
        {
            if (Document.IsVisual && ReferenceEquals(sender, CodeMode) || !Document.IsVisual && ReferenceEquals(sender, GraphMode))
                await ConvertLuaModeAsync();
            return;
        }
        Guard(() =>
        {
            ApplyProperties();
            ShowMode(ReferenceEquals(sender, GraphMode));
        });
    }

    private void ShowMode(bool? showGraph = null)
    {
        bool graph = Document?.IsVisual == true && (showGraph ?? (GraphMode.IsChecked == true));
        bool wasUpdating = updating;
        updating = true;
        GraphMode.IsChecked = graph;
        CodeMode.IsChecked = Document != null && !graph;
        updating = wasUpdating;
        GraphPanel.Visibility = graph ? Visibility.Visible : Visibility.Collapsed;
        UpdateDetachedPropertiesVisibility();
        CodeEditor.Visibility = Document != null && !graph ? Visibility.Visible : Visibility.Collapsed;
        ExternalEditorButton.Visibility = Document?.IsVisual == false && !graph ? Visibility.Visible : Visibility.Collapsed;
        if (!graph && Document?.Graph is { } model)
        {
            updating = true;
            try
            {
                CodeEditor.Text = model.IsShader ? ShaderGraphCompiler.Compile(model, projectRoot, Document.FilePath).Glsl : model.Compile();
                EditorStatus.Text = "Предпросмотр. Для ручного редактирования создайте KRL-копию.";
            }
            catch (InvalidDataException ex)
            {
                CodeEditor.Text = "-- " + ex.Message;
                EditorStatus.Text = ex.Message;
            }
            finally
            {
                updating = false;
            }
        }
    }

    private void Remember()
    {
        editingPropertyText = null;
        if (Document?.Graph == null) return;
        Document.History.Remember(Document.Graph.Serialize());
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (!ApplyDraftForHistory()) return;
        if (Document?.Graph is { } model && Document.History.Undo(model.Serialize, json => Document.Graph = VisualScript.Parse(json)))
            Repaint();
        else if (Document?.IsVisual == false) CodeEditor.Undo();
    });

    private void Redo_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (!ApplyDraftForHistory()) return;
        if (Document?.Graph is { } model && Document.History.Redo(model.Serialize, json => Document.Graph = VisualScript.Parse(json)))
            Repaint();
        else if (Document?.IsVisual == false) CodeEditor.Redo();
    });

    private bool ApplyDraftForHistory()
    {
        if (!propertyDraft && Document?.Graph?.FunctionName == FunctionNameInput.Text.Trim()) return true;
        try { ApplyProperties(validateChoices: false); return true; }
        catch (Exception error) when (IsInvalidPropertyDraft(error))
        {
            UpdateProperties();
            UpdateTitle();
            EditorStatus.Text = "Черновик свойств отменён.";
            return false;
        }
    }

    private void Repaint()
    {
        pendingConnection = null;
        SynchronizeGraphSelection();
        RenderGraph();
        UpdateProperties();
        UpdateTitle();
        ShowMode();
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ApplyProperties();
        if (Document?.Graph != null) BlockLibraryRequested?.Invoke(this, EventArgs.Empty);
    });

    private ScriptNode? Selected => Document?.Graph?.Nodes.FirstOrDefault(n => n.Id == selectedId);

    private static void Visible(UIElement element, bool value) =>
        element.Visibility = value ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateProperties()
    {
#if KNE_LIDARA_HOST
        // Even a selection round trip to the same block invalidates providers
        // for its old fields. In-place typing and row moves keep this lease.
        InspectorRevision++;
#endif
        updating = true;
        propertyDraft = false;
        editingPropertyText = null;
        try
        {
            var node = Selected;
            FunctionNameInput.Text = Document?.Graph?.FunctionName ?? "";
            Visible(PropertiesPanel, node != null);
            Visible(NoBlockSelected, node == null);
            Visible(DetachBlockPropertiesButton, node != null && detachedBlockProperties == null);
            Visible(ApplyPropertiesButton, node?.Kind != ScriptNodeKind.Start);
            SelectedTitle.Text = node?.Title ?? "";
            ApplyPropertiesButton.IsEnabled = DeleteBlockButton.IsEnabled = node != null;
            UpdateExtendedProperties(node);
            UpdateChoiceRows(node);
            if (Document?.Graph?.IsShader == true)
            {
                foreach (var field in new UIElement[] { SpeakerField, TextField, OptionsField, PathField, PositionField, LoopInput, VariableField, ComparisonField, TransitionHelp }) Visible(field, false);
                return;
            }
            if (node == null)
            {
                foreach (var field in new UIElement[]
                         {
                             SpeakerField, TextField, OptionsField, PathField, PositionField, LoopInput, VariableField,
                             ComparisonField, TransitionHelp
                         }) Visible(field, false);
                return;
            }

            SpeakerInput.Text = node.Speaker;
            SceneTextInput.Text = node.Text;
            PathInput.Text = node.Path;
            OptionsInput.Text = string.Join(Environment.NewLine, node.Options.Select(o => o.Text));
            PositionInput.SelectedIndex = Array.IndexOf(new[] { "left", "center", "right" }, node.Position);
            LoopInput.IsChecked = node.Loop;
            VariableInput.Text = node.Variable;
            ValueInput.Text = node.Value;
            ValueTypeInput.SelectedValue = node.ValueKind;
            ComparisonInput.SelectedValue = node.Comparison;
            Visible(SpeakerField, IsDialogue(node.Kind));
            Visible(TextField, IsDialogue(node.Kind) || node.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice or ScriptNodeKind.Comment or ScriptNodeKind.Title or ScriptNodeKind.ConsoleWrite);
            SceneTextLabel.Text = IsChoice(node) ? "Текст вопроса" : "Текст / вопрос";
            Visible(OptionsField, node.Kind is ScriptNodeKind.Switch or ScriptNodeKind.Parallel or ScriptNodeKind.Async or ScriptNodeKind.RandomBranch);
            OptionsLabel.Text = node.Kind == ScriptNodeKind.RandomBranch ? "Названия случайных веток — по одному на строку" : node.Kind == ScriptNodeKind.Switch ? "Значения case — по одному на строку" : node.Kind is ScriptNodeKind.Parallel or ScriptNodeKind.Async ? "Названия веток — по одному на строку" : "Ответы — по одному на строку";
            Visible(PathField,
                node.Kind is ScriptNodeKind.Background or ScriptNodeKind.Character or ScriptNodeKind.Music
                    or ScriptNodeKind.Sound or ScriptNodeKind.Voice or ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.ForEach or ScriptNodeKind.ShowScreen or ScriptNodeKind.IncludeLua or ScriptNodeKind.IncludeCs or ScriptNodeKind.Script or ScriptNodeKind.CallVisualLua);
            bool sceneTarget = node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto;
            PathLabel.Text = sceneTarget ? "Имя функции" : node.Kind == ScriptNodeKind.ForEach ? "Имя коллекции в state" :
                node.Kind == ScriptNodeKind.ShowScreen ? "Название экрана (пусто — скрыть)" :
                node.Kind == ScriptNodeKind.CallVisualLua ? "Путь к модулю .vlua от корня проекта" : "Путь от корня проекта";
            BrowsePathButton.Content = sceneTarget ? "Выбрать сцену…" : "Выбрать ресурс…";
            Visible(BrowsePathButton, !sceneTarget && node.Kind is not (ScriptNodeKind.ForEach or ScriptNodeKind.ShowScreen));
            Visible(PositionField, node.Kind == ScriptNodeKind.Character);
            Visible(LoopInput, node.Kind is ScriptNodeKind.Music or ScriptNodeKind.AudioChannel);
            LoopInput.Content = "Повторять аудио";
            Visible(VariableField, node.Kind is ScriptNodeKind.Condition or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.SetVariable or ScriptNodeKind.Switch or ScriptNodeKind.While or ScriptNodeKind.ForEach or ScriptNodeKind.TryCatch or ScriptNodeKind.SetFlag or ScriptNodeKind.CheckFlag or ScriptNodeKind.Random or ScriptNodeKind.Async or ScriptNodeKind.Join or ScriptNodeKind.WaitCondition);
            Visible(ComparisonField, node.Kind is ScriptNodeKind.Condition or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.While or ScriptNodeKind.WaitCondition);
            Visible(TransitionHelp, sceneTarget);
            TransitionHelp.Text = node.Kind == ScriptNodeKind.ConditionalGoto
                ? "Истинно — перейти в указанную функцию; ложно — продолжить со следующего блока."
                : node.Kind == ScriptNodeKind.CallScene
                ? "call — вызвать функцию, затем продолжить со следующего блока этой ветки."
                : "goto — перейти в функцию навсегда. Продолжение этой ветки не выполняется.";
        }
        finally
        {
            updating = false;
        }
    }

    private void ApplyProperties(bool repaint = true, TextBox? liveField = null, bool validateChoices = true)
    {
        if (liveField == null && validateChoices) ValidateChoiceRows();
        var node = Selected;
        if (Document?.Graph is not { } model) return;
        bool rename = !model.IsVisualLua && FunctionNameInput.Text.Trim() != model.FunctionName;
        if (liveField == FunctionNameInput && !rename) return;
        bool applyNode = node != null && liveField != FunctionNameInput && (propertyDraft || liveField == null && !IsDialogue(node.Kind));
        if (!rename && !applyNode) { UpdateTitle(); return; }
        // Edit a copy first so invalid draft properties cannot damage the current document.
        string previous = model.Serialize();
        var copy = VisualScript.Parse(previous);
        if (rename && (liveField == null || liveField == FunctionNameInput)) copy.FunctionName = FunctionNameInput.Text.Trim();
        var changed = applyNode ? copy.Nodes.Single(n => n.Id == node!.Id) : null;
        if (node != null && changed != null) ReadBlockFields(node, changed);
        if (copy.Serialize() == previous)
        {
            if (applyNode) propertyDraft = false;
            UpdateTitle();
            return;
        }
        if (liveField == null) Remember();
        else RememberPropertyText(liveField);
        Document.Graph = copy;
        if (applyNode) propertyDraft = false;
        if (repaint && changed != null)
        {
            // Only a port count change needs a full layout. Leave the graph and its input state alive while typing.
            if (liveField == null || node!.Outputs().Count() != changed.Outputs().Count()) RenderGraph();
            else
            {
                RefreshCardText(changed);
                if (!node!.Outputs().Select(output => output.Target).SequenceEqual(changed.Outputs().Select(output => output.Target)))
                    RenderLinks();
            }
        }
        UpdateTitle();
    }

    private void ReadBlockFields(ScriptNode node, ScriptNode changed)
    {
        if (IsDialogue(node.Kind)) { changed.Speaker = SpeakerInput.Text; changed.SpeakerId = selectedSpeakerId; }
        if (IsDialogue(node.Kind) || node.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice or ScriptNodeKind.Comment or ScriptNodeKind.Title or ScriptNodeKind.ConsoleWrite) changed.Text = SceneTextInput.Text;
        if (node.Kind is ScriptNodeKind.Switch or ScriptNodeKind.Parallel or ScriptNodeKind.Async or ScriptNodeKind.RandomBranch)
        {
            string[] labels = OptionsInput.Text.Replace("\r", "").TrimEnd('\n').Split('\n');
            changed.Options = labels.Select((label, i) => new ScriptOption
                { Text = label, Target = i < node.Options.Count ? node.Options[i].Target : null, Weight = i < node.Options.Count ? node.Options[i].Weight : 1, Lock = i < node.Options.Count ? node.Options[i].Lock : null }).ToList();
            if (node.Options.Count != changed.Options.Count && node.TargetInputs is { } inputs)
            {
                int removedFrom = Math.Min(node.Options.Count, changed.Options.Count);
                int delta = changed.Options.Count - node.Options.Count;
                // Fixed exits such as «Далее» follow the variable-length branch list.
                changed.TargetInputs = inputs.Where(port => port.Key < removedFrom || port.Key >= node.Options.Count)
                    .ToDictionary(port => port.Key >= node.Options.Count ? port.Key + delta : port.Key, port => port.Value);
            }
        }

        ApplyExtendedProperties(changed);
        if (CalculationCompiler.IsCalculation(changed.Kind)) _ = CalculationCompiler.Compile(changed.Kind, changed.Calculation ?? new CalculationSettings(), changed.Variable);
        if (node.Kind is ScriptNodeKind.Background or ScriptNodeKind.Character or ScriptNodeKind.Music
            or ScriptNodeKind.Sound or ScriptNodeKind.Voice or ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.ForEach or ScriptNodeKind.ShowScreen or ScriptNodeKind.IncludeLua or ScriptNodeKind.IncludeCs or ScriptNodeKind.Script or ScriptNodeKind.CallVisualLua) changed.Path = PathInput.Text.Trim();
        if (node.Kind == ScriptNodeKind.Character)
            changed.Position = (PositionInput.SelectedItem as ComboBoxItem)?.Content.ToString() ?? "center";
        if (node.Kind is ScriptNodeKind.Music or ScriptNodeKind.AudioChannel) changed.Loop = LoopInput.IsChecked == true;
        if (node.Kind is ScriptNodeKind.Condition or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.SetVariable or ScriptNodeKind.Switch or ScriptNodeKind.While or ScriptNodeKind.ForEach or ScriptNodeKind.TryCatch or ScriptNodeKind.SetFlag or ScriptNodeKind.CheckFlag or ScriptNodeKind.Random or ScriptNodeKind.Async or ScriptNodeKind.Join or ScriptNodeKind.WaitCondition)
        {
            changed.Variable = VariableInput.Text.Trim();
            changed.Value = ValueInput.Text;
            changed.ValueKind = ValueTypeInput.SelectedValue is ScriptValueKind value ? value : ScriptValueKind.Number;
        }

        if (node.Kind is ScriptNodeKind.Condition or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.While or ScriptNodeKind.WaitCondition && ComparisonInput.SelectedValue is ScriptComparison comparison)
            changed.Comparison = comparison;
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ApplyProperties();
        EditorStatus.Text = "Свойства применены.";
        PreviewRequested?.Invoke(this, EventArgs.Empty);
    });

    private void Delete_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ApplyProperties();
        if (Document?.Graph is not { } model) return;
        SynchronizeGraphSelection();
        if (!Edits.Delete(model, selectedIds, Remember)) return;

        selectedId = null;
        selectedIds.Clear();
        Repaint();
    });

    private void RenderGraph() => RenderCanvasGraph();

    internal string Summary(ScriptNode node) => node.Kind switch
    {
        ScriptNodeKind.LuaBlock => node.Lua?.Code.Trim() ?? "",
        _ when ShaderLibrary.IsShader(node.Kind) => node.Kind == ScriptNodeKind.ShaderContainer ? node.Path : node.Kind == ScriptNodeKind.ShaderTexture ? "Цель: " + node.Shader?.Target + " " + node.Shader?.Screen : ShaderLibrary.Get(node.Kind).Description,
        _ when CalculationCompiler.IsCalculation(node.Kind) => "state." + node.Variable + " ← " + (node.Kind == ScriptNodeKind.Formula ? node.Calculation?.FormulaName : node.Calculation?.A),
        ScriptNodeKind.Dialogue or ScriptNodeKind.AutoDialogue or ScriptNodeKind.EffectDialogue or ScriptNodeKind.ReverseDialogue => (node.Speaker.Length == 0 ? "" : node.Speaker + ": ") + node.Text,
        ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice or ScriptNodeKind.Comment or ScriptNodeKind.Title or ScriptNodeKind.ConsoleWrite => node.Text,
        ScriptNodeKind.RegisterCharacter or ScriptNodeKind.UpdateCharacter => node.Character == null ? "Профиль не настроен" : node.Character.Name + " · " + node.Character.Id,
        ScriptNodeKind.SetSpeaker => "Спикер по умолчанию: " + node.SpeakerId,
        ScriptNodeKind.ResetSpeakers => "Сброс спикера в текущей ветке",
        ScriptNodeKind.Branching => "state." + node.Variable + " / " + node.Value,
        ScriptNodeKind.CompareVariables => "state." + node.Variable + " / state." + node.CompareVariable,
        ScriptNodeKind.RandomBranch => node.Options.Count + " случайных веток",
        ScriptNodeKind.TextPause => node.Duration + " с · " + (node.Skippable ? "можно пропустить" : "без пропуска"),
        ScriptNodeKind.ClearText => node.Animated ? "Стирание · " + node.Duration + " с" : "Мгновенная очистка",
        ScriptNodeKind.Condition or ScriptNodeKind.SetVariable => "state." + node.Variable + " / " + node.Value,
        ScriptNodeKind.Background or ScriptNodeKind.Character or ScriptNodeKind.Music or ScriptNodeKind.Sound =>
            node.Path.Length == 0 ? "Ресурс не выбран" : node.Path,
        ScriptNodeKind.Subsystem => "Подсистема: " + node.Path + (node.WaitForSubsystem ? " · ждать завершения" : " · в фоне"),
        ScriptNodeKind.TriggerKey or ScriptNodeKind.TriggerCombination or ScriptNodeKind.TriggerSequence => node.Trigger?.Keys ?? "Выберите клавиши",
        ScriptNodeKind.TriggerButton => node.Trigger?.Button ?? "Выберите кнопку",
        ScriptNodeKind.TriggerHotspot or ScriptNodeKind.TriggerPointerEnterZone => $"Зона {node.Trigger?.X}, {node.Trigger?.Y} · {node.Trigger?.Width} × {node.Trigger?.Height}",
        ScriptNodeKind.ConditionalGoto => "state." + node.Variable + " / " + node.Value + " → " + node.Path,
        ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene => node.Path.Length == 0 ? "Функция не выбрана" : node.Path,
        ScriptNodeKind.Anchor => node.Text,
        ScriptNodeKind.SendFlow => Document?.Graph?.Nodes.FirstOrDefault(candidate => candidate.Id == node.Target && candidate.Kind == ScriptNodeKind.Anchor)?.Text ?? "Якорь не выбран",
        ScriptNodeKind.Switch => "state." + node.Variable + " · " + node.Options.Count + " вариантов",
        ScriptNodeKind.While or ScriptNodeKind.WaitCondition => "state." + node.Variable + " / " + node.Value,
        ScriptNodeKind.ForEach => "state." + node.Path + " → " + node.Variable,
        ScriptNodeKind.TryCatch => "Ошибка → state." + node.Variable,
        ScriptNodeKind.SetFlag or ScriptNodeKind.CheckFlag => "state." + node.Variable + " = " + node.Value,
        ScriptNodeKind.Random => "state." + node.Variable + " ← " + node.Minimum + " … " + node.Maximum,
        ScriptNodeKind.Parallel or ScriptNodeKind.Async => node.Options.Count + " веток" + (node.Kind == ScriptNodeKind.Async ? " → " + node.Variable : ""),
        ScriptNodeKind.Join => "Ожидать state." + node.Variable,
        ScriptNodeKind.Timer or ScriptNodeKind.Pause => node.Duration + " с",
        ScriptNodeKind.MoveBackground or ScriptNodeKind.MoveCharacter => $"X {node.OffsetX} · Y {node.OffsetY} · {node.Duration} с",
        ScriptNodeKind.Animation => node.Target + " · " + node.Text,
        ScriptNodeKind.Camera => $"Zoom {node.Amount} · X {node.OffsetX} · Y {node.OffsetY}",
        ScriptNodeKind.Shake => "Сила " + node.Amount + " · " + node.Duration + " с",
        ScriptNodeKind.Flash => node.Value + " · " + node.Duration + " с",
        ScriptNodeKind.ShowScreen => node.Path.Length == 0 ? "Скрыть дополнительный экран" : node.Path,
        ScriptNodeKind.IncludeLua or ScriptNodeKind.IncludeCs or ScriptNodeKind.Script or ScriptNodeKind.CallVisualLua => node.Path.Length == 0 ? "Файл не выбран" : node.Path,
        ScriptNodeKind.ConfigureDialogue => "Оформление диалога",
        ScriptNodeKind.ConfigureButton => "Оформление: " + node.UiTarget,
        ScriptNodeKind.ClearBackgrounds => "Убрать стандартный и загруженные фоны",
        ScriptNodeKind.ClearSprites => "Убрать все спрайты и их анимации",
        ScriptNodeKind.AudioChannel => node.Channel + " · громкость " + node.Amount,
        ScriptNodeKind.Voice => node.Path.Length == 0 ? "Озвучка не выбрана" : node.Path,
        ScriptNodeKind.StopSound => "Канал " + node.Channel,
        ScriptNodeKind.MasterVolume => "Громкость " + node.Amount,
        ScriptNodeKind.End => node.EndAction switch { ScriptEndAction.Menu => "Главное меню", ScriptEndAction.Screen => "Экран: " + node.Path, ScriptEndAction.Exit => "Закрыть игру", _ => "Завершить ветку / вернуться" },
        ScriptNodeKind.RemoveLayerShaders => "Слой: " + node.Target + (node.Target == "screen" ? " · " + node.Path : ""),
        ScriptNodeKind.RemoveAllShaders => node.SuppressShadersUntilContainer ? "Очистить и скрыть до следующего контейнера" : "Очистить все активные эффекты",
        _ => node.Kind == ScriptNodeKind.End ? "Завершение сцены" : "Команда сцены"
    };

    private void SelectNode(string id, bool repaint = true)
    {
        if (selectedId == id && selectedIds.Count == 1) return;
        SelectGraphBlocks([id]);
        if (repaint) RenderGraph();
        RefreshCardSelection();
    }

    private void ConnectTo(string target)
    {
        if (Document?.Graph?.Nodes.FirstOrDefault(node => node.Id == target) is { } shaderNode && ShaderLibrary.IsData(shaderNode) && pendingConnection is { } shaderConnection) { ConnectShaderPorts(shaderConnection.Id, shaderConnection.Port, target, -1); return; }
        if (pendingConnection is not { } connection || Document?.Graph is not { } graph)
        {
            SelectNode(target);
            return;
        }

        ApplyProperties();
        graph = Document.Graph!;
        var destination = graph.Nodes.Single(n => n.Id == target);
        if (destination.Plugin is { Inputs.Length: 0 }) throw new InvalidOperationException("У блока нет входных портов.");
        if (ShaderLibrary.IsData(graph.Nodes.Single(n => n.Id == connection.Id)) != ShaderLibrary.IsData(destination))
        { pendingConnection = null; EditorStatus.Text = "Команды плагинов и порты значений шейдера соединяются отдельно."; return; }
        if (destination.Kind is ScriptNodeKind.Start or ScriptNodeKind.Comment or ScriptNodeKind.Initialization || target == connection.Id)
            throw new InvalidOperationException("Выберите другой блок, кроме «Начала».");
        Remember();
        graph.Nodes.Single(n => n.Id == connection.Id).SetOutput(connection.Port, target);
        pendingConnection = null;
        RenderGraph();
        UpdateTitle();
        EditorStatus.Text = "Блоки соединены.";
    }

    private void RenderLinks() { RenderCanvasLinks(); GraphMinimap?.InvalidateVisual(); }

    private void Zoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CanvasScale != null) CanvasScale.ScaleX = CanvasScale.ScaleY = e.NewValue;
    }

    private void Canvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        ZoomSlider.Value += e.Delta > 0 ? 0.1 : -0.1;
        e.Handled = true;
    }

    private void BrowseResource_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        bool scene = Selected?.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto;
        bool visualLua = Selected?.Kind == ScriptNodeKind.CallVisualLua;
        var dialog = new OpenFileDialog
        {
            InitialDirectory = projectRoot,
            Title = visualLua ? "Выберите модуль Visual Lua" : scene ? "Выберите игровую сцену" : "Выберите ресурс внутри проекта",
            Filter = visualLua ? "Visual Lua (*.vlua)|*.vlua" : scene ? "Сцены KNE (*.lua;*.krl;*.knegraph)|*.lua;*.krl;*.knegraph" : "Все файлы|*.*"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            PathInput.Text = System.IO.Path
                .GetRelativePath(projectRoot, PathSafety.EnsureInside(projectRoot, dialog.FileName)).Replace('\\', '/');
    });

    private async void Save_Click(object sender, RoutedEventArgs e) => await GuardAsync(SaveAsync);

    private void Run_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ApplyProperties();
        RunRequested?.Invoke(this, EventArgs.Empty);
    });

    private void TestScene_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ApplyProperties();
        TestSceneRequested?.Invoke(this, EventArgs.Empty);
    });

    private void MainScene_Click(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ApplyProperties();
        _ = Document?.Graph?.Compile();
        MainSceneRequested?.Invoke(this, EventArgs.Empty);
    });

    private void CloseDocument_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private async void Export_Click(object sender, RoutedEventArgs e) => await GuardAsync(async () =>
    {
        ApplyProperties();
        if (Document?.Graph == null) return;
        bool shader = Document.Graph.IsShader;
        var dialog = new SaveFileDialog
        {
            InitialDirectory = System.IO.Path.GetDirectoryName(Document.FilePath),
            FileName = System.IO.Path.GetFileNameWithoutExtension(Document.FilePath) + (shader ? ".frag" : "_manual.krl"),
            Filter = shader ? "GLSL (*.frag)|*.frag|HLSL (*.hlsl)|*.hlsl" : "KRL (*.krl)|*.krl", DefaultExt = shader ? ".frag" : ".krl", AddExtension = true, OverwritePrompt = false
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string destination = shader ? System.IO.Path.ChangeExtension(dialog.FileName, dialog.FilterIndex == 2 ? ".hlsl" : ".frag") : dialog.FileName;
        await Document.ExportAsync(destination);
        EditorStatus.Text = shader ? "Шейдер экспортирован: " + destination : "Создана KRL-копия. Откройте её для ручного редактирования.";
    });

    private async void Editor_KeyDown(object sender, KeyEventArgs e)
    {
        if (capturingKeys != null) { CaptureKeyDown(e); return; }
        if (QuickSearchOverlay.Visibility == Visibility.Visible)
        {
            HandleQuickSearchKey(e);
            return;
        }
        if (CharacterPickerOverlay.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { CloseCharacterPicker(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape)
        {
            CancelPortDrag();
            FinishMarquee();
            pendingConnection = null;
            EditorStatus.Text = "Соединение отменено.";
            return;
        }

        var profile = EditorHotkeys.GetProfile(this);
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        string? action = EditorHotkeys.Match(key, Keyboard.Modifiers, profile);
        // Ctrl+X remains native Cut in text fields; it is the historical Redo alias only on graphs.
        if (action == "edit.redo" && key == Key.X && IsTextEditingSource(e.OriginalSource as DependencyObject) && EditorHotkeys.Keys(EditorHotkeys.Actions.Single(item => item.Id == "edit.redo"), profile) == "Ctrl+X;Ctrl+Y") return;
        if (action != null) { e.Handled = true; e.Handled = await ExecuteEditorActionAsync(action, e.OriginalSource as DependencyObject); }
        else
        {
            string? original = EditorHotkeys.Match(key, Keyboard.Modifiers, null);
            if (original != null && profile?.ContainsKey(original) == true && original.StartsWith("edit.")) e.Handled = true;
        }
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            EditorStatus.Text = ex.Message;
        }
    }

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            EditorStatus.Text = ex.Message;
        }
    }
}
