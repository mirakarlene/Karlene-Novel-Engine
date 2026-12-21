// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

// Share the closed protocol with tests so raw-wire fixtures use the same host adapters.
global using static KNE.WorkerProtocol<KNE.GameCheckpoint, KNE.EditorPreviewSource,
    KNE.SessionSnapshot, KNE.GameErrorReport, KNE.StartupTiming>;
