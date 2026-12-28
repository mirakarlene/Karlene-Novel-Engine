// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using KNE.Editor.UI;
using Lidara.UI.Core;
using SkiaSharp;

namespace KNE.Tests.Phase9;

// Transition adapter. ScriptEditor owns the graph, field validation and undo.
// The retained view gets values and command keys, never controls or delegates
// capturing a particular option index. Only the current revision is callable.
internal sealed class InspectorBinding : IDisposable
{
    private sealed record Slot(string Key);
    private readonly ConditionalWeakTable<object,Slot> keys = new();
    private readonly Dictionary<string,Control> controls = [];
    private readonly Dictionary<string,Action<string>> cells = [];
    private readonly Dictionary<string,(DataGrid Table,object Row)> rowSelection = [];
    private readonly ScriptEditor editor;
    private readonly ScriptDocument document;
    private long revision = -1;
    private int sequence;
    private bool dirty = true, disposed, detached;
    private readonly Action detach;
    internal InspectorPanel Panel { get; }
    internal bool Alive => !disposed && editor.Document == document && !editor.DocumentLifetime.IsCancellationRequested;
    internal bool Current => Alive && revision == editor.InspectorRevision;

    internal InspectorBinding(ScriptEditor editor,IUiTextMetrics metrics,Action detach)
    {
        this.editor = editor;
        this.detach = detach;
        document = editor.Document!;
        Panel = new(metrics,Edit,Invoke,Move);
        editor.DocumentStateChanged += Changed;
    }

    private void Changed(object? sender,EventArgs e) => dirty = true;
    private string KeyFor(object item) => keys.GetValue(item,_ => new("field-"+(++sequence))).Key;
    internal string Key(string name) => controls.Single(p => p.Value.Name == name).Key;
    internal string Answer(int index) => KeyFor(editor.InspectorRows.ElementAt(index).Text);

    internal void Resize(UiViewport view,bool separate)
    {
        detached = separate;
        Panel.Resize(view,separate);
        Sync(force:true);
    }

    internal void Sync(bool force=false,string? focus=null)
    {
        if (!Alive) { Dispose(); return; }
        if (Current && Panel.Focused is {} key && rowSelection.TryGetValue(key,out var selection))
            selection.Table.SelectedItem = selection.Row;
        if (!force && !dirty && Current) return;
        dirty = false;
        revision = editor.InspectorRevision;
        controls.Clear();
        cells.Clear();
        rowSelection.Clear();
        List<InspectorField> items = [];
        if (editor.InspectedNode != null && !detached)
            items.Add(new("detach",InspectorKind.Button,"Отобразить в новом окне"));
        Read(editor.BlockPropertiesView.Content as FrameworkElement,items,"");
        if (!string.IsNullOrWhiteSpace(editor.EditorStatus.Text))
            items.Add(new("status",InspectorKind.Caption,editor.EditorStatus.Text));
        Panel.Set(revision,items,focus);
    }

    private static string Label(object? value) => value switch
    {
        TextBlock block => block.Text,
        ContentControl item => Label(item.Content),
        _ => value?.ToString() ?? ""
    };

