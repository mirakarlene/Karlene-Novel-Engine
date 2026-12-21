// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>One replay step with the frame signature expected before executing it.</summary>
public sealed record StoryAction(string Kind, string ExpectedFrame, int Option = 0, string? Command = null, bool Cancel = false);
