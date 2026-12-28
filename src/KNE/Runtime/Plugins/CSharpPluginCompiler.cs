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
using KNE.Plugins.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace KNE;

/// <summary>Compiles project-owned C# source in memory, without invoking an installed SDK or writing executable files.</summary>
internal sealed class CSharpPluginCompiler(PluginApi? owner = null) : IDisposable
{
    private readonly Dictionary<string, CompiledPlugin<IKnePlugin>> cache = new(StringComparer.Ordinal);
    private static readonly Lazy<MetadataReference[]> References = new(CreateReferences);

    public void Execute(string relativePath, string source, IPluginContext context, StartupTrace? trace = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        context.CancellationToken.ThrowIfCancellationRequested();
        string key = relativePath + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        if (!cache.TryGetValue(key, out var plugin))
        {
            plugin = Compile<IKnePlugin>(relativePath, source, context.CancellationToken, trace);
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

    // V2 shares Roslyn and the collectible loader, but the compile-time surface
    // excludes the host, v1 and the project's other extensions. The editor
    // supplies the optional UI references only for a declared component.
    // C# still requires trust: reference filtering is not process isolation.
    internal static CompiledPlugin<IExtension> CompileExtension(string path, string source, CancellationToken token, bool component)
        => Compile<IExtension>(path, source, token, null, component);

    private static CompiledPlugin<T> Compile<T>(string path, string source, CancellationToken cancellationToken,
        StartupTrace? trace, bool component = false) where T : class
    {
        SyntaxTree tree;
        using (trace?.Stage("Roslyn · разбор исходника"))
            tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8),
                new CSharpParseOptions(LanguageVersion.CSharp12), path, cancellationToken: cancellationToken);
        string name = "KnePlugin_" + Guid.NewGuid().ToString("N");
        MetadataReference[] references;
        using (trace?.Stage("Roslyn · подготовка ссылок на .NET"))
            references = typeof(T) == typeof(IExtension) ? ExtensionReferences.Value : References.Value;
#if KNE_LIDARA_HOST && !KNE_PLAYER
        if (component) references = ComponentReferences.Value;
#else
        if (component) throw new NotSupportedException("Компоненты Lidara.UI недоступны в этом хосте.");
#endif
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
#if KNE_LIDARA_HOST && !KNE_PLAYER
            if (component) Plugins.Sdk.Lidara.LidaraViews.CheckReferences(assembly.GetReferencedAssemblies());
#endif
            using var initialization = trace?.Stage("Создание экземпляра " + typeof(T).Name);
            var implementations = assembly.GetTypes().Where(t => t.IsPublic && !t.IsAbstract && !t.IsGenericTypeDefinition &&
                typeof(T).IsAssignableFrom(t)).ToArray();
            if (implementations.Length != 1)
                throw new PluginSourceException(path, null, $"C#-файл должен объявлять ровно один public класс {typeof(T).Name}.");
#if KNE_LIDARA_HOST && !KNE_PLAYER
            if (component && !typeof(Plugins.Sdk.Lidara.ILidaraViewProvider).IsAssignableFrom(implementations[0]))
                throw new PluginSourceException(path, null, "Для компонента требуется ILidaraViewProvider.");
#endif
            var constructor = implementations[0].GetConstructor(Type.EmptyTypes)
                ?? throw new PluginSourceException(path, null, $"{typeof(T).Name} требует public конструктор без параметров.");
            cancellationToken.ThrowIfCancellationRequested();
            return new(loadContext, (T)constructor.Invoke(null));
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

    private static readonly Lazy<MetadataReference[]> ExtensionReferences = new(() =>
    {
        var platform = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "";
        return platform.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(IsFramework).Append(typeof(IExtension).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(ReadReference).ToArray();
    });

#if KNE_LIDARA_HOST && !KNE_PLAYER
    private static readonly Lazy<MetadataReference[]> ComponentReferences = new(() =>
        [.. ExtensionReferences.Value, ReadReference(typeof(Plugins.Sdk.Lidara.ILidaraViewProvider).Assembly.Location),
            ReadReference(typeof(global::Lidara.UI.Core.UiElement).Assembly.Location)]);
#endif

    private static bool IsFramework(string? path)
    {
        string? name = Path.GetFileNameWithoutExtension(path);
        return name is "mscorlib" or "netstandard" or "Microsoft.CSharp" or "System" ||
            name?.StartsWith("System.", StringComparison.Ordinal) == true &&
            name is not ("System.Xaml" or "System.Windows") &&
            !name.StartsWith("System.Windows.", StringComparison.Ordinal);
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
    }

    private static MetadataReference ReadReference(string path)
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

    internal sealed record CompiledPlugin<T>(AssemblyLoadContext Context, T Instance);
}

internal sealed class PluginSourceException(string file, int? line, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public string File { get; } = file;
    public int? Line { get; } = line;
}
