param([switch]$SkipBuild, [switch]$SkipStart)
$ErrorActionPreference = 'Stop'
$driver = Join-Path $PSScriptRoot 'validate-standards-visual.ps1'
$folder = 'stock-readable-errors'
$evidence = Join-Path $PSScriptRoot '../artifacts/validation/stock-readable-errors'
function Send-StockErrorCommand($data) {
    & $driver -Action Command -EvidenceFolder $folder -Command ($data | ConvertTo-Json -Depth 12 -Compress)
    Start-Sleep -Milliseconds 180
}
if (-not $SkipStart) {
    & $driver -Action Start -EvidenceFolder $folder -IsolatedIdentity -SkipBuild:$SkipBuild
}
$deadline = [DateTime]::UtcNow.AddSeconds(30)
while (-not (Test-Path (Join-Path $evidence 'window.json'))) {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'The WinUI fixture did not start.' }
    Start-Sleep -Milliseconds 200
}
Send-StockErrorCommand @{action='preparations'}
Send-StockErrorCommand @{action='stockEditor'}
Start-Sleep -Milliseconds 600
Send-StockErrorCommand @{action='stockSelect';index=0}
Send-StockErrorCommand @{action='formClosePopup'}
foreach ($field in @(@{field='ConcentrationBox';text='100'},@{field='FinalQuantityBox';text='100'},@{field='ActualQuantityBox';text='10.1'})) {
    $field.action='stockText'; Send-StockErrorCommand $field
}
Send-StockErrorCommand @{action='stockDate';field='ExpirationDatePicker';text='2027-06-24T00:00:00-06:00'}
Send-StockErrorCommand @{action='stockMixture';rows=@(@{id=4;percent='100'})}
Send-StockErrorCommand @{action='formSaveFailure'}
Send-StockErrorCommand @{action='stockSave'}
foreach ($width in @(1366,1920)) {
    $height = if ($width -eq 1366) {768} else {1080}
    Send-StockErrorCommand @{action='size';width=$width;height=$height}
    Send-StockErrorCommand @{action='permissionActivate'}
    Start-Sleep -Milliseconds 250
    $name = 'stock-save-error-' + $width
    Send-StockErrorCommand @{action='formReport';name=$name}
    $report = Get-Content (Join-Path $evidence ($name+'.json')) -Raw -Encoding utf8 | ConvertFrom-Json
    if ($report.Message -notlike 'No se pudo guardar el Stock preparado.*') { throw 'The save failure lost its explanation.' }
    if ($report.Message -notmatch 'InvalidOperationException: Sequence contains no elements' -or $report.Message -notmatch 'Paso: Leer el Stock guardado') { throw 'The original exception or failed save stage is missing.' }
    if ($report.Message -match 'Referencia de soporte|stock-diagnostic-fixture-123') { throw 'A support code is still displayed to the user.' }
    if (-not $report.error.visible -or ($report.error.y + $report.error.height) -gt $report.footer.y + 1) { throw 'The full error is not visible above the footer.' }
    if (($report.footer.y + $report.footer.height) -gt $report.Size.Height + 1) { throw 'The footer extends beyond the visible dialog.' }
    if (-not $report.saveEnabled -or $report.Calculation.ActualWeight -ne 10.1) { throw 'The failed save lost form data or retry availability.' }
    & $driver -Action Capture -EvidenceFolder $folder -Name $name
}
Send-StockErrorCommand @{action='stockReport'}
$stock = Get-Content (Join-Path $evidence 'interaction.json') -Raw -Encoding utf8 | ConvertFrom-Json
if ($stock.CreateCalls -ne 1 -or $null -ne $stock.Created -or $stock.AvailableQuantity -ne 250) { throw 'The fixture error changed inventory or created a preparation.' }
@{fixtureOnly=$true;passed=$true;resolutions=@('1366x768','1920x1080');scale=$report.RasterizationScale;checks=@('real WinUI Stock save surface','cause and next step without support codes','full message above footer','form and retry preserved','no fixture inventory consumption')} |
    ConvertTo-Json -Depth 5 | Set-Content (Join-Path $evidence 'validation-result.json') -Encoding utf8
Write-Output 'Readable Stock save-error UI validation passed (fixture only).'
if (-not $SkipStart) {
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $stockErrorWindow = Get-Content (Join-Path $evidence 'window.json') -Raw | ConvertFrom-Json
    $stockErrorElement = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$stockErrorWindow.hwnd)
    $stockErrorProcess = Get-Process -Id $stockErrorElement.Current.ProcessId
    if (-not $stockErrorProcess.Path.StartsWith([IO.Path]::GetFullPath($evidence) + '\', [StringComparison]::OrdinalIgnoreCase)) {throw 'Unexpected fixture process.'}
    $null = $stockErrorProcess.CloseMainWindow()
}
