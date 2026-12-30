# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
function New-ChurnProject([string]$dir,[int]$last,[switch]$Mixed) {
    $src=(Resolve-Path "$PSScriptRoot/../..").Path
    $utf=[Text.UTF8Encoding]::new($false)
    $churn=Join-Path $dir 'Смена ресурсов'
    Copy-Item -LiteralPath "$src/KNE.Tests/Compatibility/Fixtures/C" -Destination $churn -Recurse
    $mode=if($Mixed){'--mixed-images'}else{'--images'}
    dotnet run --project "$src/tools/Kne.PlayerProbe" -c Release --no-build -- $mode "$churn/game" | Out-Host
    if ($LASTEXITCODE) { throw 'Cannot prepare images' }
    $lines=foreach ($i in 0..$last) {
        "    background('game/change$($i%20).png')"
        "    d(nil, 'Кадр $i')"
    }
    $churnScript="function main()`n    set_text_speed(0)`n    show_character('game/actor.png', 'right')`n$($lines -join "`n")`n    kne_end('menu', '')`nend"
    [IO.File]::WriteAllText("$churn/game/scenes/main.krl",$churnScript,$utf)
    return $churn
}
