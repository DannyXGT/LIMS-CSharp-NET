param([switch]$SkipBuild,[switch]$SkipStart,[int]$Width=1366,[int]$Height=768,[switch]$Expanded,[string]$EvidenceFolder='import-flow-20261126')
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$driver=Join-Path $PSScriptRoot 'validate-standards-visual.ps1'
$folder=$EvidenceFolder
$evidence=Join-Path $workspace ('artifacts/validation/'+$folder)
if(-not $SkipBuild){
    dotnet build (Join-Path $workspace 'Tests/Frontend/Lims.Desktop.VisualHarness/Lims.Desktop.VisualHarness.csproj') --no-restore -p:Platform=x64 -m:1 -p:UseSharedCompilation=false -v:minimal
    if($LASTEXITCODE){throw 'Falló la compilación del harness nativo.'}
}
if(-not $SkipStart){
    $evidenceRoot=[IO.Path]::GetFullPath($evidence)+[IO.Path]::DirectorySeparatorChar
    Get-Process -Name ('Lims.VisualValidation.'+$folder) -ErrorAction SilentlyContinue |
        Where-Object {$_.Path -and $_.Path.StartsWith($evidenceRoot,[StringComparison]::OrdinalIgnoreCase)} | Stop-Process
    & $driver -Action Start -SkipBuild -IsolatedIdentity -EvidenceFolder $folder
}
$deadline=[DateTime]::UtcNow.AddSeconds(20)
while(-not(Test-Path -LiteralPath (Join-Path $evidence 'window.json'))){
    if([DateTime]::UtcNow -gt $deadline){throw 'No inició la ventana aislada. Consulte launch.err.log.'}
    Start-Sleep -Milliseconds 150
}
foreach($scenario in @('empty','selected','timeout','review')){
    & $driver -Action Command -EvidenceFolder $folder -Command (@{action='planningImport';scenario=$scenario;width=$Width;height=$Height;workspace='planning';expanded=$Expanded.IsPresent}|ConvertTo-Json -Compress)
    $result=Get-Content -LiteralPath (Join-Path $evidence ('planning-import-'+$scenario+'.json')) -Raw|ConvertFrom-Json
    if(-not $result.Passed){throw ('Falló el escenario '+$scenario)}
    & $driver -Action Capture -EvidenceFolder $folder -Name ('import-'+$scenario)
    Copy-Item -LiteralPath (Join-Path $evidence ('planning-import-'+$scenario+'.json')) -Destination (Join-Path $evidence ('planning-import-'+$scenario+'-'+$Width+'x'+$Height+'.json'))
    Copy-Item -LiteralPath (Join-Path $evidence ('import-'+$scenario+'.png')) -Destination (Join-Path $evidence ('import-'+$scenario+'-'+$Width+'x'+$Height+'.png'))
    if($scenario -eq 'review'){
        foreach($reviewImage in @('review-content','review-equivalences','review-saving','import-summary')){
            Copy-Item -LiteralPath (Join-Path $evidence ($reviewImage+'.png')) -Destination (Join-Path $evidence ($reviewImage+'-'+$Width+'x'+$Height+'.png'))
        }
    }
    Write-Output ($scenario+': PASS; HTTP requests: '+$result.Requests)
}
& $driver -Action Command -EvidenceFolder $folder -Command (@{action='planningImportConfirmation'}|ConvertTo-Json -Compress)
$confirmation=Get-Content -LiteralPath (Join-Path $evidence 'import-confirmation-flow.json') -Raw|ConvertFrom-Json
if(-not $confirmation.Passed){throw 'Falló el recorrido de los botones Importar y Agregar a Planificación.'}
Write-Output 'Importar -> revisión -> Agregar: PASS; éxito con recarga bloqueada, conflicto y timeout.'
Write-Output ('Evidencia de WinUI con archivos y HTTP ficticios: '+$evidence)
