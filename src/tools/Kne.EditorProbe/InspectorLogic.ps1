# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

function New-InspectorNodes {
    @(
        @{Id='start';Kind='Start';X=5;Y=386;Next='sum';Width=180},
        @{Id='sum';Kind='Arithmetic';X=222;Y=40;Width=180;Variable='result'},
        @{Id='recipe';Kind='Formula';Variable='score';Calculation=@{FormulaName='Очки'};X=440;Y=40;Width=180},
        @{Id='weights';Kind='WeightedRandom';Variable='roll';X=5;Y=210;Width=180},
        @{Id='condition';Kind='CompoundCondition';X=222;Y=210;Width=180},
        @{Id='add';Kind='ListAdd';X=440;Y=210;Width=180},
        @{Id='copy';Kind='Formula';Variable='copy';Calculation=@{FormulaName='Копия'};X=5;Y=40;Width=180}
    )
}

function Test-Inspector {
    function Select-Option([string]$id,[int]$index){
        Click-Field $id
        Click-Field "option/$index/$id"
    }
    function Check-Value([string]$id,[string]$expected){
        if ((Find-Field $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $expected){
            throw "Unexpected value $id"
        }
    }
    Set-Text CalculationAInput 'sqrt('
    Check-Value CalculationAInput 'sqrt('
    Set-Text CalculationAInput 'sqrt(9)'
    Set-Text CalculationBInput '2'
    Select-Option CalculationOperatorInput 2
    'Arithmetic'
    Select-Block 470 80
    Set-Text formulaName 'Бонус'
    Set-Text cell0_0 'baseScore'
    Set-Text cell0_1 '42'
    Invoke-Field addRow
    Set-Text cell1_1 'baseScore * 2'
    Invoke-Field addRow
    Set-Text cell2_1 '999'
    Invoke-Field removeRow
    'Formula'
    Select-Block 35 240
    Set-Text cell0_1 '-2'
    Check-Value cell0_1 '-2'
    Set-Text cell0_1 '0.25'
    Invoke-Field addRow
    Set-Text cell2_0 '15'
    'Weights'
    Select-Block 250 240
    Select-Option groupType 3
    Invoke-Field group0
    Invoke-Field group1
    Set-Text ConditionAValueInput 'lives'
    Invoke-Field parentGroup
    Invoke-Field addGroup
    Invoke-Field deleteGroup0
    Invoke-Field parentGroup
    'Condition'
    Select-Block 470 240
    Set-Text LogicListInput 'scores'
    # The old operand is empty. The numeric type must remain selected until
    # a compatible value makes the entire command valid again.
    Select-Option LogicAKindInput 1
    Set-Text LogicAValueInput '25'
    'Operand'
    Select-Block 35 80
    Click-Field formulaName
    foreach ($i in 1..7) {
        $p.StandardInput.WriteLine('1 Tab')
        Start-Sleep -Milliseconds 120
    }
    Invoke-Field findFormula
    Start-Sleep -Milliseconds 450
    Select-Option templates 0
    Check-Value formulaName 'Бонус'
    Set-Text cell0_1 '7'
    'Project template'
    Invoke-Field code-save
    $n=(Get-Content $path -Raw|ConvertFrom-Json).Nodes
    if ($n[1].Calculation.Operator -ne '*' -or $n[1].Calculation.A -ne 'sqrt(9)' -or $n[1].Calculation.B -ne '2'){throw 'Arithmetic'}
    if ($n[2].Calculation.Steps.Count -ne 2 -or $n[2].Calculation.Steps[0].Expression -ne '42'){throw 'Independent steps'}
    if ($n[3].Calculation.Weights.Count -ne 3 -or $n[3].Calculation.Weights[0].Weight -ne 0.25 -or $n[3].Calculation.Weights[2].Value -ne '15'){throw 'Weights'}
    $group=$n[4].Logic.Condition
    if ($group.Operator -ne 'not' -or $group.Children[0].Children.Count -ne 2 -or $group.Children[0].Children[0].A.Value -ne 'lives'){throw 'Condition'}
    if ($n[5].Logic.List -ne 'scores' -or $n[5].Logic.A.Kind -ne 'number' -or $n[5].Logic.A.Value -ne '25'){throw 'Operand'}
    if ($n[6].Variable -ne 'copy' -or $n[6].Calculation.Steps[0].Expression -ne '7' -or
        $n[6].Calculation.Steps[1].Expression -ne 'baseScore * 2'){throw 'Formula template'}
}
