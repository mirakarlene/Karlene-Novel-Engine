# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
    [ValidateSet('framework_dependent','single_file','self_contained','portable','msix')]
    [string[]]$Modes=@('framework_dependent','single_file','self_contained','portable','msix'),
    [switch]$IsolatedChild,[string]$Api)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
if (!$IsolatedChild) {
    # Never point the consent driver at an external game. Build fresh copies of
    # the repository's E-v2 sample with unique identities for this run only.
    $Output=(New-Item $Output -ItemType Directory).FullName
    & "$PSScriptRoot/ExportSdk.ps1" -Output "$Output/build" -Modes $Modes
    $sdk=Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    foreach ($mode in $Modes) {
        $base="$Output/build/$mode/out/release-$mode"
        $folder=(New-Item "$Output/$mode" -ItemType Directory).FullName
        $install=Join-Path $folder 'app'
        $id=(Get-Content "$base/.kne-build.json" -Raw|ConvertFrom-Json).GameId
        if($id -cnotmatch '^[a-f0-9]{32}$'){throw 'Invalid export ID'}
        Set-Content "$folder/id" $id
        if($mode -eq 'single_file'){
            $null=New-Item $install -ItemType Directory
            Copy-Item -LiteralPath "$base/game/E-v2.exe" -Destination $install
        } elseif($mode -eq 'msix'){
            $tool=Get-ChildItem "$sdk/*/x64/makeappx.exe"|Sort-Object FullName -Descending|Select-Object -First 1
            & $tool.FullName unpack /p "$base/E-v2.msix" /d $install > "$folder/unpack.log"
            if ($LASTEXITCODE){throw 'MSIX unpack failed'}
        } else {
            [IO.Compression.ZipFile]::ExtractToDirectory("$base/E-v2.zip",$install)
        }
        $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$folder,$mode,[System.Management.Automation.Language.NullString]::Value,240000)
        Get-Content "$folder/steps.log"
        if ($code){throw "E-v2 $mode failed ($code)"}
    }
    return
}

