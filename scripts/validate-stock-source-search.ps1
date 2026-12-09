param([switch]$SkipBuild, [switch]$ExpectHidden)
$ErrorActionPreference = 'Stop'
$driver = Join-Path $PSScriptRoot 'validate-standards-visual.ps1'
$folder = if ($ExpectHidden) {'stock-source-search-before'} else {'stock-source-search-after'}
$evidence = Join-Path $PSScriptRoot ('../artifacts/validation/' + $folder)
function Send-SourceCommand($data) {
    & $driver -Action Command -EvidenceFolder $folder -Command ($data | ConvertTo-Json -Depth 12 -Compress)
    Start-Sleep -Milliseconds 150
}
& $driver -Action Start -EvidenceFolder $folder -IsolatedIdentity -SkipBuild:$SkipBuild
$deadline = [DateTime]::UtcNow.AddSeconds(30)
while (-not (Test-Path (Join-Path $evidence 'window.json'))) {
    if ([DateTime]::UtcNow -gt $deadline) {throw 'WinUI fixture did not start.'}
    Start-Sleep -Milliseconds 200
}
Send-SourceCommand @{action='preparations'}
Send-SourceCommand @{action='stockEditor'}
Start-Sleep -Milliseconds 600
Send-SourceCommand @{action='formPagedSources'}
Send-SourceCommand @{action='size';width=1366;height=768}
Send-SourceCommand @{action='formPopup';field='SourceList'}
Send-SourceCommand @{action='formSourceReport';name='initial-page'}
$initial = Get-Content (Join-Path $evidence 'initial-page.json') -Raw -Encoding utf8 | ConvertFrom-Json
if ($initial.loaded -ne 25 -or $initial.SourceCount -ne 33 -or -not $initial.HasMoreSources) {throw 'The scenario must begin with a genuinely partial first page.'}
Send-SourceCommand @{action='formSourceSearch';text='95-53-4'}
Start-Sleep -Milliseconds 1100
Send-SourceCommand @{action='formSourceReport';name='remote-cas-result'}
$result = Get-Content (Join-Path $evidence 'remote-cas-result.json') -Raw -Encoding utf8 | ConvertFrom-Json
if ($result.loaded -ne 1 -or $result.SourceCount -ne 1 -or @($result.options).Count -ne 1 -or $result.options[0].CasNumber -ne '95-53-4') {throw 'The delayed server result was not loaded correctly.'}
if ($ExpectHidden) {
    if ($result.listVisible -or -not $result.emptyVisible) {throw 'The expected pre-fix visibility defect was not reproduced.'}
} else {
    if (-not $result.listVisible -or $result.emptyVisible) {throw 'The server returned the CAS but the dropdown still hides it.'}
}
& $driver -Action Capture -EvidenceFolder $folder -Name 'cas-95-53-4-1366' -IncludePopups
if (-not $ExpectHidden) {
    foreach ($cas in @('62-53-2','1146-65-2')) {
        Send-SourceCommand @{action='formSourceSearch';text=$cas}
        Start-Sleep -Milliseconds 1100
        Send-SourceCommand @{action='formSourceReport';name=('cas-'+$cas)}
        $found = Get-Content (Join-Path $evidence ('cas-'+$cas+'.json')) -Raw -Encoding utf8 | ConvertFrom-Json
        if (-not $found.listVisible -or $found.emptyVisible -or @($found.options).Count -ne 1 -or $found.options[0].CasNumber -ne $cas) {throw ('The CAS remains hidden: '+$cas)}
    }
    # Changing and clearing the query must preserve the same behavior for other standards.
    Send-SourceCommand @{action='formSourceSearch';text='TEST-30'}
    Start-Sleep -Milliseconds 1100
    Send-SourceCommand @{action='formSourceReport';name='another-standard'}
    $other = Get-Content (Join-Path $evidence 'another-standard.json') -Raw -Encoding utf8 | ConvertFrom-Json
    if (-not $other.listVisible -or $other.emptyVisible -or $other.options[0].Name -notlike '*30') {throw 'A different standard remains hidden.'}
    Send-SourceCommand @{action='formSourceSearch';text='95-53-4'}
    Start-Sleep -Milliseconds 1100
    Send-SourceCommand @{action='size';width=1920;height=1080}
    Send-SourceCommand @{action='formPopup';field='SourceList'}
    Send-SourceCommand @{action='formSourceSearch';text='95-53-4'}
    Start-Sleep -Milliseconds 1100
    Send-SourceCommand @{action='formSourceReport';name='cas-result-1920'}
    & $driver -Action Capture -EvidenceFolder $folder -Name 'cas-95-53-4-1920' -IncludePopups
    Send-SourceCommand @{action='stockClose'}
    Send-SourceCommand @{action='stockEditor'}
    Start-Sleep -Milliseconds 400
    Send-SourceCommand @{action='formVolumeSources'}
    Send-SourceCommand @{action='formReport';name='volume-and-archive-explanation'}
    $excluded = Get-Content (Join-Path $evidence 'volume-and-archive-explanation.json') -Raw -Encoding utf8 | ConvertFrom-Json
    if ($excluded.SourceSearchSummary -notmatch 'mL/L' -or $excluded.SourceSearchSummary -notmatch 'archivados' -or $excluded.saveEnabled) {throw 'The volume inventory exclusion is missing or incorrectly enables saving.'}
    & $driver -Action Capture -EvidenceFolder $folder -Name 'volume-and-archive-explanation'
}
@{fixtureOnly=$true;passed=$true;defectReproduced=[bool]$ExpectHidden;scale=$result.RasterizationScale;checks=@('33 distinct material identities','three CAS outside first 25 rows','delayed server search','actual dropdown visibility','volume and archive reasons')} |
    ConvertTo-Json -Depth 5 | Set-Content (Join-Path $evidence 'validation-result.json') -Encoding utf8
# Close only this fixture window, leaving the user's LIMS sessions alone.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$fixtureState = Get-Content (Join-Path $evidence 'window.json') -Raw | ConvertFrom-Json
$fixtureElement = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$fixtureState.hwnd)
$fixtureProcess = Get-Process -Id $fixtureElement.Current.ProcessId
if (-not $fixtureProcess.Path.StartsWith([IO.Path]::GetFullPath($evidence) + '\', [StringComparison]::OrdinalIgnoreCase)) {throw 'Unexpected fixture process.'}
$null = $fixtureProcess.CloseMainWindow()
Write-Output 'Stock source-search visual check completed (fixture only).'
