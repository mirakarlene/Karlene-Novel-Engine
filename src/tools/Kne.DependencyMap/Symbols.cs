// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Access = Microsoft.CodeAnalysis.Accessibility;

namespace Kne.DependencyMap;

internal sealed partial class Report
{
    private static string Name(INamedTypeSymbol symbol) => symbol.OriginalDefinition.ToDisplayString();
    private static readonly SymbolDisplayFormat ApiFormat = SymbolDisplayFormat.CSharpErrorMessageFormat
        .WithMemberOptions(SymbolDisplayFormat.CSharpErrorMessageFormat.MemberOptions |
            SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeModifiers)
        .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
    private static bool AssemblyOnly(ISymbol symbol) =>
        symbol.DeclaredAccessibility is Access.Internal or Access.ProtectedAndInternal ||
        symbol.ContainingType is { } parent && AssemblyOnly(parent);

    private static string Area(string path) => path.Contains('/') ? path.Split('/')[0] : "Host";

    internal void Analyze(Build build)
    {
        Inventory(build);
        var role = build.Role;
        var generated = Path.Combine(build.Directory, build.Property("CompilerGeneratedFilesOutputPath"));
        var paths = build.Paths("Compile").Concat(Directory.EnumerateFiles(generated, "*.cs", SearchOption.AllDirectories))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        if (!LanguageVersionFacts.TryParse(build.Property("LangVersion"), out var version))
            throw new InvalidDataException("Unknown C# version");
        var options = new CSharpParseOptions(version, preprocessorSymbols: build.Property("DefineConstants").Split(';', StringSplitOptions.RemoveEmptyEntries));
        var trees = paths.Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), options, build.Relative(p))).ToArray();
        var references = build.Paths("ReferencePathWithRefAssemblies").Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create(build.Property("AssemblyName"), trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        // Never silently accept a partial graph due to a missing generated source or wrong conditional symbols.
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Take(8).ToList();
        if (errors.Count != 0) throw new InvalidDataException(string.Join("\n", errors));

        // Test SDK also injects a Program.cs from the global NuGet cache. Bind it, but don't count it as KNE.
        var authored = trees.Where(t => !t.FilePath.StartsWith("obj/", StringComparison.OrdinalIgnoreCase) &&
            !t.FilePath.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(t.FilePath)).ToArray();
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var modules = new Dictionary<string, string>(StringComparer.Ordinal);
        var edges = new Dictionary<(string From, string To), string>();
        var restricted = new Dictionary<(string From, string To), string>();
        foreach (var tree in authored)
        {
            var model = compilation.GetSemanticModel(tree);
            string file = tree.FilePath;
            Add("inputs", "File", role, file);
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>())
            {
                if (node is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)) continue;
                if (model.GetDeclaredSymbol(node) is not INamedTypeSymbol type) continue;
                string name = Name(type);
                string owner = role is "Tests" or "Core" ? role : Area(file);
                if (Candidate(file, name) is string candidate)
                    Add("candidates", "Module Type File", role, candidate, name, file);
                if (!owners.TryAdd(name, owner) && owners[name] != owner)
                    throw new InvalidDataException($"Partial type across areas: {name}");
                Add("types", "Owner Type Access Partial File", role, owner, name, type.DeclaredAccessibility.ToString(),
                    node.Modifiers.Any(SyntaxKind.PartialKeyword) ? "yes" : "", file);
                if (type.IsExternallyVisible() && role != "Tests")
                {
                    Add("public-types", "Assembly Owner Type", role, compilation.AssemblyName!, owner, name);
                    foreach (var member in type.GetMembers().Where(m => m.DeclaredAccessibility is
                                 Access.Public or Access.Protected or Access.ProtectedOrInternal))
                        Add("api", "Type Access Kind Member", role, name, member.DeclaredAccessibility.ToString(),
                            member.Kind.ToString(), member.ToDisplayString(ApiFormat));
                }
            }
        }

        foreach (var tree in authored)
        {
            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot();
            string file = tree.FilePath;
            foreach (var directive in root.DescendantTrivia().Where(t => t.IsDirective))
                if (directive.GetStructure() is ConditionalDirectiveTriviaSyntax condition)
                    Add("conditions", "At Condition Included", role, file + ":" + (directive.GetLocation().GetLineSpan().StartLinePosition.Line + 1),
                        condition.Condition.ToString(), condition.BranchTaken.ToString());

            foreach (var node in root.DescendantNodes())
            {
                if (node is not (SimpleNameSyntax or BaseObjectCreationExpressionSyntax or AttributeSyntax or
                    BinaryExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax or ElementAccessExpressionSyntax)) continue;
                var symbol = model.GetSymbolInfo(node).Symbol;
                if (symbol is IAliasSymbol alias) symbol = alias.Target;
                if (symbol is IMethodSymbol { ReducedFrom: { } extension }) symbol = extension;
                if (symbol is not (ITypeSymbol or IMethodSymbol or IFieldSymbol or IPropertySymbol or IEventSymbol)) continue;
                var target = symbol as INamedTypeSymbol ?? symbol.ContainingType;
                if (target == null || target.IsAnonymousType || target.ContainingAssembly == null) continue;
                var container = node.Ancestors().FirstOrDefault(n => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax);
                if (container == null || model.GetDeclaredSymbol(container) is not INamedTypeSymbol source) continue;
                string from = Name(source), to = Name(target);
                string at = file + ":" + (node.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                string assembly = target.ContainingAssembly.Name;

                if (node is AttributeSyntax attribute && target.Name is "DllImportAttribute" or "LibraryImportAttribute" &&
                    attribute.ArgumentList?.Arguments.FirstOrDefault() is { } library &&
                    model.GetConstantValue(library.Expression).Value is string dll)
                    Add("interop", "Library At Declaration", role, dll, at, attribute.ToString());
                if (role != "Tests" && (node is AttributeSyntax && target.Name is "DllImportAttribute" or "LibraryImportAttribute" ||
                    node is SimpleNameSyntax && (
                        target.Name is "Type" or "Assembly" or "Activator" or "NativeLibrary" or "AssemblyLoadContext" &&
                        symbol is IMethodSymbol ||
                        symbol.Name is "GetDelegateForFunctionPointer" or "RegisterFunction" or "GetCustomAttributes" ||
                        symbol.Name == "Assembly" && node.Parent is MemberAccessExpressionSyntax)))
                {
                    var anchor = node is AttributeSyntax ? node : node.FirstAncestorOrSelf<InvocationExpressionSyntax>() ?? node.Parent ?? node;
                    Add("dynamic", "At Symbol Expression", role, at, target.Name + "." + symbol.Name, anchor.ToString());
                }

                // Preserve witnesses for moved types separately from intra-assembly
                // cycles. A reference to Core is not a generated declaration.
                if (assembly == "KNE.Core" && role != "Core")
                {
                    modules[to] = "Core";
                    if (edges.TryAdd((from, to), at)) Add("module-uses", "Source Assembly Target At", role, from, assembly, to, at);
                    continue;
                }
                if (assembly != compilation.AssemblyName && !(role == "Tests" && assembly == "KNE"))
                {
                    Add("external", "File Assembly", role, file, assembly);
                    continue;
                }
                if (from == to) continue;
                if (role == "Tests" && assembly != "KNE") continue;
                if (AssemblyOnly(symbol))
                {
                    restricted.TryAdd((from, to), at);
                    Add("internal", "Source Target Member At", role, from, to, symbol.MetadataName, at);
                }
                // Keep one deterministic witness per directed type pair, plus the whole set of internal uses above.
                edges.TryAdd((from, to), at);
            }
            if (role != "Tests")
            foreach (var literal in root.DescendantNodes().OfType<LiteralExpressionSyntax>())
            {
                var value = literal.Token.ValueText;
                if (value.Contains(";component/") || value.StartsWith("pack://") || value.EndsWith(".xaml") ||
                    value.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    Add("uris", "File Literal", role, file, value);
            }
        }
        foreach (var (pair, at) in edges)
            Add("edges", "Source Target At InternalAt", role, pair.From, pair.To, at, restricted.GetValueOrDefault(pair, "-"));
        Console.WriteLine($"{role}: {authored.Length} files, {owners.Count} types, {edges.Count} pairs");
        // Include sibling targets in the area graph without counting them
        // again as declarations of the consuming project.
        foreach (var (name, area) in modules) owners.Add(name, area);
        if (role != "Tests") MapCycles(role, owners, edges);
    }

    // Phase 1 moves individual declarations, not entire folders. ResourcePaths shares a file with runtime state.
    private static string? Candidate(string file, string name) => file switch
    {
        "Language/LuaSource.cs" or "Language/LuaIndentation.cs" or "Language/LuaSyntax.cs" or
            "Language/InlineText.cs" => "Scripting.Syntax",
        "Runtime/Worker/StartupTiming.cs" or "Infrastructure/Diagnostics/RuntimeProfile.cs" => "Diagnostics",
        "Projects/ProjectConfiguration.cs" => "Projects",
        "Runtime/State/SceneVisuals.cs" when name == "KNE.ResourcePaths" => "Assets",
        _ => null
    };
}

internal static class Visibility
{
    internal static bool IsExternallyVisible(this INamedTypeSymbol type) =>
        type.DeclaredAccessibility is Access.Public or Access.Protected or Access.ProtectedOrInternal &&
        (type.ContainingType == null || type.ContainingType.IsExternallyVisible());
}
