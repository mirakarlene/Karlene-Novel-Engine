// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using Lidara.UI.Core;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static async Task VerifyInspectorFields(ScriptEditor editor,InspectorHost host)
    {
        var panel = host.Panel;
        var binding = host.Binding;
        ScriptNode Current() => editor.InspectedNode!;
        void Add(ScriptNodeKind kind)
        {
            editor.AddBlock(kind);
            host.Refresh();
            Assert.Equal(kind,Current().Kind);
        }
        void Value(string key,string value)
        {
            panel.Focus(key);
            Assert.True(panel.Root.Input.SetValue(panel.Root.Input.Focused,value));
            host.Refresh();
        }
        void Edit(string name,string value) => Value(binding.Key(name),value);
        Add(ScriptNodeKind.While);
        Edit("VariableInput","coins");
        Assert.Equal("coins",Current().Variable);
        Add(ScriptNodeKind.Arithmetic);
        Edit("CalculationAInput","17");
        Assert.Equal("17",Current().Calculation!.A);
        Add(ScriptNodeKind.WeightedRandom);
        var cells = panel.Fields.Where(f => f.Kind == InspectorKind.Edit && f.Column >= 0).ToArray();
        Assert.Equal(4,cells.Length);
        Value(cells[1].Key,"0.75");
        Assert.Equal(.75,Current().Calculation!.Weights[0].Weight);
        // Selecting another row without editing must target that row.
        panel.Focus(cells[2].Key);
        host.Refresh();
        void Button(string caption)
        {
            panel.Focus(panel.Fields.Single(f => f.Name == caption && f.Kind == InspectorKind.Button).Key);
            panel.Key(UiKey.Enter);
        }
        Button("− Строка");
        Assert.Equal(2,panel.Fields.Count(f => f.Column >= 0 && f.Kind == InspectorKind.Edit));
        Button("+ Строка");
        Assert.Equal(4,panel.Fields.Count(f => f.Column >= 0 && f.Kind == InspectorKind.Edit));
        Button("Применить свойства");
        Assert.Equal(.75,Current().Calculation!.Weights[0].Weight);
        Add(ScriptNodeKind.Formula);
        Value(panel.Fields.Single(f => f.Column == 1 && f.Kind == InspectorKind.Edit).Key,"42");
        Assert.Equal("42",Current().Calculation!.Steps[0].Expression);
        Add(ScriptNodeKind.TextInput);
        Edit("InputPlaceholder","Ваше имя");
        Assert.Equal("Ваше имя",Current().Input!.Placeholder);
        int applied = Current().Input!.MaximumLength;
        Edit("InputMaximumLength","0");
        Assert.Equal(applied,Current().Input!.MaximumLength);
        Assert.Equal("0",panel.Editor(binding.Key("InputMaximumLength")).Value);
        // A failed commit on a real canvas selection must not discard
        // the invalid text or start moving the other card.
        var start = host.Canvas.Index.Blocks.First(b => b.Id == "start");
        var surface = host.Canvas.View;
        var point = surface.Viewport.Projection.Map(surface.Camera.Map(
            new(start.Box.X+30,start.Box.Y+20,1,1)));
        host.Input(new(Graphics.Sdl.WindowAction.Press,X:point.X,Y:point.Y));
        host.Input(new(Graphics.Sdl.WindowAction.Release,X:point.X,Y:point.Y));
        Assert.Equal(ScriptNodeKind.TextInput,Current().Kind);
        Assert.Equal(binding.Key("InputMaximumLength"),panel.Focused);
        Assert.Equal("0",panel.Editor(panel.Focused!).Value);
        Edit("InputMaximumLength","73");
        Assert.Equal(73,Current().Input!.MaximumLength);
        host.Input(new(Graphics.Sdl.WindowAction.Press,X:point.X,Y:point.Y));
        host.Input(new(Graphics.Sdl.WindowAction.Release,X:point.X,Y:point.Y));
        Assert.Equal(start.Id,Current().Id);
        Add(ScriptNodeKind.Dialogue);
        Edit("SceneTextInput","Новая реплика");
        Assert.Equal("Новая реплика",Current().Text);
        Add(ScriptNodeKind.ShaderContainer);
        Edit("ShaderPathInput","game/test.kneshader");
        Assert.Equal("game/test.kneshader",Current().Path);

        var previous = PluginCatalog.Current;
        using var api = new PluginApi(System.IO.Path.GetDirectoryName(editor.Document!.FilePath)!,true);
        try
        {
            var definition = new PluginBlock("test.properties","Параметры","logic",Parameters:[
                new("caption","Заголовок",Default:"Старый"),
                new("amount","Количество","slider","2",0,10),
                new("mode","Режим","choice","first",Choices:["first","second"]),
                new("enabled","Активен","boolean","false")]);
            api.RegisterBlock(definition,(_,_) => 1);
            PluginCatalog.Current = api;
            editor.AddBlock(new(ScriptNodeKind.Plugin,"logic",definition.Title,"",definition.Color,definition));
            host.Refresh();
            string Field(InspectorKind kind) => panel.Fields.Single(f => f.Kind == kind).Key;
            Value(Field(InspectorKind.Edit),"Новый");
            panel.Focus(Field(InspectorKind.Slider));
            panel.Key(UiKey.Right);
            var mode = Field(InspectorKind.Select);
            panel.Focus(mode);
            panel.Key(UiKey.Enter);
            panel.Focus("option/1/"+mode);
            panel.Key(UiKey.Enter);
            panel.Focus(Field(InspectorKind.Toggle));
            panel.Key(UiKey.Space);
            panel.Focus(binding.Key("ApplyPropertiesButton"));
            panel.Key(UiKey.Enter);
            var parameters = Current().Plugin!.Parameters;
            Assert.Equal("Новый",parameters["caption"]!.GetValue<string>());
            Assert.Equal(2.1,parameters["amount"]!.GetValue<double>(),6);
            Assert.Equal("second",parameters["mode"]!.GetValue<string>());
            Assert.True(parameters["enabled"]!.GetValue<bool>());
            await editor.SaveAsync();
        }
        finally { PluginCatalog.Current = previous; }
        editor.SelectGraphBlocks(["dialogue"]);
        host.Refresh();
    }
}
#endif
