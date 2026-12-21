// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>A stable numeric command identity; text commands are the visible frames of a scene.</summary>
public sealed record FrameIdentity(string Scene, int SceneFrameId, int GlobalFrameId, string BlockId);
