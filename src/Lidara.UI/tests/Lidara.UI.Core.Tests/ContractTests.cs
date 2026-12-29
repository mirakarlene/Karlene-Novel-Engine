// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Reflection;
using Xunit;

namespace Lidara.UI.Core.Tests;

public sealed class ContractTests
{
    [Fact]
    public void PublicSurfaceIsPortable()
    {
        // Inspect nested generic arguments as well. A desktop type inside
        // a collection still couples every consumer to that desktop API.
        var assembly = typeof(UiRoot).Assembly;
        foreach (Type type in assembly.GetExportedTypes())
        {
            foreach (Type contract in type.GetInterfaces()) Check(contract);
            if (type.BaseType is { } parent) Check(parent);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.DeclaredOnly |
                                       BindingFlags.Instance | BindingFlags.Static;
            foreach (var member in type.GetMembers(flags))
            {
                if (member is FieldInfo field) Check(field.FieldType);
                if (member is MethodInfo method) Check(method.ReturnType);
                if (member is MethodBase callable)
                    foreach (var parameter in callable.GetParameters()) Check(parameter.ParameterType);
            }
            Check(type);
        }

        static void Check(Type type)
        {
            if (type.IsGenericParameter) return;
            if (type.GetElementType() is { } element) { Check(element); return; }
            foreach (var argument in type.GetGenericArguments()) Check(argument);
            if (type.IsGenericType) type = type.GetGenericTypeDefinition();
            Assert.True(type.Assembly == typeof(object).Assembly ||
                type == typeof(UiRoot) || type == typeof(UiFrame) || type == typeof(IFrameReceiver) ||
                type == typeof(UiElement) || type == typeof(UiVersion) || type == typeof(UiStatistics) ||
                type == typeof(UiComponent) || type == typeof(UiComponent<>) ||
                type == typeof(UiSize) || type == typeof(UiRect) || type == typeof(UiTransform) ||
                type == typeof(UiViewport) || type == typeof(UiVisual) || type == typeof(UiPlacement) ||
                type == typeof(UiFlow) || type == typeof(UiLayout) || type == typeof(UiLayoutStatistics) ||
                type == typeof(UiScroll) || type == typeof(UiSemantics) || type == typeof(UiNode) || type == typeof(UiDraw) ||
                type == typeof(UiText) || type == typeof(IUiTextViewport) || type == typeof(IUiTextMetrics) || type == typeof(UiLine) ||
                type == typeof(UiPrimitive) || type == typeof(UiTextLayout) || type == typeof(UiTextRow) ||
                type == typeof(UiBidiRun) || type == typeof(UiCluster) || type == typeof(UiEditor) || type == typeof(UiInput) ||
                type == typeof(IUiClipboard) || type == typeof(UiKey),
                $"UI7104: unexpected public type {type}");
        }
    }
}
