// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>One declaration in catalog order. Path is the Lua chunk name without the @ prefix.</summary>
public readonly record struct StoryFunction(string Name, string Path, int Line);

/// <summary>One prepared revision. The executor owns the VM and consumes sources under its session gate.</summary>
public sealed record StoryProgram(
    IReadOnlyList<StoryFunction> Functions,
    IReadOnlyList<string> Initialization,
    string EntryPath,
    string? DebugFile,
    string ModulePath,
    bool StepCommands,
    bool SceneTest,
    string Fingerprint,
    IStoryProgramSource Source);

/// <summary>Host services for deferred chunks, entry validation and original frame identities.</summary>
public interface IStoryProgramSource
{
    IEnumerable<string> OpeningScenes();
    string PreMenuPath();
    string EntryFunction(string path, bool preMenu);
    string ChunkPath(string path);
    string SceneCode(string path);
    string SubsystemCode(string path);
    FrameIdentity? ResolveFrame(string? file, int? line, string? node = null, int? functionLine = null, string? key = null);
}
