# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a disposable interactive Windows session. The helper allocates its own
# console. Use only a freshly built KNE or Game from the acceptance fixtures.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][ValidateSet(0, 1)][int]$ExpectedDisconnectExit
)

$ErrorActionPreference = 'Stop'
$binary = (Resolve-Path -LiteralPath $Executable).Path
function New-ServiceInfo([string]$CommandLine) {
    $info = [Diagnostics.ProcessStartInfo]::new($binary, $CommandLine)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = Split-Path -Parent $binary
    $info.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    return $info
}

function Close-Probe([Diagnostics.Process]$Child) {
    # Never use the executable name or a PID from a previous run for cleanup.
    try {
        if (!$Child.HasExited) { $Child.Kill(); $Child.WaitForExit() }
    } finally { $Child.Dispose() }
}

# A long, valid Lua comment spans many reader buffers. A malformed request
# between valid ones must leave the channel synchronized until explicit EOF.
$info = New-ServiceInfo '--analyze-syntax'
$info.RedirectStandardInput = $info.RedirectStandardOutput = $info.RedirectStandardError = $true
$child = [Diagnostics.Process]::Start($info)
try {
    $errors = $child.StandardError.ReadToEndAsync()
    $output = $child.StandardOutput.ReadToEndAsync()
    $request = '{"Source":"--' + ('x' * 1048576) + '"}'
    $write = $child.StandardInput.WriteLineAsync($request)
    if (!$write.Wait(15000)) { throw 'Syntax write timeout' }
    $child.StandardInput.WriteLine('{')
    $child.StandardInput.WriteLine('{"Source":"return 1"}')
    $child.StandardInput.Close()
    if (!$child.WaitForExit(15000) -or $child.ExitCode -ne 0 -or $errors.Result) { throw 'Syntax shutdown failed' }
    $rows = @($output.Result -split '\r?\n' | Where-Object { $_ } | ForEach-Object { ConvertFrom-Json $_ })
    if ($rows.Count -ne 3 -or $rows[0].Error -or !$rows[1].Error -or $rows[2].Error) {
        throw 'Unexpected syntax results'
    }
    'syntax: long, malformed, valid, EOF passed'
} finally { Close-Probe $child }

$name = 'kne-game-console-' + [guid]::NewGuid().ToString('N')
$server = [IO.Pipes.NamedPipeServerStream]::new($name, [IO.Pipes.PipeDirection]::InOut, 1,
    [IO.Pipes.PipeTransmissionMode]::Byte, [IO.Pipes.PipeOptions]::Asynchronous)
try {
    $connected = $server.WaitForConnectionAsync()
    $child = [Diagnostics.Process]::Start((New-ServiceInfo "--game-console $name F3"))
    try {
        if (!$connected.Wait(15000)) { throw 'Console connection timeout' }
        $reader = [IO.StreamReader]::new($server)
        $ready = $reader.ReadLineAsync()
        if (!$ready.Wait(15000) -or $ready.Result -cne 'KNE game console ready') { throw 'Console handshake failed' }
        $writer = [IO.StreamWriter]::new($server, [Text.UTF8Encoding]::new($false))
        $writer.WriteLine('"fixture"')
        $writer.Flush()
        # Deliberately break the duplex channel from the host. The 4.0 helper
        # reports a failed final flush (exit 1). Do not mistake this for the
        # normal user-driven exit, or silently accept either code.
        $server.Dispose()
        if (!$child.WaitForExit(15000)) { throw 'Console did not exit on EOF' }
        if ($child.ExitCode -ne $ExpectedDisconnectExit) { throw "Console disconnect exit $($child.ExitCode)" }
        "console: handshake, write, forced disconnect exit $($child.ExitCode)"
    } finally { Close-Probe $child }
} finally { $server.Dispose() }

# Use another well-formed pipe name, without a listener. This specifically
# exercises ConnectAsync timeout, not the validation of a malformed argument.
$name = 'kne-game-console-' + [guid]::NewGuid().ToString('N')
$child = [Diagnostics.Process]::Start((New-ServiceInfo "--game-console $name F3"))
try {
    if (!$child.WaitForExit(20000)) { throw 'Missing server timeout' }
    if ($child.ExitCode -ne 1) { throw "Missing server exit $($child.ExitCode)" }
    'console: absent server passed'
} finally { Close-Probe $child }
