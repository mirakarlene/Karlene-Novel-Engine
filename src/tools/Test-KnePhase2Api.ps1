# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Compare the two hosts independently. A public type found only in the editor
# cannot satisfy an old Game reference. Run Kne.DependencyMap --verify first.
[CmdletBinding()]
param(
    [string] $Candidate = (Join-Path $PSScriptRoot '../../docs/architecture/baseline'),
    [ValidateSet(2, 3, 4)] [int] $Phase = 2
)

$ErrorActionPreference = 'Stop'
# Preserve the original invocation for phase 2 reports. Phase 3 starts
# after the portable graph base classes were introduced.
$revision = if ($Phase -eq 4) { '42cfe57f8886c1b3d04a5947860b9938732d8483' }
            elseif ($Phase -eq 3) { 'ed975272d12ebecd1935874dd0150f7b2c8a5529' }
            else { 'b90ad8705dffa636f9e3786db82a242cd0a44ed5' }
function Read-OriginalTable([string] $Name) {
    $rows = git -C $PSScriptRoot show "${revision}:docs/architecture/baseline/$Name.tsv"
    if ($LASTEXITCODE) { throw "Cannot read $Name at $revision. Fetch the phase $Phase history first." }
    $rows | ConvertFrom-Csv -Delimiter "`t"
}

$types = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($row in Import-Csv (Join-Path $Candidate 'public-types.tsv') -Delimiter "`t") {
    $types.Add("$($row.Assembly):$($row.Type)", $row.Build)
}
$forwarders = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($row in Import-Csv (Join-Path $Candidate 'forwarders.tsv') -Delimiter "`t") {
    $forwarders.Add("$($row.Assembly):$($row.Type)", $row.Destination)
}
foreach ($row in Read-OriginalTable 'forwarders') {
    if ($forwarders["$($row.Assembly):$($row.Type)"] -cne $row.Destination) {
        throw "Changed forwarder in $($row.Assembly) for $($row.Type)"
    }
}

# Map each original public owner to its current build. Check both the
# forwarding record and the public definition in the named destination.
$owners = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
$moved = 0
foreach ($row in Read-OriginalTable 'public-types') {
    $key = "$($row.Assembly):$($row.Type)"
    if (!$types.ContainsKey($key)) {
        if (!$forwarders.ContainsKey($key)) { throw "Missing forwarder for $key" }
        $key = "$($forwarders[$key]):$($row.Type)"
        if (!$types.ContainsKey($key)) { throw "Missing forwarded type $key" }
        $moved++
    }
    $owners.Add("$($row.Build):$($row.Type)", $types[$key])
}

$members = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($row in Import-Csv (Join-Path $Candidate 'api.tsv') -Delimiter "`t") {
    foreach ($build in $row.Build.Split('+')) {
        [void]$members.Add("$build|$($row.Type)|$($row.Access)|$($row.Kind)|$($row.Member)")
    }
}

# Only these seven types acquired portable bases in 2.2 and 2.3. Never
# rewrite return or parameter types, or ignore access modifiers globally.
$bases = @{
    'KNE.CharacterProfile' = 'KNE.CharacterData'
    'KNE.GameplayUiStyle' = 'KNE.GameplayStyleData'
    'KNE.TextEffectSettings' = 'KNE.TextEffectData'
    'KNE.TriggerSettings' = 'KNE.TriggerData'
    'KNE.VisualScript' = 'KNE.GraphDocumentData'
    'KNE.ScriptNode' = 'KNE.GraphNodeData'
    'KNE.ScriptOption' = 'KNE.GraphOption'
}
$counts = @{ Direct = 0; Inherited = 0; Overrides = 0 }
foreach ($row in Read-OriginalTable 'api') {
    $type = $row.Type
    $signature = "$type|$($row.Access)|$($row.Kind)|$($row.Member)"
    $kind = 'Direct'
    foreach ($hostBuild in $row.Build.Split('+')) {
        $build = $owners["${hostBuild}:$type"]
        if ($members.Contains("$build|$signature")) { continue }
        if ($Phase -eq 2 -and $bases.ContainsKey($type)) {
            if ($row.Member -ceq ("$type $type." + '<Clone>$()') -and
                $members.Contains("$build|$type|Public|Method|override $($row.Member)")) {
                $kind = 'Overrides'
                continue
            }
            $base = $bases[$type]
            $declaration = $row.Member.Replace(" $type.", " $base.")
            if ($declaration -cne $row.Member -and
                $members.Contains("Scripting.Graph|$base|$($row.Access)|$($row.Kind)|$declaration")) {
                $kind = 'Inherited'
                continue
            }
        }
        throw "Incompatible phase $Phase member in ${hostBuild}: $signature"
    }
    $counts[$kind]++
}
"Original types: $($owners.Count), forwarded: $moved. API rows: $($counts.Direct) direct, $($counts.Inherited) inherited, $($counts.Overrides) overrides."
