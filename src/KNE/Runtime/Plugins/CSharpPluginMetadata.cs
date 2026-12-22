// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KNE;

/// <summary>Metadata attached to a public IKnePlugin class. Values are read from source without loading the assembly.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class KnePluginMetadataAttribute : Attribute
{
    public string? Name { get; set; }
    public string? Author { get; set; }
    public string? CreatedAt { get; set; }
    public string? Readme { get; set; }
    public string? License { get; set; }
    public string? Version { get; set; }
    public string? CreatedWithKne { get; set; }
    public string? MinimumKneVersion { get; set; }
    public string? MaximumKneVersion { get; set; }
    public PluginPermission Permissions { get; set; }
}

/// <summary>Declares the number of contributions of one kind.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class KnePluginContributionAttribute(string kind, int count) : Attribute
{
    public string Kind { get; } = kind;
    public int Count { get; } = count;
}

internal sealed record CSharpPluginMetadata(IReadOnlyDictionary<string, string> Fields, PluginDeclarations Declarations)
{
    internal static CSharpPluginMetadata? Read(string source)
        => Parse(ScriptProtection.ReadText(ApplicationPluginFiles.Validate(source)));

    internal static CSharpPluginMetadata? Parse(string code)
    {
        var classes = CSharpSyntaxTree.ParseText(code)
            .GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>();
        var owner = classes.FirstOrDefault(declaration => declaration.AttributeLists.SelectMany(list => list.Attributes)
            .Any(attribute => Named(attribute, "KnePluginMetadata") || Named(attribute, "KnePluginContribution")));
        if (owner == null) return null;

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        PluginPermission? rights = null;
        foreach (var attribute in owner.AttributeLists.SelectMany(list => list.Attributes))
        {
            if (Named(attribute, "KnePluginMetadata") && attribute.ArgumentList is { } details)
            {
                foreach (var argument in details.Arguments)
                {
                    string? field = argument.NameEquals?.Name.Identifier.ValueText;
                    if (field == nameof(KnePluginMetadataAttribute.Permissions)) rights = ReadPermissions(argument.Expression);
                    else if (field != null && argument.Expression is LiteralExpressionSyntax { Token.Value: string value }) fields[field] = value;
                }
            }
            if (Named(attribute, "KnePluginContribution"))
            {
                if (attribute.ArgumentList?.Arguments is not { Count: 2 } args ||
                    args[0].Expression is not LiteralExpressionSyntax { Token.Value: string kind } ||
                    args[1].Expression is not LiteralExpressionSyntax { Token.Value: int count } || !counts.TryAdd(kind, count))
                    throw new InvalidDataException("KnePluginContribution требует уникальный тип и целое количество.");
            }
        }
        return new(fields, new PluginDeclarations(fields.GetValueOrDefault("Version"), fields.GetValueOrDefault("CreatedWithKne"),
            fields.GetValueOrDefault("MinimumKneVersion"), fields.GetValueOrDefault("MaximumKneVersion"), rights,
            counts.Count == 0 ? null : counts).Validate());
    }

    private static bool Named(AttributeSyntax attribute, string name)
    {
        string local = attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => ""
        };
        return local == name || local == name + "Attribute";
    }

    private static PluginPermission ReadPermissions(ExpressionSyntax expression) => expression switch
    {
        BinaryExpressionSyntax union when union.IsKind(SyntaxKind.BitwiseOrExpression) =>
            ReadPermissions(union.Left) | ReadPermissions(union.Right),
        ParenthesizedExpressionSyntax group => ReadPermissions(group.Expression),
        MemberAccessExpressionSyntax member when Enum.TryParse<PluginPermission>(member.Name.Identifier.ValueText, out var permission) => permission,
        LiteralExpressionSyntax { Token.Value: 0 } => PluginPermission.None,
        _ => throw new InvalidDataException("Укажите права через PluginPermission и объединяйте их оператором |.")
    };
}
