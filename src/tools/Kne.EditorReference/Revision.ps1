# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

#requires -Version 7.2
param([string]$Candidate)

# Always archive and verify the same immutable commit, even if HEAD moves
# during the two WPF runs. The published baseline remains the default.
if (!$Candidate) { return 'b742edc39de10a0d7da98d7140e69075d605b7f7' }
if ($Candidate -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Expected a full candidate commit SHA' }
return $Candidate
