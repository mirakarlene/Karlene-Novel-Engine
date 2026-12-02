[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Tag
)

$pattern = '\A(?<core>(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*))(?:-(?<channel>indev|nighty))?\+epoch\.(?<epoch>[1-9]|1[0-9]|2[0-4])\.(?<timestamp>[0-9]{8}T[0-9]{6}Z)\z'
if ($Tag -cnotmatch $pattern) {
    throw "Invalid KNE tag '$Tag'. Expected Major.Minor.Patch[-indev|-nighty]+epoch.N.yyyyMMddTHHmmssZ (N = 1..24)."
}

$core = $Matches.core
$channel = if ($Matches.channel) { $Matches.channel } else { 'day' }
$epoch = [int] $Matches.epoch
$timestamp = $Matches.timestamp

# Validate the calendar date and UTC clock time without taking the runner's local time.
$createdAt = [DateTimeOffset]::MinValue
if (-not [DateTimeOffset]::TryParseExact($timestamp, "yyyyMMdd'T'HHmmss'Z'",
        [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref] $createdAt)) {
    throw "Invalid UTC timestamp '$timestamp' in KNE tag '$Tag'."
}

$epochs = @(
    'Alpha', 'Beta', 'Gamma', 'Delta', 'Epsilon', 'Zeta',
    'Eta', 'Theta', 'Iota', 'Kappa', 'Lambda', 'Mu',
    'Nu', 'Xi', 'Omicron', 'Pi', 'Rho', 'Sigma',
    'Tau', 'Upsilon', 'Phi', 'Chi', 'Psi', 'Omega'
)
$suffix = if ($channel -ne 'day') { "-$channel" } else { '' }
$displayVersion = '{0}-{1}-{2}{3}' -f $epochs[$epoch - 1], $core.Replace('.', '-'), $timestamp, $suffix

[pscustomobject] @{
    SemVer = $Tag
    DisplayVersion = $displayVersion
    Channel = $channel
}
