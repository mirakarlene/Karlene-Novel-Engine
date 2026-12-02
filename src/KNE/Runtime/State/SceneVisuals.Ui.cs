// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public sealed partial record SceneVisuals
{
    public GameplayUiConfiguration[] UiConfigurations { get; init; } = [];
    public long UiVersion { get; init; }
}
