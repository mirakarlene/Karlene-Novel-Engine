// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.Adapter;

public static class SessionCommands
{
    // Only the command owner receives effects. Read the snapshot once, still
    // inside the operation gate, before another command can change the source.
    public static Task<PresentationUpdate?> ExecuteAsync(this SceneSession stream, long session, long version, PresentationArea area,
        IRuntimeSession source, SessionCommand command, CancellationToken token = default) =>
        stream.ConfirmAsync(session, version, area, async ct =>
        {
            await source.ExecuteAsync(command, ct).ConfigureAwait(false);
            return source.Snapshot;
        }, token);
}
