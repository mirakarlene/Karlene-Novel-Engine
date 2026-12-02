// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Xunit;

// WPF pack resources and the system clipboard are shared across STA dispatchers.
// Separate test threads must not load BAML or change clipboard state concurrently.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
