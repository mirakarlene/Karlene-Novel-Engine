# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# PowerShell 7, running in a separate process. Never enumerate the
# desktop or read an arbitrary edit value. The fixture supplies one HWND.
param([long]$Hwnd,[int]$OwnerPid,[string]$Keys)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
if (!$root -or $root.Current.ProcessId -ne $OwnerPid) { throw 'Fixture owner changed' }
$origin=$root.Current.BoundingRectangle
$records=foreach ($key in $Keys.Split(',')) {
    $filter=[System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty,$key)
    $node=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$filter)
    if (!$node) { [ordered]@{ key=$key; found=$false }; continue }
    $item=$node.Current
    if ($item.ProcessId -ne $OwnerPid) { throw 'Outside fixture' }
    $rect=$item.BoundingRectangle
    $patterns=@($node.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName } | Sort-Object)
    $value=$null
    if ($key -eq 'PlayerAnswer' -and !$item.IsPassword) {
        $value=$node.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    }
    # Absolute screen coordinates would encode the monitor arrangement.
    [ordered]@{
        key=$key;found=$true;role=$item.ControlType.ProgrammaticName;name=$item.Name
        enabled=$item.IsEnabled;focus=$item.HasKeyboardFocus;focusable=$item.IsKeyboardFocusable
        password=$item.IsPassword;value=$value;patterns=$patterns
        bounds=if (!$rect.IsEmpty) { @(([math]::Round($rect.X-$origin.X,2)),([math]::Round($rect.Y-$origin.Y,2)),
            ([math]::Round($rect.Width,2)),([math]::Round($rect.Height,2))) }
    }
}
ConvertTo-Json -InputObject @($records) -Depth 5 -Compress
