// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows.Media;

namespace KNE;

public sealed partial class VisualScript
{
    internal ScriptCompilation CompileScene(bool editorPreview = false, bool subsystem = false)
    {
        // Preserve the host's ordered validation, then detach the revision. In particular,
        // loading a draft again would normalize legacy commands before generating code.
        ValidateStructure();
        return HostCompiler.Instance.Emit(CaptureDraft(), editorPreview, subsystem);
    }

    private sealed class HostCompiler : ScriptCompiler
    {
        internal static readonly HostCompiler Instance = new();

        internal ScriptCompilation Emit(GraphDocument graph, bool preview, bool subsystem) =>
            CompileValidated(graph, preview, subsystem);

        // Only errors need a localized block title. Reuse the host's catalog without
        // retaining an editor node or referencing presentation types in the compiler.
        protected override string Title(GraphNode node) =>
            new ScriptNode { Kind = node.Kind, Plugin = node.Plugin, Lua = node.Lua, Path = node.Path }.Title;

        protected override bool IsKeyCombination(string keys) => TriggerSettings.NormalizeKeys(keys).Contains('+');

        protected override bool IsFlashColor(string value) => ColorConverter.ConvertFromString(value) is Color;
    }
}
