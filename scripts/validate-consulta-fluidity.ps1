param([string]$EvidenceFolder='consulta-fast-dec02')
$ErrorActionPreference='Stop'
$workspace=Split-Path $PSScriptRoot -Parent
$evidence=Join-Path $workspace ('artifacts/validation/'+$EvidenceFolder)
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ConsultationPointer {
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll")] public static extern bool SetPhysicalCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
}
'@
[ConsultationPointer]::SetThreadDpiAwarenessContext([IntPtr](-4))|Out-Null
$handle=[IntPtr](Get-Content (Join-Path $evidence 'window.json') -Raw|ConvertFrom-Json).hwnd
$window=[Windows.Automation.AutomationElement]::FromHandle($handle)
$process=Get-Process -Id $window.Current.ProcessId
$allowed=[IO.Path]::GetFullPath($evidence)+[IO.Path]::DirectorySeparatorChar
if(-not $process.Path.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Solo se permite el proceso del harness aislado.'}
function Cell([int]$row,[int]$column){
 $prefix="F$row C$column "
 foreach($item in $window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Text))){if($item.Current.Name.StartsWith($prefix) -and -not $item.Current.IsOffscreen){return $item}}
 throw "Celda no visible: $prefix"
}
function Snapshot([string]$name){
 & (Join-Path $PSScriptRoot 'validate-standards-visual.ps1') -Action Command -EvidenceFolder $EvidenceFolder -Command (@{action='consultationSnapshot';name=$name}|ConvertTo-Json -Compress)|Out-Null
 Get-Content (Join-Path $evidence ($name+'.json')) -Raw|ConvertFrom-Json
}
function Drag($from,$to){
 [ConsultationPointer]::SetForegroundWindow($handle)|Out-Null
 $list=$window.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::List))
 $list.SetFocus()
 Start-Sleep -Milliseconds 180
 $owner=[uint32]0
 [ConsultationPointer]::GetWindowThreadProcessId([ConsultationPointer]::GetForegroundWindow(),[ref]$owner)|Out-Null
 if($owner -ne $window.Current.ProcessId){throw 'La ventana aislada no tiene el foco; no se envía entrada de mouse.'}
 $a=$from.Current.BoundingRectangle;$b=$to.Current.BoundingRectangle
 $x=$a.Left+[Math]::Min(20,$a.Width/2);$y=$a.Top+$a.Height/2
 [ConsultationPointer]::SetPhysicalCursorPos([int]$x,[int]$y)|Out-Null
 [ConsultationPointer]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
 for($i=1;$i -le 15;$i++){
  [ConsultationPointer]::SetPhysicalCursorPos([int]($x+($b.Left+20-$x)*$i/15),[int]($y+($b.Top+$b.Height/2-$y)*$i/15))|Out-Null
  [ConsultationPointer]::mouse_event(1,1,0,0,[UIntPtr]::Zero)
  Start-Sleep -Milliseconds 18
 }
 [ConsultationPointer]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
 Start-Sleep -Milliseconds 180
}
$first=Cell 2 1;$last=Cell 6 4
Drag $first $last
$forward=Snapshot 'drag-forward'
if($forward.range.top -ne 1 -or $forward.range.left -ne 0 -or $forward.range.bottom -ne 5 -or $forward.range.right -ne 3){throw ('Rango arrastrado incorrecto: '+($forward.range|ConvertTo-Json -Compress))}
if(($forward.copy -split '\r?\n').Count -ne 5 -or ($forward.copy -split '\r?\n')[0].Split("`t").Count -ne 4){throw 'Copia del rango incorrecta.'}
Drag $last $first
$reverse=Snapshot 'drag-reverse'
if($reverse.copy -ne $forward.copy){throw 'El arrastre inverso no conserva el rango.'}
$pin=(Cell 2 4).Current.BoundingRectangle.Left
$scroll=$null
foreach($element in $window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)){
 $pattern=$null
 if($element.TryGetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern,[ref]$pattern) -and $pattern.Current.HorizontallyScrollable){$scroll=$pattern;break}
}
if(-not $scroll){throw 'Falta la barra horizontal accesible.'}
$scroll.SetScrollPercent(60,-1)
Start-Sleep -Milliseconds 300
if([Math]::Abs((Cell 2 4).Current.BoundingRectangle.Left-$pin) -gt 1){throw 'JOB se mueve al desplazar horizontalmente.'}
Drag (Cell 2 1) (Cell 6 4)
$horizontal=Snapshot 'drag-horizontal'
if($horizontal.copy -ne $forward.copy){throw 'La selecciÃ³n pierde precisiÃ³n tras el scroll horizontal.'}
$r=(Cell 6 4).Current.BoundingRectangle
[ConsultationPointer]::SetPhysicalCursorPos([int]($r.Left+20),[int]($r.Top+$r.Height/2))|Out-Null
for($i=0;$i -lt 12;$i++){[ConsultationPointer]::mouse_event(0x800,0,0,4294967176,[UIntPtr]::Zero);Start-Sleep -Milliseconds 22}
Start-Sleep -Milliseconds 400
$wheel=Snapshot 'mouse-wheel'
if($wheel.scrollPosition.vertical -le 0){throw 'La rueda no desplaza verticalmente.'}
if($wheel.realizedRows -gt 100 -or $wheel.createdCellsSinceInitial -gt 1200){throw 'La tabla deja de reciclar las celdas durante el scroll.'}
$result=@{Passed=$true;Boundary='Actual native mouse drag, reverse drag, horizontal scroll and mouse wheel; synthetic rows; isolated WinUI harness';Forward=$forward.range;Horizontal=$horizontal.scrollPosition;Wheel=$wheel.scrollPosition;CreatedCellsSinceInitial=$wheel.createdCellsSinceInitial;RealizedRows=$wheel.realizedRows}
$result|ConvertTo-Json -Depth 5|Set-Content (Join-Path $evidence 'pointer-acceptance.json')
$result|ConvertTo-Json -Depth 5

