// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("KNE.Tests")]

// Both KNE.dll and the standalone Game.dll used to define these public types.
// Keep their metadata references valid for callers built before the split.
[assembly: TypeForwardedTo(typeof(KNE.PathSafety))]
[assembly: TypeForwardedTo(typeof(KNE.ResourcePaths))]
[assembly: TypeForwardedTo(typeof(KNE.ScriptNodeKind))]
[assembly: TypeForwardedTo(typeof(KNE.ScriptEndAction))]
[assembly: TypeForwardedTo(typeof(KNE.ScriptValueKind))]
[assembly: TypeForwardedTo(typeof(KNE.ScriptComparison))]
[assembly: TypeForwardedTo(typeof(KNE.LuaSource))]
[assembly: TypeForwardedTo(typeof(KNE.LuaFunctionDeclaration))]
[assembly: TypeForwardedTo(typeof(KNE.LuaSyntax))]
[assembly: TypeForwardedTo(typeof(KNE.LuaTokenKind))]
[assembly: TypeForwardedTo(typeof(KNE.LuaToken))]
[assembly: TypeForwardedTo(typeof(KNE.LuaIndentation))]
[assembly: TypeForwardedTo(typeof(KNE.InlineText))]
[assembly: TypeForwardedTo(typeof(KNE.InlineTextRun))]
[assembly: TypeForwardedTo(typeof(KNE.InlineTextDocument))]
[assembly: TypeForwardedTo(typeof(KNE.InlineTextValue))]
[assembly: TypeForwardedTo(typeof(KNE.InlineTextPause))]
[assembly: TypeForwardedTo(typeof(KNE.ProjectConfiguration))]
[assembly: TypeForwardedTo(typeof(KNE.ProjectAuthoringMode))]
[assembly: TypeForwardedTo(typeof(KNE.ProjectMetadata))]
[assembly: TypeForwardedTo(typeof(KNE.GameInfo))]
[assembly: TypeForwardedTo(typeof(KNE.EntryPoints))]
