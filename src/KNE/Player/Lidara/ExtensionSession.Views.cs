// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using KNE.Plugins.Sdk;
using KNE.Plugins.Sdk.Lidara;
using Lidara.UI.Core;

namespace KNE;

internal sealed partial class ExtensionSession
{
    private static readonly JsonSerializerOptions ViewJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter<ViewItemKind>(allowIntegerValues: false) }
    };

    private ExtensionKind Surface => Catalog.Role switch
    {
        ExtensionRole.Editor => ExtensionKind.EditorTab,
        ExtensionRole.Player => ExtensionKind.GameScreen,
        _ => throw new InvalidOperationException("Lua-worker не создаёт интерфейс.")
    };

    internal Contribution Screen(string id) => Catalog.Entries.SelectMany(e => e.Contributions)
        .Single(c => c.Kind == ExtensionKind.GameScreen && c.Id == id);

    internal IEnumerable<Contribution> EditorRegistrations => Catalog.Entries.SelectMany(e => e.Contributions)
        .Where(c => c.Kind != ExtensionKind.Block);

    internal Task<UiElement> ComponentAsync(string id, CancellationToken token) =>
        ReadViewAsync(id, ViewMode.Lidara, (instance, message) =>
            LidaraViews.Create(instance.Entry.Manifest, Surface,
                (ILidaraViewProvider)instance.Provider, message), token);

    internal async Task<ImmutableArray<ViewItem>> DescribeAsync(string id, CancellationToken token)
    {
        var items = await ReadViewAsync(id, ViewMode.Declarative, (instance, message) =>
            instance.Provider is IDeclarativeViewProvider provider ? provider.Describe(message) : default, token);
        if (items.IsDefault)
        {
            var data = await InvokeAsync(Surface, id, "describe", JsonElement.Parse("{}"), token);
            items = data.Deserialize<ImmutableArray<ViewItem>>(ViewJson);
        }
        if (items.IsDefault || items.Length > 512 || items.Any(i => i == null || !Enum.IsDefined(i.Kind) ||
            string.IsNullOrWhiteSpace(i.Id) || i.Text == null || i.Text.Length > 65536) ||
            items.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw new InvalidDataException("Некорректные элементы представления расширения.");
        return items;
    }

    private Task<T> ReadViewAsync<T>(string id, ViewMode view,
        Func<ExtensionInstance,ExtensionEvent,T> create, CancellationToken token) => RunAsync(ct =>
    {
        var module = Require(routes[(Surface, id)], ct);
        if (!module.Entry.Contributions.Any(c => c.Id == id && c.Kind == Surface && c.View == view))
            throw new InvalidOperationException("Вид представления не соответствует манифесту.");
        Catalog.Demand(module.Entry.Manifest.Id);
        using var turn = BeginTurn(module.Entry, ct);
        try
        {
            var result = create(module, new(id, "describe", JsonElement.Parse("{}")) { Context = turn });
            Commit(turn, ct);
            return ValueTask.FromResult(result);
        }
        catch (Exception error)
        {
            ct.ThrowIfCancellationRequested();
            throw Failure(module.Entry, error);
        }
    }, token);
}