trap { Add-Content -LiteralPath "$Output/steps.log" -Value "$_ $($_.ScriptStackTrace)"; exit 1 }
$mode=$Api
$Interactive=$false
$install=Join-Path $Output 'app'
$player=Join-Path $install 'E-v2.exe'
$id=Get-Content "$Output/id"
if ($id -cnotmatch '^[a-f0-9]{32}$'){throw 'Invalid game ID'}
$identity="kne-game:$id"
$local=[Environment]::GetFolderPath('LocalApplicationData')
$grants=Join-Path $local 'KNE/player-sdk-v2'
$saves=if($mode -in 'portable','single_file'){Join-Path $install 'saves'}else{Join-Path $local "KNE/games/$id/saves"}
if(Test-Path $saves){throw 'Expected fresh synthetic saves'}
function Step([string]$message){Add-Content -LiteralPath "$Output/steps.log" -Value $message}
. "$PSScriptRoot/InputActions.ps1"
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -Name Close -Namespace Probe -MemberDefinition '
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
$null=[InputDesktop]::SetThreadDpiAwarenessContext(-4)
$receipts=[Collections.Generic.List[string]]::new()
function Track-Receipt([string]$file,[string]$key) {
    # Same key as ExtensionConsents, scoped to the new game ID. Never
    # enumerate or remove any existing grants belonging to other games.
    $raw=[Text.Json.JsonSerializer]::SerializeToUtf8Bytes([string[]]@($identity,$file,$key),[string[]])
    $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($raw))
    $path=Join-Path $grants "$hash.grant"
    if (Test-Path -LiteralPath $path){throw 'Unexpected existing grant'}
    $receipts.Add($path)
}
function Confirm-Example([string]$title,[string]$label,[string]$prefix) {
    $null=Wait-Until $prefix { (Control question).Current.Name.StartsWith($prefix) }
    $current=(Control title).Current.Name
    if ($current -match ('^'+[regex]::Escape($title)+' · 1/([0-9]+)$')) {
        $pages=[int]$Matches[1]
        for ($i=1;$i -lt $pages;$i++) {
            (Control yes 'Далее').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            $null=Control title "$title · $($i+1)/$pages"
        }
    } elseif ($current -ne $title) {throw "Unexpected title $current"}
    (Control yes $label).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
try {
    Step "$mode $identity"
    foreach ($graphics in 'Vulkan','OpenGL'){
        Step $graphics
        $info=[Diagnostics.ProcessStartInfo]::new($player)
        $info.UseShellExecute=$false
        $info.CreateNoWindow=$true
        $info.RedirectStandardError=$true
        $info.RedirectStandardOutput=$true
        $info.StandardErrorEncoding=[Text.UTF8Encoding]::new($false)
        $info.Environment['KNE_PLAYER_API']=$graphics
        $info.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR']=Join-Path $Output 'bundle'
        $before=if(Test-Path "$saves/auto.json"){(Get-Item "$saves/auto.json").LastWriteTimeUtc}else{[DateTime]::MinValue}
        $playerProcess=[Diagnostics.Process]::Start($info)
        try {
            $errors=$playerProcess.StandardError.ReadToEndAsync()
            $log=$playerProcess.StandardOutput.ReadToEndAsync()
            $window=Wait-Until 'window' {
                $h=[InputDesktop]::Find($playerProcess.Id)
                if($h -ne 0){$h}
            }
            if($graphics -eq 'Vulkan'){
                $content=$install
                if($mode -eq 'single_file'){
                    $loaded=@(Get-ChildItem "$Output/bundle" -File -Filter Game.dll -Recurse)
                    if ($loaded.Count -ne 1){throw 'Missing unique bundle'}
                    $content=$loaded[0].DirectoryName
                }
                foreach ($dll in 'KNE.Plugins.Host','KNE.Plugins.Sdk','KNE.Plugins.Sdk.Lidara'){
                    if(!(Test-Path "$content/$dll.dll")){throw "Missing $dll"}
                }
                foreach($dll in 'KNE.Plugins.Contracts','KNE','PresentationFramework','PresentationCore','System.Xaml','ICSharpCode.AvalonEdit'){
                    if(Test-Path "$content/$dll.dll"){throw "Legacy dependency $dll"}
                }
                Track-Receipt '' 'game-trust'
                foreach($key in 'card','form','logic'){
                    $file=Join-Path $content "project/plugins/$key.kneplugin.json"
                    Track-Receipt $file $key
                    $code=(Get-Content $file -Raw|ConvertFrom-Json).source
                    $bytes=[IO.File]::ReadAllBytes((Join-Path $content "project/$code"))
                    if(([Text.Encoding]::ASCII.GetString($bytes,0,8) -eq 'KNESRC01') -ne ($mode -in 'single_file','self_contained')){
                        throw "Wrong script packaging $code"
                    }
                }
                Confirm-Example 'Доверять игре?' 'Доверять' 'Compatibility E-v2'
                foreach($key in 'card','form','logic'){Confirm-Example 'Права расширения' 'Разрешить' "$key ($key)"}
            }
            Click-Control start
            foreach($file in $receipts){if(!(Test-Path -LiteralPath $file)){throw "Missing receipt $file"}}
            $null=Control body 'Ready'
            Click-Control body
            $null=Control title 'Профиль игрока'
            (Control 'field/name').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue("Лира $graphics")
            $null=Wait-Until 'value' {
                (Control 'field/name').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq "Лира $graphics"
            }
            Click-Control 'field/save'
            $null=Control 'field/status' 'Имя сохранено'
            Click-Control back
            $null=Control body 'Done'
            $point=Get-Content "$saves/auto.json" -Raw|ConvertFrom-Json -Depth 100
            if ($point.ProjectPath -ne $identity -or (Get-Item "$saves/auto.json").LastWriteTimeUtc -le $before -or
                $point.State.__kne_extensions_v2.logic.count -ne 1 -or $point.State.__kne_extensions_v2.form.values.name -cne "Лира $graphics"){
                throw 'Expected both module states in a new slot'
            }
            Click-Control body
            $null=Control custom-card 'Карточка игрока'
            [InputDesktop]::Guard($window,$playerProcess.Id,$false)
            $null=[Probe.Close]::PostMessageW($window,16,0,0)
            if (!$playerProcess.WaitForExit(8000)){throw "Timeout closing $graphics"}
            if ($playerProcess.ExitCode -or $log.Result -notmatch "api $graphics" -or
                $log.Result -notmatch 'player .* no-desktop'){throw "Unclean exit: $($errors.Result)"}
            Step "passed $mode $graphics"
        } finally {
            if (!$playerProcess.HasExited) { $playerProcess.Kill($true); $playerProcess.WaitForExit() }
            $playerProcess.Dispose()
        }
    }
} finally {
    foreach ($file in $receipts) {
        if (Test-Path -LiteralPath $file) {Remove-Item -LiteralPath $file}
    }
}
