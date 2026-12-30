// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using KNE.Plugins.Sdk;

namespace KNE.Player.Native;

internal sealed partial class GameProject
{
    internal ExtensionCatalog? Modules(ExtensionRole role) => HasExtensions
        ? ExtensionCatalog.Inspect(Root,role,"trusted",b=>ScriptProtection.Decode(b)) : null;
    private readonly Dictionary<string,int> ports=new(StringComparer.Ordinal);
    private readonly HashSet<string> blocks=new(StringComparer.Ordinal), screens=new(StringComparer.Ordinal);
    internal int PortCount(string id)=>ports.GetValueOrDefault(id,1);
    internal bool HasExtensions { get; private set; }

    private void SeparateModules(Dictionary<string,byte[]> files)
    {
        // Only plugin sources explicitly owned by a v2 manifest may leave the
        // normal KRL admission path. They must never join startup or scene code.
        const string prefix="plugins/";
        var allowed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file,data) in files.Where(p=>p.Key.EndsWith(".kneplugin.json",StringComparison.OrdinalIgnoreCase)))
        {
            if (!file.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || file[prefix.Length..].Contains('/'))
                throw Unsupported($"«{file}» — поместите манифест SDK v2 непосредственно в plugins.");
            try
            {
                var info=ExtensionManifest.Parse(data.AsSpan().StartsWith(Encoding.UTF8.Preamble) ?
                    data.AsSpan(Encoding.UTF8.Preamble.Length) : data);
                var source=info.Source.Replace('\\','/');
                if (!source.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) ||
                    source.Split('/').Any(s=>s is "" or "." or "..") ||
                    Path.GetExtension(source).ToLowerInvariant() is not (".cs" or ".lua" or ".vlua"))
                    throw Unsupported($"«{file}» — исходник расширения должен находиться в plugins.");
                if (!files.ContainsKey(source) && ScriptPaths.IsLuaPath(source))
                    source=Path.ChangeExtension(source,ScriptPaths.IsVisualLuaPath(source)?".lua":".vlua");
                if (!files.ContainsKey(source) || !allowed.Add(source))
                    throw Unsupported($"«{file}» — отсутствующий или повторный исходник {source}.");
                // Retain the declarations for KRL and graph validation only.
                // The live host still checks permissions before using them.
                foreach(var entry in info.Contributions)
                {
                    if (entry.Kind==ExtensionKind.Block) blocks.Add(entry.Id);
                    if (entry.Kind==ExtensionKind.GameScreen) screens.Add(entry.Id);
                }
                allowed.Add(file);
                HasExtensions=true;
            }
            catch(Exception e) when (e is System.Text.Json.JsonException or InvalidDataException)
            { throw Unsupported($"«{file}» — требуется SDK v2. {e.Message}"); }
        }
        foreach (var name in allowed) files.Remove(name);
        foreach (var name in files.Keys.Where(k=>k.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) &&
                     Path.GetExtension(k).ToLowerInvariant() is ".txt" or ".md").ToArray()) files.Remove(name);
        if (HasExtensions && !NativePolicy.Load(Root).AllowPlugins)
            throw Unsupported("Политика проекта запрещает расширения.");
    }
}
