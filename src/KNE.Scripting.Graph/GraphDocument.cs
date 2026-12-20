// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using System.Text.Json.Serialization;

namespace KNE;

public sealed record LuaCommentPlacement(string Id, string Node, string Part, int Offset, string Original);

/// <summary>Portable scene, Visual Lua or shader draft. No compiler or window is needed to edit it.</summary>
public sealed class GraphDocument : GraphDocumentData
{
    [JsonPropertyOrder(1)] public List<GraphNode> Nodes { get; set; } = [];
    protected override IReadOnlyList<GraphNodeData> Commands => Nodes;

    public static JsonSerializerOptions JsonOptions => SerializerOptions;
    public static GraphDocument Parse(string json) => Read<GraphDocument>(json);
    public string Serialize() => Write();
}

/// <summary>Versioned source document for a visual scene. Layout is independent of execution order.</summary>
public abstract class GraphDocumentData
{
    public const int DefaultBlockLimit = 500;
    public const int ExtendedBlockLimit = 1000;
    protected int DocumentCapacity => IsShader || IsVisualLua ? DefaultBlockLimit : ExtendedBlockLimit;
    /// <summary>Shader graphs use data ports and never export a Lua entry point.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsShader { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsVisualLua { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LuaTrailingSource { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LuaCommentPlacement>? LuaComments { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LuaEncoding { get; set; }
    /// <summary>The persisted schema version; this editor supports version 1.</summary>
    public int Version { get; set; } = 1;

    /// <summary>The global function exported by this graph; main is the unique game entry point.</summary>
    public string FunctionName { get; set; } = "main";

    /// <summary>Blocks in arbitrary storage order. Connections determine execution order.</summary>
    protected abstract IReadOnlyList<GraphNodeData> Commands { get; }
    /// <summary>Live view for synchronous readers of either document type. Capture a revision before switching threads.</summary>
    public IReadOnlyList<GraphNodeData> GetNodes() => Commands;

    [JsonIgnore] public int? InitPriority => Commands.FirstOrDefault(node => node.Kind == ScriptNodeKind.Initialization)?.InitPriority;

    /// <summary>Readable JSON with named enums and rejection of unsupported fields.</summary>
    protected static JsonSerializerOptions SerializerOptions { get; } = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    /// <summary>Reads a document, rejecting unknown versions and malformed structural data.</summary>
    /// <param name="json">The source document in JSON format.</param>
    /// <returns>A structurally valid graph, which may still be an unfinished draft.</returns>
    protected static T Read<T>(string json) where T : GraphDocumentData
    {
        try
        {
            var script = JsonSerializer.Deserialize<T>(json, SerializerOptions)
                         ?? throw new InvalidDataException("Блок-схема не должна содержать null.");
            script.NormalizeLoadedDraft();
            return script;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Некорректная блок-схема: " + ex.Message, ex);
        }
    }

    // Only imports normalize legacy commands. Saving a live draft must never rewrite it.
    protected void NormalizeLoadedDraft()
    {
        SetShaderContext(this);
        if (!IsShader) DetachLegacyComments();
        foreach (var node in Commands?.Where(node => node != null && node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene) ?? []) node.Category = "flows";
        foreach (var node in Commands?.Where(node => node is { Kind: ScriptNodeKind.ConsoleWrite, Category: "narrative" }) ?? [])
            node.Category = "meta_system";
        // Both legacy categories compared a state value to a literal. Preserve the operation,
        // ports and IDs while moving it to the current narrative branching command.
        foreach (var node in Commands?.Where(node => node != null && node.Kind == ScriptNodeKind.Condition) ?? [])
        { node.Kind = ScriptNodeKind.Branching; node.Category = "narrative"; }
        ValidateStructure();
    }

    /// <summary>Serializes an editable draft. Unconnected blocks are permitted until compilation.</summary>
    /// <returns>Versioned JSON containing commands, connections, and layout.</returns>
    protected string Write()
    {
        ValidateStructure();
        return JsonSerializer.Serialize(this, GetType(), SerializerOptions);
    }

    public void ValidateStructure()
    {
        SetShaderContext(this);
        if (Version != 1) throw new InvalidDataException("Неподдерживаемая версия блок-схемы.");
        if (IsVisualLua && IsShader || LuaTrailingSource != null && (!IsVisualLua || LuaTrailingSource.Length > 8 * 1024 * 1024))
            throw new InvalidDataException("Некорректный формат Visual Lua.");
        if (LuaEncoding != null && (!IsVisualLua || LuaEncoding is not ("utf8-bom" or "utf16-le" or "utf16-be" or "utf32-le" or "utf32-be")))
            throw new InvalidDataException("Неизвестная кодировка исходного файла Lua.");
        if (!LuaSource.IsIdentifier(FunctionName)) throw new InvalidDataException("Имя функции блок-схемы: латинские буквы, цифры и _, без цифры в начале и ключевых слов Lua.");
        if (Commands == null || Commands.Count > DocumentCapacity) throw new InvalidDataException($"Допускается не более {DocumentCapacity} блоков.");
        if (Commands.Count(node => node?.Kind == ScriptNodeKind.Initialization) > 1)
            throw new InvalidDataException("В файле разрешён один блок «Инициализация».");
        var ids = new HashSet<string>(Commands.Count, StringComparer.Ordinal);
        foreach (var node in Commands)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.Id) || node.Id.Length > 80 || !ids.Add(node.Id))
                throw new InvalidDataException("У каждого блока должен быть уникальный непустой идентификатор.");
            node.ValidateStructure(IsVisualLua, IsShader);
        }
        if (Commands.FirstOrDefault(node => node.Kind == ScriptNodeKind.Initialization) is { } initialization &&
            Commands.SelectMany(node => node.Outputs()).Any(output => output.Target == initialization.Id))
            initialization.Fail("блок инициализации не имеет входов");
    }

    // The same container has flow ports in a scene and data ports in a shader.
    // This derived state is absent from JSON and must also be set on detached copies.
    protected static void SetShaderContext(GraphDocumentData document)
    {
        foreach (var node in document.Commands ?? [])
            if (node != null) node.ShaderInvocation = !document.IsShader && node.Kind == ScriptNodeKind.ShaderContainer;
    }

    private void DetachLegacyComments()
    {
        if (Commands == null || !Commands.Any(node => node?.Kind == ScriptNodeKind.Comment)) return;
        // A bad identifier must still be reported by the normal structural pass.
        if (Commands.Any(node => node == null || node.Id == null) || Commands.Select(node => node.Id).Distinct().Count() != Commands.Count) return;
        var map = Commands.ToDictionary(node => node.Id, StringComparer.Ordinal);
        foreach (var node in Commands.Where(node => node.Kind != ScriptNodeKind.Comment))
        {
            var outputs = node.Ports();
            for (int i = 0; i < outputs.Count; i++)
            {
                string? original = node.OutputTarget(outputs[i]);
                string? target = original;
                HashSet<string>? seen = null;
                while (target != null && map.TryGetValue(target, out var next) && next.Kind == ScriptNodeKind.Comment)
                {
                    if (!(seen ??= new(StringComparer.Ordinal)).Add(target)) throw new InvalidDataException("Циклическая цепочка комментариев в старой схеме.");
                    target = next.Next;
                }
                if (target != original) node.SetOutput(i, target);
            }
        }
        foreach (var note in Commands.Where(node => node.Kind == ScriptNodeKind.Comment)) { note.Next = note.True = note.False = null; note.DetachOptions(); }
    }
}
