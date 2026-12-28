// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace KNE;

/// <summary>Compiles project-owned C# source in memory, without invoking an installed SDK or writing executable files.</summary>
internal sealed class CSharpPluginCompiler(PluginApi? owner = null) : IDisposable
{
    private readonly Dictionary<string, CompiledPlugin> cache = new(StringComparer.Ordinal);
    private static readonly Lazy<MetadataReference[]> References = new(CreateReferences);

    public void Execute(string relativePath, string source, IPluginContext context, StartupTrace? trace = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        context.CancellationToken.ThrowIfCancellationRequested();
        string key = relativePath + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        if (!cache.TryGetValue(key, out var plugin))
        {
            plugin = Compile(relativePath, source, context.CancellationToken, trace);
            cache.Add(key, plugin);
            // Register before Execute so a partial registration is also cleaned up.
            if (owner != null && plugin.Instance is IDisposable resource) owner.Own(resource);
        }
        using var execute = trace?.Stage("Вызов IKnePlugin.Execute");
        var api = trace == null ? null : context.Api;
        var priorTrace = api?.StartupTrace;
        if (api != null) api.StartupTrace = execute?.Children;
        try { plugin.Instance.Execute(context); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new PluginSourceException(relativePath, FindLine(error, relativePath),
                "Ошибка C#-плагина: " + error.Message, error);
        }
        finally { if (api != null) api.StartupTrace = priorTrace; }
    }

    private static CompiledPlugin Compile(string path, string source, CancellationToken cancellationToken, StartupTrace? trace)
    {
        SyntaxTree tree;
        using (trace?.Stage("Roslyn · разбор исходника"))
            tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8),
                new CSharpParseOptions(LanguageVersion.CSharp12), path, cancellationToken: cancellationToken);
        string name = "KnePlugin_" + Guid.NewGuid().ToString("N");
        MetadataReference[] references;
        using (trace?.Stage("Roslyn · подготовка ссылок на .NET"))
            references = References.Value;
        using var assemblyStream = new MemoryStream();
        using var symbolsStream = new MemoryStream();
        EmitResult emitted;
        using (trace?.Stage("Roslyn · компиляция DLL и PDB"))
        {
            var compilation = CSharpCompilation.Create(name, [tree], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug,
                    deterministic: true, nullableContextOptions: NullableContextOptions.Enable));
            emitted = compilation.Emit(assemblyStream, symbolsStream,
                options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb), cancellationToken: cancellationToken);
        }
        if (!emitted.Success)
        {
            var errors = emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(30).ToArray();
            var first = errors.FirstOrDefault();
            int? line = first?.Location.IsInSource == true ? first.Location.GetLineSpan().StartLinePosition.Line + 1 : null;
            throw new PluginSourceException(path, line, "Не удалось скомпилировать C#-плагин:\n" + string.Join("\n", errors.Select(d => d.ToString())));
        }
        var loadContext = new AssemblyLoadContext(name, isCollectible: true);
        Assembly? assembly = null;
        try
        {
            assemblyStream.Position = 0;
            symbolsStream.Position = 0;
            using (trace?.Stage(".NET · загрузка DLL плагина"))
                assembly = loadContext.LoadFromStream(assemblyStream, symbolsStream);
            using var initialization = trace?.Stage("Создание экземпляра IKnePlugin");
            var implementations = assembly.GetTypes().Where(t => t.IsPublic && !t.IsAbstract && !t.IsGenericTypeDefinition &&
                typeof(IKnePlugin).IsAssignableFrom(t)).ToArray();
            if (implementations.Length != 1)
                throw new PluginSourceException(path, null, "C#-файл должен объявлять ровно один public класс IKnePlugin.");
            var constructor = implementations[0].GetConstructor(Type.EmptyTypes)
                ?? throw new PluginSourceException(path, null, "IKnePlugin требует public конструктор без параметров.");
            return new(loadContext, (IKnePlugin)constructor.Invoke(null));
        }
        catch (Exception error)
        {
            PluginAssemblyLifetime.Unload(loadContext, assembly);
            if (error is PluginSourceException) throw;
            throw new PluginSourceException(path, FindLine(error, path), "Не удалось создать C#-плагин: " + (error.InnerException?.Message ?? error.Message), error);
        }
    }

    private static int? FindLine(Exception error, string path)
    {
        for (Exception? current = error; current != null; current = current.InnerException)
        {
            var frame = new StackTrace(current, true).GetFrames()?.FirstOrDefault(f =>
                string.Equals(f.GetFileName(), path, StringComparison.OrdinalIgnoreCase) && f.GetFileLineNumber() > 0);
            if (frame != null) return frame.GetFileLineNumber();
        }
        return null;
    }

    private static MetadataReference[] CreateReferences()
    {
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            // Roslyn needs the defining assembly as well as the host's type forwarder.
            .Append(typeof(IKnePlugin).Assembly.Location)
            .Append(typeof(PluginDescriptor).Assembly.Location)
            .Append(typeof(PathSafety).Assembly.Location)
            .Append(typeof(StoryAction).Assembly.Location)
            .Append(typeof(ResourcePaths).Assembly.Location)
            .Append(typeof(ScriptNodeKind).Assembly.Location)
            .Append(typeof(ScriptCompiler).Assembly.Location)
            .Append(typeof(ShaderCompiler).Assembly.Location)
            .Append(typeof(LuaSource).Assembly.Location)
            .Append(typeof(ProjectConfiguration).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return paths.Select(ReadReference).ToArray();

        static MetadataReference ReadReference(string path)
        {
            // Roslyn's default reference API copies every complete DLL into
            // native memory. A plugin needs their metadata for compilation;
            // keep those smaller snapshots and close each file immediately.
            using var input = File.OpenRead(path);
            var metadata = AssemblyMetadata.CreateFromStream(input, PEStreamOptions.PrefetchMetadata | PEStreamOptions.LeaveOpen);
            try
            {
                var reader = metadata.GetModules()[0].GetMetadataReader();
                if (!reader.AssemblyFiles.Any(handle => reader.GetAssemblyFile(handle).ContainsMetadata))
                    return metadata.GetReference(filePath: path);
            }
            catch { metadata.Dispose(); throw; }
            // Preserve netmodule resolution for multi-module references.
            metadata.Dispose();
            return AssemblyMetadata.CreateFromFile(path).GetReference(filePath: path);
        }
    }

    private bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var plugin in cache.Values)
        {
            try
            {
                if (owner == null && plugin.Instance is IDisposable resource) resource.Dispose();
            }
            catch (Exception error) { EngineDiagnostics.Trace("Освобождение плагина", error.Message); }
            finally { PluginAssemblyLifetime.Unload(plugin.Context, plugin.Instance.GetType().Assembly); }
        }
        cache.Clear();
    }

    private sealed record CompiledPlugin(AssemblyLoadContext Context, IKnePlugin Instance);
}

internal sealed class PluginSourceException(string file, int? line, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public string File { get; } = file;
    public int? Line { get; } = line;
}
