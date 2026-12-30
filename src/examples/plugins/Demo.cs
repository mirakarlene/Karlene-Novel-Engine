// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KNE.Plugins.Sdk;

public sealed class Demo : IDeclarativeViewProvider
{
    public ImmutableArray<ViewItem> Describe(ExtensionEvent request) =>
        [new("label", ViewItemKind.Text, "Пример расширения SDK v2"),
         new("save", ViewItemKind.Action, "Запомнить")];

    public ValueTask<JsonElement> InvokeAsync(ExtensionEvent message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        message.Context!.State = message.Payload;
        return ValueTask.FromResult(JsonElement.Parse("{}"));
    }

    public void Dispose() { }
}
