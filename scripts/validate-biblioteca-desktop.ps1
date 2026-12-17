param([switch]$SkipBuild)
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$folder='biblioteca-desktop'
$evidence=Join-Path $workspace ('artifacts/validation/'+$folder)
$runner=Join-Path $PSScriptRoot 'validate-standards-visual.ps1'
foreach($process in (Get-Process -Name 'Lims.VisualValidation.biblioteca-desktop' -ErrorAction SilentlyContinue)){
    if($process.Path -and $process.Path.StartsWith($evidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
        $null=$process.CloseMainWindow()
        if(-not $process.WaitForExit(5000)){throw 'Cierre la ventana anterior de validación de Biblioteca y reintente.'}
    }
}
if(-not $SkipBuild){
    dotnet build (Join-Path $workspace 'Tests/Frontend/Lims.Desktop.VisualHarness/Lims.Desktop.VisualHarness.csproj') --no-restore -m:1 -p:Platform=x64 -p:UseSharedCompilation=false --verbosity quiet
    if($LASTEXITCODE -ne 0){throw 'No se pudo compilar la validación nativa de Biblioteca.'}
}
$result=Join-Path $evidence 'biblioteca.json'
foreach($file in @($result,(Join-Path $evidence 'window.json'),(Join-Path $evidence 'error.txt'),(Join-Path $evidence 'crash.txt'))){if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file -Force}}
& $runner -Action Start -SkipBuild -IsolatedIdentity -EvidenceFolder $folder
$deadline=[DateTime]::UtcNow.AddSeconds(30)
while(-not(Test-Path -LiteralPath (Join-Path $evidence 'window.json'))){if([DateTime]::UtcNow -gt $deadline){throw 'No arrancó la ventana aislada de Biblioteca; revise launch.err.log.'};Start-Sleep -Milliseconds 100}
& $runner -Action Command -Command '{"action":"biblioteca"}' -EvidenceFolder $folder
if(-not(Test-Path -LiteralPath $result)){throw 'No se generó evidencia de Biblioteca.'}
$report=Get-Content -LiteralPath $result -Raw | ConvertFrom-Json
if(-not $report.Passed){throw 'Falló la validación nativa de Biblioteca.'}
$report
