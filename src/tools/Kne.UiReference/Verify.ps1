# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Read-only with respect to the baseline. Normalizing LF permits a
# Windows checkout with autocrlf without altering binary files.
[CmdletBinding()]
param([string]$Root="$PSScriptRoot/../../../docs/architecture/phase-7",[string]$Candidate)
$ErrorActionPreference='Stop'
$root=(Resolve-Path $Root).Path
$src=(Resolve-Path "$PSScriptRoot/../..").Path
$manifest=Get-Content "$root/manifest.json" -Raw | ConvertFrom-Json -AsHashtable
if ($manifest.schema -ne 1 -or $manifest.files.Count -lt 54 -or !$manifest.inputs.Count) { throw 'Invalid manifest' }
foreach ($key in 'files','inputs') {
    $base=if ($key -eq 'files') { $root } else { $src }
    foreach ($entry in $manifest[$key].GetEnumerator()) {
        $path=$entry.Key
        if ($path -notmatch '^[A-Za-z0-9_.-]+(/[A-Za-z0-9_.-]+)*$' -or
            ($path.Contains('..') -and !($key -eq 'inputs' -and $path -match '^\.\./docs/architecture/phase-6/references/(960|1280)/session\.json$'))) { throw 'Invalid path' }
        $file=Join-Path $base $path
        if ($path -match '\.(png|gz)$') { $hash=(Get-FileHash -LiteralPath $file).Hash }
        else {
            $lf=[IO.File]::ReadAllText($file).Replace("`r`n","`n")
            $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($lf)))
        }
        if ($hash -ne $entry.Value) { throw "Changed $key/$path" }
    }
}
foreach ($record in Import-Csv "$root/recordings.csv") {
    if ($record.first -ne $record.second -or $record.first -ne $manifest.files["references/$($record.file)"]) {
        throw "Recording mismatch $($record.file)"
    }
}
Write-Output "$($manifest.files.Count) artifacts, $($manifest.inputs.Count) inputs verified"
if (!$Candidate) { $Candidate="$root/references" }
dotnet run --file "$PSScriptRoot/Replay.cs" -- "$root/references" $Candidate
if ($LASTEXITCODE) { throw 'Replay failed' }
