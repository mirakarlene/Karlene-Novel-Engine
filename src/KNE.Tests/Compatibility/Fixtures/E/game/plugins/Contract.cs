// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;

public sealed class Contract : IKnePlugin
{
    public void Execute(IPluginContext context)
    {
        context.Set("contract", context.Api.IsEditor ? "editor-v1" : "player-v1");
    }
}
