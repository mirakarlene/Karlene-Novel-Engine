// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;

namespace KNE.Plugins.Sdk;

/// <summary>One instance per host session. Dispatch only to declared contributions.</summary>
public interface IExtension : IDisposable
{
    ValueTask<JsonElement> InvokeAsync(ExtensionEvent message, CancellationToken cancellationToken);
}

/// <summary>Optional initialization after construction, before publishing any registrations.</summary>
public interface IExtensionStartup : IExtension
{
    void Initialize(IExtensionContext context, CancellationToken cancellationToken);
}

/// <summary>Borrowed for one initialization or invocation. Never store this object for a future call.</summary>
public interface IExtensionContext
{
    ExtensionRole Role { get; }
    string ExtensionId { get; }
    /// <summary>
    /// JSON owned by this extension ID, initially JSON null. A successful turn
    /// commits the assigned snapshot. The host saves it without a plugin callback.
    /// </summary>
    JsonElement State { get; set; }
    /// <summary>During initialization, subscribe one declared contribution to a named host event.</summary>
    void Subscribe(string contributionId, string eventName);
    string ReadText(string relativePath);
    string HttpGet(string url);
}

/// <summary>Copy JSON at the session boundary so a disposed reader cannot invalidate a pending request.</summary>
public sealed class ExtensionEvent(string contributionId, string action, JsonElement payload)
{
    public string ContributionId { get; } = contributionId;
    public string Action { get; } = action;
    public JsonElement Payload { get; } = payload.Clone();
    public IExtensionContext? Context { get; init; }
}

public enum ViewItemKind { Text = 1, Action, Input }
public sealed record ViewItem(string Id, ViewItemKind Kind, string Text, bool Enabled = true);

/// <summary>The host owns the controls and routes user events by item ID.</summary>
public interface IDeclarativeViewProvider : IExtension
{
    ImmutableArray<ViewItem> Describe(ExtensionEvent request);
}
