# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
function Wait-Until([string]$name,[scriptblock]$test) {
    $clock=[Diagnostics.Stopwatch]::StartNew()
    do {
        if ($playerProcess.HasExited) { throw "Exit before $name $($errors.Result)" }
        try {
            $result=& $test
            if ($result) { Step "ok $name"; return $result }
        } catch [Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 35
    } while ($clock.Elapsed.TotalSeconds -lt 10)
    if ($name -ne 'window') {
        [InputDesktop]::Guard($window,$playerProcess.Id,$Interactive)
        $root=[Windows.Automation.AutomationElement]::FromHandle($window)
        Step "Window $($root.Current.Name) bounds $([InputDesktop]::Bounds($window))"
        foreach($child in $root.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition)) {
            Step "id=$($child.Current.AutomationId) name=$($child.Current.Name) focus=$($child.Current.HasKeyboardFocus) area=$($child.Current.BoundingRectangle)"
        }
    }
    throw "Timeout $name"
}
function Control([string]$id,[string]$label='',[switch]$Focus) {
    $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
    Wait-Until "$id $label" {
        [InputDesktop]::Guard($window,$playerProcess.Id,$Interactive)
        $root=[Windows.Automation.AutomationElement]::FromHandle($window)
        $item=$root.FindFirst([Windows.Automation.TreeScope]::Children,$condition)
        if ($item -and $item.Current.IsEnabled -and (!$Focus -or $item.Current.HasKeyboardFocus) -and
            (!$label -or $item.Current.Name -ceq $label) -and !$item.Current.BoundingRectangle.IsEmpty) {
            return $item
        }
    }
}
function Click-Control([string]$id) {
    $box=(Control $id).Current.BoundingRectangle
    [InputDesktop]::Click($window,$playerProcess.Id,$Interactive,[int]($box.X+$box.Width/2),[int]($box.Y+$box.Height/2))
}
