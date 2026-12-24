param(
 [Parameter(Mandatory=$true)][string]$Fixture,
 [long]$Window=0,
 [ValidateSet('windows','tree','invoke','expand','select','input','resize','capture','close','toggle','focus','value','maximize','menu')][string]$Action='windows',
 [string]$Id='', [string]$Name='', [string]$Value='', [string]$Match='.', [int]$Limit=80
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase,System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class WindowInfo {
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
 [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h,uint relation);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
}
"@
[void][WindowInfo]::SetThreadDpiAwarenessContext([IntPtr](-4))
$record=Get-Content -Raw -LiteralPath (Join-Path $Fixture 'instance.json') | ConvertFrom-Json
$hostProcess=Get-Process -Id $record.Pid
if($hostProcess.StartTime.ToUniversalTime().Ticks -ne $record.Start -or $hostProcess.ProcessName -notin 'ETABS','SAFE' -or [IO.Path]::GetFullPath([string]$record.Model) -ne (Join-Path (Resolve-Path $Fixture) ("QA_"+$hostProcess.ProcessName+"_SDK.mcp-copy."+$(if($hostProcess.ProcessName -eq 'SAFE'){'fdb'}else{'edb'})))) {throw 'Fixture identity mismatch.'}
$root=[Windows.Automation.AutomationElement]::RootElement
$filter=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty,[int]$hostProcess.Id)
$windows=$root.FindAll([Windows.Automation.TreeScope]::Children,$filter)
if(!@($windows | Where-Object { $_.Current.Name -like ('*'+[IO.Path]::GetFileNameWithoutExtension([string]$record.Model)+'*') }).Count) {throw 'Fixture title not found.'}
function Show-Element($element) {
 if(!$element){return}
 $c=$element.Current
 $text=("{0} {1} [{2}] {3} {4} {5}" -f $c.NativeWindowHandle,$c.ControlType.ProgrammaticName.Replace("ControlType.",""),$c.AutomationId,$c.Name,$c.BoundingRectangle,($element.GetSupportedPatterns().ProgrammaticName -join ","))
 if($text -match $Match){$text}
}
if($Action -eq 'windows'){
 foreach($item in $windows){ Show-Element $item };return
}
if(!$Window){throw 'Select an observed lab window.'}
$w=[Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Window)
if(!$w -or $w.Current.ProcessId -ne $hostProcess.Id){throw 'Select one current lab HWND.'}
$h=[IntPtr]$Window
"PID $($hostProcess.Id) owner $([WindowInfo]::GetWindow($h,4)) DPI $([WindowInfo]::GetDpiForWindow($h))"
if($Action -eq 'menu'){
 if($Name -notin 'Add/Show Plugins...','SDK QA Audit','SDK QA Foundations' -or $w.Current.Name -notlike '*QA_*_SDK.mcp-copy*'){throw 'Use the lab menu or a temporary QA label.'}
 $tools=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,'Tools')
 $item=$w.FindFirst([Windows.Automation.TreeScope]::Descendants,$tools)
 $pattern=$item.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
 if($pattern.Current.ExpandCollapseState -ne 'Expanded'){$pattern.Expand()}
 Start-Sleep -Milliseconds 240
 $Action='invoke'
}
if($Action -eq 'maximize'){
 if ($w.Current.Name -notlike '*QA_*_SDK.mcp-copy*'){throw 'Only the main test window can be maximized.'}
 $w.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([Windows.Automation.WindowVisualState]::Maximized);return
}
if($Action -eq 'capture'){
 $rect=$w.Current.BoundingRectangle
 if($Value -notmatch '^[A-Za-z0-9_-]{1,60}$'){throw 'Use a new PNG base name.'}
 $file=Join-Path (Resolve-Path $Fixture) ($Value+'.png')
 if(Test-Path -LiteralPath $file){throw 'Image already exists.'}
 $bmp=New-Object Drawing.Bitmap([int]$rect.Width,[int]$rect.Height)
 $g=[Drawing.Graphics]::FromImage($bmp)
 $dc=$g.GetHdc()
 try { $ok=[WindowInfo]::PrintWindow($h,$dc,2) } finally {$g.ReleaseHdc($dc);$g.Dispose()}
 try{if(!$ok){throw 'PrintWindow failed.'};$bmp.Save($file,[Drawing.Imaging.ImageFormat]::Png)} finally {$bmp.Dispose()}
 return
}
if($Action -in 'close','resize'){
 if($w.Current.Name -notin 'ETABS Model Quality Auditor','SAFE Foundation Results Viewer'){throw 'Only demo windows can be closed or resized.'}
 if($Action -eq 'close'){ $w.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
 else{if($Value -notmatch '^(\d{3,4})x(\d{3,4})$'){throw 'Use widthxheight.'};$w.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern).Resize([double]$Matches[1],[double]$Matches[2])};return
}
if($Action -eq 'tree'){
 $found=$w.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
 $found | ForEach-Object { Show-Element $_ } | Select-Object -First $Limit
 return
}
if($Id){ $property=[Windows.Automation.AutomationElement]::AutomationIdProperty;$key=$Id }
elseif($Name){$property=[Windows.Automation.AutomationElement]::NameProperty;$key=$Name}
else{throw 'Specify an exact id or control name.'}
$cond=New-Object Windows.Automation.PropertyCondition($property,$key)
$targets=$w.FindAll([Windows.Automation.TreeScope]::Descendants,$cond)
if($targets.Count -ne 1){throw "Expected unique control, found $($targets.Count)"}
$control=$targets[0]
if($control.Current.ProcessId -ne $hostProcess.Id){throw 'Foreign UI element.'}
Show-Element $control
switch($Action) {
 'invoke' {$control.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
 'expand' {$control.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()}
 'select' {$control.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()}
 'input' {$control.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($Value)}
 'value' {$control.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value}
 'toggle' {$control.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()}
 'focus' {$control.SetFocus()}
}
