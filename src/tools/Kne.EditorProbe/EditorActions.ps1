# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
function Find-EditorElement([string]$id) {
   $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
   for($i=0;$i -lt 15;$i++){
    $el=$ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$cond)
    if($el){return $el}
    Start-Sleep -Milliseconds 80
   }
   $ids=$ui.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.AutomationId}
   throw "Missing $id · $ids"
}

function Invoke-EditorButton([string]$id) {
   (Find-EditorElement $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
   Start-Sleep -Milliseconds 250
}
function Open-EditorFile([string]$file) {
   [InputDesktop]::Guard($hwnd,$p.Id,$false)
   $rect=(Find-EditorElement "file/$file").Current.BoundingRectangle
   $b=[InputDesktop]::Bounds($hwnd)
   $xy=([int]($rect.X+$rect.Width/2)-$b[0]) -bor (([int]($rect.Y+$rect.Height/2)-$b[1]) -shl 16)
   $null=[KNE.Win]::PostMessageW($hwnd,512,0,$xy)
   $null=[KNE.Win]::PostMessageW($hwnd,516,2,$xy)
   $null=[KNE.Win]::PostMessageW($hwnd,517,0,$xy)
   Invoke-EditorButton 'menu/0'
}
function Set-Text([string]$id,[string]$text) {
   $field=(Find-EditorElement $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
   $field.SetValue($text)
   Start-Sleep -Milliseconds 250
}
function Confirm-EditorDialog([string]$action) {
   "Dialog $action"
   $button=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$action)
   for ($i=0;$i -lt 50;$i++) {
      $modal=[InputDesktop]::FindOwned($p.Id,$hwnd)
      if ($modal -ne [IntPtr]::Zero) {
          if ($i -eq 0) { "Modal $modal" }
          $child=[Windows.Automation.AutomationElement]::FromHandle($modal)
          if ($i -eq 0) { "Provider $($child.Current.Name)" }
          $answer=$child.FindFirst([Windows.Automation.TreeScope]::Descendants,$button)
          if ($answer) {
              $box=$answer.Current.BoundingRectangle
              "Press $action $box"
              [InputDesktop]::Click($modal,$p.Id,$false,[int]($box.X+$box.Width/2),[int]($box.Y+$box.Height/2))
              Start-Sleep -Milliseconds 300
              return
          }
      }
      Start-Sleep -Milliseconds 100
   }
   throw "Missing modal action $action"
}
