// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public sealed record VisualMotion(double X = 0, double Y = 0, double Duration = 0, long Version = 0);
public sealed record SceneWatermark(string Text, string Position, double Opacity);
public sealed record SceneTimer(bool Visible, string Format, double StartSeconds);
public sealed record VisualAnimation(string Kind = "none", double Duration = 0, double Amount = 1, long Version = 0);
public sealed record SceneCamera(double Zoom = 1, double X = 0, double Y = 0, double Duration = 0, long Version = 0);
public sealed record SceneShake(double Amount = 0, double Duration = 0, long Version = 0);
public sealed record SceneFlash(string Color = "#FFFFFF", double Duration = 0, long Version = 0);
public sealed record AudioChannelState(string Channel, string? Path = null, bool Loop = false, double Volume = 1, long Version = 0);
