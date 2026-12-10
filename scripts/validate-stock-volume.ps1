param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$driver = Join-Path $PSScriptRoot 'validate-standards-visual.ps1'
$folder = 'stock-volume'
$evidence = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ('../artifacts/validation/' + $folder)))
function Send-VolumeCommand($data) {
    & $driver -Action Command -EvidenceFolder $folder -Command ($data | ConvertTo-Json -Depth 12 -Compress)
    Start-Sleep -Milliseconds 160
}
& $driver -Action Start -EvidenceFolder $folder -IsolatedIdentity -SkipBuild:$SkipBuild
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    while (-not (Test-Path (Join-Path $evidence 'window.json'))) {
        if ([DateTime]::UtcNow -gt $deadline) {throw 'WinUI fixture did not start.'}
        Start-Sleep -Milliseconds 200
    }
    Send-VolumeCommand @{action='preparations'}
    Send-VolumeCommand @{action='stockEditor'}
    Start-Sleep -Milliseconds 500
    Send-VolumeCommand @{action='formVolumeBottle'}
    Send-VolumeCommand @{action='size';width=1366;height=768}
    Send-VolumeCommand @{action='formPopup';field='SourceList'}
    Send-VolumeCommand @{action='formSourceSearch';text='95-53'}
    Start-Sleep -Milliseconds 500
    Send-VolumeCommand @{action='formSourceReport';name='volume-cas-found'}
    $found = Get-Content (Join-Path $evidence 'volume-cas-found.json') -Raw -Encoding utf8 | ConvertFrom-Json
    if (-not $found.listVisible -or $found.emptyVisible -or $found.options[0].CasNumber -ne '95-53-4') {throw 'The mL bottle is missing from the selector.'}
    & $driver -Action Capture -EvidenceFolder $folder -Name 'volume-cas-selector-1366' -IncludePopups
    Send-VolumeCommand @{action='stockSelect';index=0}
    Send-VolumeCommand @{action='formClosePopup'}
    Send-VolumeCommand @{action='stockText';field='ConcentrationBox';text='1000'}
    Send-VolumeCommand @{action='stockText';field='FinalQuantityBox';text='25'}
    Send-VolumeCommand @{action='formWeightUnit';text='g'}
    Send-VolumeCommand @{action='stockText';field='ActualQuantityBox';text='0.0248'}
    Send-VolumeCommand @{action='stockMixture';rows=@(@{id=3;percent='100'})}
    Send-VolumeCommand @{action='stockDate';field='ExpirationDatePicker';text='2027-12-31T00:00:00-06:00'}
    Send-VolumeCommand @{action='formReport';name='volume-required'}
    $missing = Get-Content (Join-Path $evidence 'volume-required.json') -Raw -Encoding utf8 | ConvertFrom-Json
    if ($missing.CanSave -or -not $missing.RequiresSourceVolume -or -not $missing.sourceVolume.visible) {throw 'A measured source volume is required before saving.'}
    Send-VolumeCommand @{action='stockText';field='SourceVolumeBox';text='0.025'}
    Send-VolumeCommand @{action='formReport';name='volume-ready-1366'}
    $ready = Get-Content (Join-Path $evidence 'volume-ready-1366.json') -Raw -Encoding utf8 | ConvertFrom-Json
    if (-not $ready.CanSave -or $ready.Calculation.RemainingQuantity -ne 0.975 -or $ready.Calculation.ActualConcentration -ne 984.9568 -or $ready.Calculation.SourceUnit -ne 'mg' -or $ready.Calculation.InventoryUnit -ne 'mL') {throw 'Mass, concentration and bottle volume must stay separate.'}
    & $driver -Action Capture -EvidenceFolder $folder -Name 'volume-ready-1366'
    Send-VolumeCommand @{action='formResultScroll';offset=1000}
    & $driver -Action Capture -EvidenceFolder $folder -Name 'volume-balance-1366'
    Send-VolumeCommand @{action='formResultScroll';offset=0}
    Send-VolumeCommand @{action='size';width=1920;height=1080}
    Send-VolumeCommand @{action='formReport';name='volume-ready-1920'}
    & $driver -Action Capture -EvidenceFolder $folder -Name 'volume-ready-1920'
    Send-VolumeCommand @{action='stockSave'}
    Send-VolumeCommand @{action='stockReport'}
    $saved = Get-Content (Join-Path $evidence 'interaction.json') -Raw -Encoding utf8 | ConvertFrom-Json
    if ($saved.Created.Consumption.Quantity -ne 0.025 -or $saved.Created.Consumption.Unit -ne 'mL' -or $saved.AvailableQuantity -ne 0.975 -or $saved.Created.Preparation.ActualWeightUnit -ne 'mg') {throw 'The fixture must debit mL and preserve the weighed mass.'}
    if ($saved.Message -or $saved.CanSave -or $saved.CreateCalls -ne 1) {throw 'A created Stock must not display missing-volume validation or allow duplicate creation.'}
    foreach ($width in @(1366,1920)) {
        $height = if ($width -eq 1366) {768} else {1080}
        Send-VolumeCommand @{action='size';width=$width;height=$height}
        Send-VolumeCommand @{action='formReport';name=('volume-success-' + $width)}
        $success = Get-Content (Join-Path $evidence ('volume-success-' + $width + '.json')) -Raw -Encoding utf8 | ConvertFrom-Json
        if (-not $success.success.visible -or $success.error.visible -or $success.SourceVolumeTaken -ne '0.025' -or $success.successWeight -notmatch '24.8 mg') {throw 'The confirmation must show the recorded weight and preserve the measured volume without an error.'}
        & $driver -Action Capture -EvidenceFolder $folder -Name ('volume-success-' + $width)
    }
    @{fixtureOnly=$true;passed=$true;scale=$ready.RasterizationScale;checks=@('mL bottle found by partial CAS','measured volume required','mass-based concentration','volume-based debit','created Stock has no false missing-volume validation','recorded mass shown','single creation and debit','1366x768 and 1920x1080')} |
        ConvertTo-Json -Depth 5 | Set-Content (Join-Path $evidence 'validation-result.json') -Encoding utf8
} finally {
    if (Test-Path (Join-Path $evidence 'window.json')) {
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        $fixtureState = Get-Content (Join-Path $evidence 'window.json') -Raw | ConvertFrom-Json
        $fixtureElement = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$fixtureState.hwnd)
        $fixtureProcess = Get-Process -Id $fixtureElement.Current.ProcessId
        if (-not $fixtureProcess.Path.StartsWith($evidence + '\', [StringComparison]::OrdinalIgnoreCase)) {throw 'Unexpected fixture process.'}
        $null = $fixtureProcess.CloseMainWindow()
    }
}