    private void Read(FrameworkElement? element,List<InspectorField> output,string label)
    {
        if (element == null || element.Visibility != Visibility.Visible) return;
        if (element == editor.ChoiceRows)
        {
            int index = 0;
            foreach (var row in editor.InspectorRows)
            {
                string key = KeyFor(row.Text);
                controls.Add(key,row.Text);
                controls.Add("settings/"+key,row.Settings);
                controls.Add("remove/"+key,row.Remove);
                var target = editor.InspectedNode!.Options[index].Target;
                var next = document.Graph!.Nodes.FirstOrDefault(n => n.Id == target);
                uint color = (uint)(next == null ? SKColors.SlateGray : SKColor.Parse(BlockLibrary.ColorFor(next)));
                output.Add(new(key,InspectorKind.Answer,"Вариант "+(++index),row.Text.Text,
                    Color:color,Number:row.Numbered,Chevron:row.Chevron,
                    Expanded:row.Details.Visibility == Visibility.Visible,CanRemove:row.Remove.IsEnabled));
                Read(row.Details,output,"");
            }
            return;
        }
        if (element is Panel group)
        {
            foreach (var child in group.Children.OfType<FrameworkElement>())
            {
                if (child.Visibility != Visibility.Visible) continue;
                Read(child,output,label);
                if (child is TextBlock heading) label = heading.Text;
            }
            return;
        }
        if (element is Decorator border) { Read(border.Child as FrameworkElement,output,label); return; }
        string id = KeyFor(element);
        if (element is TextBlock text)
        {
            if (text.Text.Length > 0) output.Add(new(id,InspectorKind.Caption,text.Text));
            return;
        }
        if (element is Separator) { output.Add(new(id,InspectorKind.Divider,"")); return; }
        if (element is not Control control) return;
        string name = AutomationProperties.GetName(control);
        if (name.Length == 0) name = label.Length > 0 ? label : control.Name;
        controls.Add(id,control);
        bool disabled = !control.IsEnabled;
        switch (control)
        {
            case TextBox input:
                output.Add(new(id,InspectorKind.Edit,name,input.Text,disabled || input.IsReadOnly,input.AcceptsReturn));
                break;
            case ComboBox combo:
                string Display(object item)
                {
                    if (combo.DisplayMemberPath.Length == 0) return Label(item);
                    var property = TypeDescriptor.GetProperties(item)[combo.DisplayMemberPath];
                    return Label(property?.GetValue(item) ?? item);
                }
                var options = combo.Items.Cast<object>().Select(Display).ToArray();
                output.Add(new(id,InspectorKind.Select,name,options.ElementAtOrDefault(combo.SelectedIndex) ?? "",
                    disabled,Options:options,Index:combo.SelectedIndex));
                break;
            case ToggleButton toggle:
                string title = Label(toggle.Content);
                output.Add(new(id,InspectorKind.Toggle,title.Length == 0 ? name : title,
                    (toggle.IsChecked == true).ToString(),disabled));
                break;
            case Button button:
                output.Add(new(id,InspectorKind.Button,Label(button.Content),Disabled:disabled));
                break;
            case Slider slider:
                output.Add(new(id,InspectorKind.Slider,name,slider.Value.ToString(CultureInfo.InvariantCulture),
                    disabled,Min:slider.Minimum,Max:slider.Maximum));
                break;
            case DataGrid table:
                // Row commands keep the original collection and SelectedItem.
                // A detached editor must not create another data view or undo stack.
                // The WPF grid is never arranged on the SDL path. DisplayIndex
                // can still be -1, so preserve the declared column order.
                var columns = table.Columns.OfType<DataGridTextColumn>().ToArray();
                foreach (var column in columns)
                    output.Add(new(KeyFor(column),InspectorKind.Caption,Label(column.Header),Column:Array.IndexOf(columns,column)));
                foreach (var row in table.Items)
                foreach (var column in columns)
                {
                    if (column.Binding is not Binding binding) continue;
                    var property = TypeDescriptor.GetProperties(row)[binding.Path.Path]!;
                    string key = KeyFor(row)+"-"+KeyFor(column);
                    rowSelection[key] = (table,row);
                    output.Add(new(key,InspectorKind.Edit,Label(column.Header),Label(property.GetValue(row)),disabled,
                        Column:Array.IndexOf(columns,column)));
                    cells[key] = value =>
                    {
                        table.SelectedItem = row;
                        property.SetValue(row,value);
                        editor.ApplyInspectorCell(CellProxy(row,column));
                    };
                }
                break;
        }
    }

    private readonly ConditionalWeakTable<object,Dictionary<DataGridColumn,TextBox>> proxies = new();
    private TextBox CellProxy(object row,DataGridColumn column)
    {
        var map = proxies.GetOrCreateValue(row);
        if (!map.TryGetValue(column,out var proxy)) map[column] = proxy = new();
        return proxy;
    }

    private void Edit(string key,string value)
    {
        if (!Current) return;
        if (cells.TryGetValue(key,out var cell)) cell(value);
        else if (controls.TryGetValue(key,out var control) && control.IsEnabled)
        {
            switch (control)
            {
                case TextBox text when !text.IsReadOnly:
                    if (text.MaxLength == 0 || value.Length <= text.MaxLength) text.Text = value;
                    break;
                case ComboBox combo when int.TryParse(value,out int index) && (uint)index < combo.Items.Count:
                    combo.SelectedIndex = index;
                    break;
                case Slider slider: slider.Value = double.Parse(value,CultureInfo.InvariantCulture); break;
            }
        }
        Sync(true);
    }

    private void Invoke(string key)
    {
        if (!Current) return;
        editor.EndInspectorTyping();
        if (key == "detach") { detach(); return; }
        string? focus = null;
        if (key is "undo" or "redo")
            editor.HandleGraphShortcut(key == "undo" ? System.Windows.Input.Key.Z : System.Windows.Input.Key.Y,
                ModifierKeys.Control,editor);
        else if (controls.TryGetValue(key,out var control) && control.IsEnabled)
        {
            int index = key.StartsWith("remove/") ?
                editor.InspectorRows.ToList().FindIndex(r => r.Remove == control) : -1;
            if (control is ToggleButton toggle) toggle.IsChecked = toggle is RadioButton || toggle.IsChecked != true;
            if (control is ButtonBase button) button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (control == editor.AddChoiceOptionButton) focus = Answer(editor.InspectorRows.Count()-1);
            if (index >= 0) focus = Answer(Math.Min(index,editor.InspectorRows.Count()-1));
        }
        Sync(true,focus);
    }

    private void Move(string from,string to)
    {
        if (!Current || controls.GetValueOrDefault(from) is not TextBox source ||
            controls.GetValueOrDefault(to) is not TextBox destination) return;
        if (editor.MoveInspectorRow(source,destination)) Sync(true,from);
    }

    public void Dispose()
    {
        if (disposed) return;
        if (Alive) editor.EndInspectorTyping();
        disposed = true;
        editor.DocumentStateChanged -= Changed;
        controls.Clear();
        cells.Clear();
        rowSelection.Clear();
        Panel.Dispose();
    }
}
#endif
