// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// The editor must distinguish admission from a broken installation, malformed
// data or a graphics failure even when all of them occur before the first frame.
internal sealed class UnsupportedProjectException(string reason) : Exception(reason)
{
    internal const int ExitCode = 3;
}
