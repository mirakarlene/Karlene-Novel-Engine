// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace KNE.Tests;

public sealed class InspectorReferenceTests
{
    [Fact]
    public Task InspectDefaultBlocks() => WorkspaceTabsTests.Sta(async () =>
    {
        using var project = new TempProject();
        var output = Environment.GetEnvironmentVariable("KNE_INSPECTOR_AUDIT");
        var commands = BlockLibrary.Definitions;
        var scene = commands.Where(c => ShaderCommands.CanPlace(c.Kind, false)).Select(BlockLibrary.Create)
            .Append(new ScriptNode { Kind = ScriptNodeKind.Condition });
        await Capture("scene.knegraph", new() { Nodes = scene.ToList() });
        await Capture("effect.kneshader", new() { IsShader = true, Nodes = commands
            .Where(c => ShaderCommands.CanPlace(c.Kind, true)).Select(BlockLibrary.Create).ToList() });
        // Lua comments are detached notes rather than executable operations.
        await Capture("module.vlua", new() { IsVisualLua = true, Nodes = LuaPalette.Definitions.Select(c =>
            c.Kind==ScriptNodeKind.Comment ? new ScriptNode { Kind=c.Kind,Category=c.Group,Text=c.Description } :
                BlockLibrary.Create(c)).ToList() });

        async Task Capture(string name,VisualScript graph)
        {
            // Both processes consume the same bytes. Capture before selecting
            // anything, since WPF applies the previous draft on selection.
            for (int i=0;i<graph.Nodes.Count;i++)
            {
                var node=graph.Nodes[i];
                node.Id="block"+i;
                node.X=i%10*300;
                node.Y=i/10*320;
            }
            string source=graph.Serialize();
            var editor=new ScriptEditor();
            await editor.OpenAsync(project.ProjectPath,project.Write(name,source));
            var properties=WorkspaceTabsTests.Find<StackPanel>(editor,"PropertiesPanel");
            var reference=new Dictionary<string,string[]>();
            foreach (var node in graph.Nodes)
            {
                editor.SelectGraphBlocks([node.Id]);
                Assert.Equal(Visibility.Visible,properties.Visibility);
                var fields=Controls(properties).ToArray();
                Assert.Contains("button/DeleteBlockButton",fields);
                reference.Add(node.Id,fields);
            }
            if (!string.IsNullOrEmpty(output))
            {
                File.WriteAllText(Path.Combine(output,name),source);
                File.WriteAllText(Path.Combine(output,name+".json"),JsonSerializer.Serialize(reference));
            }
        }
    });

    private static IEnumerable<string> Controls(DependencyObject parent)
    {
        // Logical children exclude implementation parts of text boxes,
        // ComboBox templates and the contents of closed popups.
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<FrameworkElement>())
        {
            if (child.Visibility!=Visibility.Visible || child is System.Windows.Controls.Primitives.Popup) continue;
            var kind=child switch
            {
                TextBox=>"edit", ComboBox=>"select", CheckBox=>"toggle", Button=>"button", Slider=>"slider", _=>null
            };
            if (kind!=null) yield return kind+"/"+child.Name;
            else foreach (var field in Controls(child)) yield return field;
        }
    }
}
