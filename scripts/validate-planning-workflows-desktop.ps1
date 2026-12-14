param([switch]$SkipBuild)
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$folder='planning-workflows-20261214'
$evidence=Join-Path $workspace ('artifacts/validation/'+$folder)
$runner=Join-Path $PSScriptRoot 'validate-standards-visual.ps1'
if(-not $SkipBuild){
    dotnet build (Join-Path $workspace 'Tests/Frontend/Lims.Desktop.VisualHarness/Lims.Desktop.VisualHarness.csproj') --no-restore -m:1 -p:Platform=x64 -p:UseSharedCompilation=false --verbosity quiet
    if($LASTEXITCODE -ne 0){throw 'No se pudo compilar la validación de Gestiones de pruebas.'}
}
# Only this disposable fixture identity, launched from this evidence directory, may be closed.
$fixture=Get-Process -Name ('Lims.VisualValidation.'+$folder) -ErrorAction SilentlyContinue
foreach($process in $fixture){
    if($process.Path -and $process.Path.StartsWith($evidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
        $null=$process.CloseMainWindow()
        if(-not $process.WaitForExit(5000)){throw 'Cierre la ventana anterior de validación y vuelva a ejecutar.'}
    }
}
$result=Join-Path $evidence 'workflows.json'
if(Test-Path -LiteralPath $result){Remove-Item -LiteralPath $result -Force}
& $runner -Action Start -SkipBuild -IsolatedIdentity -EvidenceFolder $folder
$stage=Get-ChildItem -LiteralPath $evidence -Directory -Filter 'stage-*' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$launchError=Join-Path $stage.FullName 'launch.err.log'
$deadline=[DateTime]::UtcNow.AddSeconds(30)
while(-not(Test-Path -LiteralPath (Join-Path $evidence 'window.json'))){
    if((Test-Path -LiteralPath $launchError) -and (Get-Item -LiteralPath $launchError).Length -gt 0){throw ([IO.File]::ReadAllText($launchError))}
    if([DateTime]::UtcNow -gt $deadline){throw 'Windows no inició la aplicación aislada de validación.'}
    Start-Sleep -Milliseconds 100
}
& $runner -Action Command -Command '{"action":"planningWorkflows"}' -EvidenceFolder $folder
if(-not(Test-Path -LiteralPath $result)){throw 'No se generó evidencia de Gestiones de pruebas.'}
$report=Get-Content -LiteralPath $result -Raw | ConvertFrom-Json
if(-not $report.Passed){throw 'Falló la validación visual de Gestiones de pruebas.'}
$report
