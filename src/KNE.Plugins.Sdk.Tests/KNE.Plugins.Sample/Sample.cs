// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Text.Json;
using KNE.Plugins.Sdk;
using KNE.Plugins.Sdk.Lidara;
using Lidara.UI.Core;

namespace Sample;

public sealed class Extension : ILidaraViewProvider, IDeclarativeViewProvider
{
    private int detached;
    private bool disposed;

    public UiElement CreateView(ExtensionEvent request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return UiElement.Create<Row, Extension>("row", this);
    }

    public ImmutableArray<ViewItem> Describe(ExtensionEvent request) =>
        [new("label", ViewItemKind.Text, request.Payload.GetString()!)];

    public ValueTask<JsonElement> InvokeAsync(ExtensionEvent message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(JsonSerializer.SerializeToElement(detached));
    }

    public void Dispose() => disposed = true;

    public sealed class Row : UiComponent<Extension>
    {
        private Extension? owner;
        protected override void OnParametersChanged() => owner = Parameters;
        protected override void OnDetached()
        {
            ObjectDisposedException.ThrowIf(owner!.disposed, owner);
            owner.detached++;
            owner = null;
        }
    }
}
