// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KNE.Plugins.Sdk;
using KNE.Plugins.Sdk.Lidara;
using Lidara.UI.Core;
public sealed class CardProvider : ILidaraViewProvider
{
    private bool disposed;
    public UiElement CreateView(ExtensionEvent e)
    {
        e.Context!.State=JsonElement.Parse("true");
        return UiElement.Create<Card,CardProvider>("custom-card",this);
    }
    public ValueTask<JsonElement> InvokeAsync(ExtensionEvent e,CancellationToken token) => throw new NotSupportedException();
    public void Dispose() => disposed=true;
    public sealed class Card : UiComponent<CardProvider>
    {
        private CardProvider? owner;
        protected override void OnParametersChanged() => owner=Parameters;
        protected override UiVisual Describe() => new(new(Padding:36),
            Semantics:new("text","Карточка игрока"),Fill:0xff302940,
            Text:new("Карточка игрока · Esc для возврата",28,0xffffffff));
        protected override void OnDetached()
        {
            if (owner!.disposed) throw new InvalidOperationException("Late detach");
            owner=null;
        }
    }
}
