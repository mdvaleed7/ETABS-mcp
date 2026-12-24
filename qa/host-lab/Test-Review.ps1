# Offline check of the exact synthetic fixture, table exports and the full native HTML snapshot.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Fixture,[Parameter(Mandatory)][ValidateSet('ETABS','SAFE')][string]$Product)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Require-Fact([bool]$Condition, [string]$What) {
    if (!$Condition) { throw "Cannot verify $What" }
}
function Read-JsonFile([string]$Name) {
    Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $Fixture "$Name.json") | ConvertFrom-Json
}
function Read-Number([string]$Text) {
    $v = [double]::Parse($Text, [Globalization.NumberStyles]::Float, [CultureInfo]::InvariantCulture)
    Require-Fact (![double]::IsNaN($v) -and ![double]::IsInfinity($v)) "finite value"
    return $v
}
function Read-FixtureTable([string]$Key, [hashtable]$Units) {
    $t = Read-JsonFile $Key
    Require-Fact ($t.k -ceq $Key -and $t.version -ceq $catalog.version -and $t.rc -eq 0 -and $t.display -eq 0 -and $t.v -eq 1 -and $t.dv -eq $t.v) "$Key schema, version or read status"
    Require-Fact ($t.rows -gt 0 -and $t.fields.Count -gt 0 -and $t.rows*$t.fields.Count -eq $t.values.Count -and $t.fk.Count -eq $t.units.Count -and $t.nf -eq $t.fk.Count) "$Key dimensions"
    Require-Fact (@($t.fields|Sort-Object -Unique).Count -eq $t.fields.Count -and @($t.fk|Sort-Object -Unique).Count -eq $t.nf) "$Key duplicate fields"
    foreach($k in $Units.Keys) {
        $i=[array]::IndexOf($t.fk,$k)
        Require-Fact ($i -ge 0 -and $t.fields -ccontains $k -and $t.units[$i] -ceq $Units[$k]) "$Key field $k and units"
    }
    for ($i=0; $i -lt $t.rows; $i++) {
        $row=@{}
        for ($j=0; $j -lt $t.fields.Count; $j++) {
            $row[$t.fields[$j]]=$t.values[$i*$t.fields.Count+$j]
        }
        [pscustomobject]$row
    }
}
$catalog=Read-JsonFile 'tables'
$cases=Read-JsonFile 'cases'
$idx=[array]::IndexOf($cases.cases,'QA_UNIT')
Require-Fact ($idx -ge 0 -and $cases.states[$idx] -eq 4 -and $catalog.units -ceq 'kN_m_C') 'finished QA_UNIT in kN_m_C'
$plugin=if ($Product -eq 'SAFE') {'FoundationResultsViewer'} else {'ModelQualityAuditor'}
$report=Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $Fixture "$plugin.html")
$report=[Net.WebUtility]::HtmlDecode($report)
Require-Fact ($report.Contains("QA_$($Product)_SDK.mcp-copy.") -and $report.Contains('kN_m_C') -and $report.Contains("$Product $($catalog.version)")) 'fixture name, units and version'
$base=@(Read-FixtureTable 'Base Reactions' @{FZ='kN'; MX='kN-m'; MY='kN-m'; X='m';Y='m';Z='m'} | Where-Object { $_.OutputCase -ceq 'QA_UNIT' -and $_.CaseType -ceq 'LinStatic' })
Require-Fact ($base.Count -eq 1) 'one static reaction'
$r=$base[0]
foreach ($k in 'X','Y','Z') { Require-Fact ((Read-Number $r.$k) -eq 0) "zero coordinate $k" }
$fz=Read-Number $r.FZ
$mx=Read-Number $r.MX
$my=Read-Number $r.MY
if ($Product -eq 'ETABS') {
    Require-Fact ([Math]::Abs($fz-10) -le .001 -and [Math]::Abs($my+40) -le .001 -and [Math]::Abs($mx) -le .001) 'cantilever equilibrium'
    $frames=@(Read-FixtureTable 'Frame Assignments - Property Modifiers' @{I2Mod='';I3Mod=''})
    Require-Fact ($frames.Count -eq 1 -and $frames[0].UniqueName -ceq '1') 'single QA frame'
    $f=$frames[0]
    $fields='AMod','A2Mod','A3Mod','JMod','I2Mod','I3Mod','MMod','WMod'
    $expected=1,1,1,1,0.7,0.35,1,1
    for ($i=0; $i -lt $fields.Count; $i++) {
        Require-Fact ((Read-Number $f.($fields[$i])) -eq $expected[$i]) "frame $($fields[$i])"
    }
    Require-Fact ($report -cmatch '<td>Modifiers</td><td>Frame 1</td><td>A=1\s+As2=1\s+As3=1\s+J=1\s+I22=0\.7\s+I33=0\.35\s+Mass=1\s+Weight=1</td><td>Review</td>' -and $report.Contains('QA_RC') -and $report.Contains($f.Story) -and $report.Contains($f.Label)) 'frame assignment and eight factors in native report'
    "ETABS QA_UNIT FZ $fz kN, MY $my kN m. Frame 1 and eight object modifiers verified."
    return
}
Require-Fact ([Math]::Abs($fz-180) -le .01 -and [Math]::Abs($mx) -le .01 -and [Math]::Abs($my) -le .01) 'mat equilibrium'
$soil=@(Read-FixtureTable 'Soil Pressures' @{SoilPressure='kN/m2';GlobalX='m';GlobalY='m'} | Where-Object { $_.OutputCase -ceq 'QA_UNIT' -and $_.CaseType -ceq 'LinStatic' })
Require-Fact ($soil.Count -eq 64 -and [regex]::Matches($report,'<td>Soil pressure</td><td>QA_UNIT</td>').Count -eq 64) '64 soil rows'
$force=0.0
$covered=@{}
foreach ($element in ($soil | Group-Object ShellElm)) {
    $corners=@{}
    $sum=0.0
    foreach ($s in $element.Group) {
        $x=Read-Number $s.GlobalX
        $y=Read-Number $s.GlobalY
        Require-Fact ($x -in (-2..2) -and $y -in (-2..2)) 'specified mesh'
        $corners["$x/$y"]=$true
        $sum-=Read-Number $s.SoilPressure
        $line="<td>Soil pressure</td><td>QA_UNIT</td><td>Area 1 / $($s.ShellElm) / joint $($s.Joint)     $($s.SoilPressure) kN/m2   (CSI sign)</td>"
        Require-Fact ($s.UniqueName -ceq '1' -and $report.Contains($line)) "signed native pressure $($s.Joint)"
    }
    $xx=@($element.Group | ForEach-Object { Read-Number $_.GlobalX } | Sort-Object -Unique)
    $yy=@($element.Group | ForEach-Object { Read-Number $_.GlobalY } | Sort-Object -Unique)
    Require-Fact ($element.Count -eq 4 -and $corners.Count -eq 4 -and $xx.Count -eq 2 -and $yy.Count -eq 2 -and $xx[1]-$xx[0] -eq 1 -and $yy[1]-$yy[0] -eq 1) 'unit square with four unique corners'
    $covered["$($xx[0])/$($yy[0])"]=$true
    # Bilinear pressure over each 1 m2 square. Compression in the CSI table is negative.
    $force+=$sum/4
}
Require-Fact ($covered.Count -eq 16 -and [Math]::Abs($force-180) -le 0.01) 'complete mesh and integrated pressure'
"SAFE QA_UNIT FZ $fz kN. Integrated upward reaction $force kN. 64 signed native pressure rows verified."
$punch=@(Read-FixtureTable 'Concrete Slab Design - Punching Shear Data' @{ShrStrMax='kN/m2';ShrStrCap='kN/m2';Vu='kN';Depth='m';Perimeter='m'})
Require-Fact ($punch.Count -eq 1 -and (Read-JsonFile 'design-status').design -eq 0) 'one design result'
$p=$punch[0]
Require-Fact ($p.Point -ceq '5' -and $p.Combo -ceq 'DConS1' -and $p.Status -ceq 'OK' -and $report.Contains("DConS1 / CSI OK / ratio $($p.Ratio)") -and $report.Contains("$($p.ShrStrMax) kN/m2") -and $report.Contains("$($p.ShrStrCap) kN/m2")) 'native punching row'
$capacity=Read-Number $p.ShrStrCap
$demand=Read-Number $p.ShrStrMax
$area=(Read-Number $p.Depth)*(Read-Number $p.Perimeter)
Require-Fact ($capacity -gt 0 -and $area -gt 0 -and [Math]::Abs($demand/$capacity-(Read-Number $p.Ratio)) -le .00001) 'displayed stress ratio'
Require-Fact ((Read-Number $p.Mu2) -eq 0 -and (Read-Number $p.Mu3) -eq 0 -and [Math]::Abs([Math]::Abs((Read-Number $p.Vu))/$area-$demand) -le .01) 'concentric average punching demand'
"SAFE DConS1 shear demand $demand kN/m2. Display ratio $($p.Ratio) verified arithmetically. Code capacity not checked."
