// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace KNE;

public partial class MainWindow
{
    private async void SceneEditor_SubsystemRequested(object? sender, string nodeId)
    {
        if (currentProject is not { } project || sender is not ScriptEditor editor) return;
        await RunOperationAsync(async () =>
        {
            var node = editor.Document?.Graph?.Nodes.SingleOrDefault(node => node.Id == nodeId && node.Kind is ScriptNodeKind.Subsystem or ScriptNodeKind.ShaderContainer or ScriptNodeKind.CallVisualLua);
            if (node == null) return;
            if (node.Kind == ScriptNodeKind.CallVisualLua)
            {
                if (string.IsNullOrWhiteSpace(node.Path)) return;
                string module = PathSafety.ResolveRelative(project.Path, node.Path);
                if (!ScriptDocument.IsVisualLuaPath(module)) throw new InvalidDataException("Выберите модуль .vlua.");
                await OpenScriptAsync(module);
                return;
            }
            bool shader = node.Kind == ScriptNodeKind.ShaderContainer;
            string path;
            if (string.IsNullOrWhiteSpace(node.Path))
            {
                var dialog = new SaveFileDialog { Title = "Создать или открыть подсистему", InitialDirectory = shader ? ProjectShaderPaths.Directory(project.Path) : project.Path, FileName = shader ? "subsystem.kneshader" : "subsystem.knegraph", DefaultExt = shader ? ".kneshader" : ".knegraph", Filter = shader ? "Шейдерная блок-схема (*.kneshader)|*.kneshader" : "Блок-схема KNE (*.knegraph)|*.knegraph", OverwritePrompt = false };
                if (dialog.ShowDialog(this) != true) return;
                path = ProjectShaderPaths.NewFile(project.Path, dialog.FileName, shader);
            }
            else
            {
                path = PathSafety.ResolveRelative(project.Path, node.Path);
                if (shader && !File.Exists(path)) path = ProjectShaderPaths.NewFile(project.Path, path, true);
            }
            if (shader != ScriptDocument.IsShaderPath(path)) throw new InvalidDataException("Контейнер шейдера требует .kneshader; игровая подсистема — .knegraph.");
            await SubsystemFiles.EnsureAsync(project.Path, path, lifetime.Token);
            editor.SetSubsystemPath(nodeId, Path.GetRelativePath(project.Path, path).Replace('\\', '/'));
            if (!await OpenProjectAsync(project.Path)) return;
            await OpenScriptAsync(path);
        }, "Открытие подсистемы…");
    }
}
