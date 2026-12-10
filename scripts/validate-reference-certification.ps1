param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$driver = Join-Path $PSScriptRoot 'validate-standards-visual.ps1'
$folder = 'reference-certification-ui'
$evidence = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ('../artifacts/validation/' + $folder)))
function Send-CertificationCommand($data) {
    & $driver -Action Command -EvidenceFolder $folder -Command ($data | ConvertTo-Json -Depth 8 -Compress)
    Start-Sleep -Milliseconds 180
}
& $driver -Action Start -EvidenceFolder $folder -IsolatedIdentity -SkipBuild:$SkipBuild
try {
    $deadline = [datetime]::UtcNow.AddSeconds(30)
    while (-not (Test-Path (Join-Path $evidence 'window.json'))) {
        if ([datetime]::UtcNow -gt $deadline) {throw 'Certification fixture did not start.'}
        Start-Sleep -Milliseconds 200
    }
    Send-CertificationCommand @{action='standardEntryCatalogs'}
    Send-CertificationCommand @{action='editor'}
    Send-CertificationCommand @{action='popup';field='StorageLocationBox';open=$true}
    & $driver -Action Click -EvidenceFolder $folder -Name 'Laboratorio de prueba'
    Send-CertificationCommand @{action='popup';field='StorageLocationBox';open=$false}
    foreach ($field in @{
        NameBox='CRM certificación'; LotBox='LOTE-PRUEBA'; BrandBox='Marca independiente'; PresentationBox='25'; StorageTemperatureBox='20';
        ManufacturerBox='Fabricante Álvarez'; CertifyingBodyBox='Instituto de Certificación'; AccreditationNumberBox='LAB-17034/2026-ñ'
    }.GetEnumerator()) { Send-CertificationCommand @{action='text';field=$field.Key;text=$field.Value} }
    foreach ($stage in @('create','reopened')) {
        if ($stage -eq 'reopened') { Send-CertificationCommand @{action='certificationRoundTrip'} }
        foreach ($width in @(1366,1920)) {
            $height = if ($width -eq 1366) {768} else {1080}
            Send-CertificationCommand @{action='size';width=$width;height=$height}
            Send-CertificationCommand @{action='editorScroll';offset=2000}
            $name = $stage + '-' + $width
            Send-CertificationCommand @{action='certificationReport';name=$name}
            $report = Get-Content (Join-Path $evidence ($name + '.json')) -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($request in @($report.create,$report.update)) {
                if ($request.MethodId -le 0 -or $request.UnitId -le 0 -or $request.LocationId -le 0) {throw 'The standards catalogs are not loaded.'}
                if ($request.Manufacturer -ne 'Fabricante Álvarez' -or $request.CertifyingBody -ne 'Instituto de Certificación' -or $request.AccreditationNumber -ne 'LAB-17034/2026-ñ') {throw 'Certification fields were lost in create, reload or update.'}
            }
            foreach ($field in $report.fields) {
                if ($field.bounds.y -lt $report.viewport.y -or ($field.bounds.y + $field.bounds.height) -gt ($report.viewport.y + $report.viewport.height + 1)) {throw 'A certification field is outside the editor viewport.'}
                if (($field.bounds.y + $field.bounds.height) -gt $report.save.y) {throw 'A certification field overlaps the save bar.'}
            }
            & $driver -Action Capture -EvidenceFolder $folder -Name $name
        }
    }
    @{fixtureOnly=$true;passed=$true;scale=$report.RasterizationScale;checks=@('three new native fields','create request','reopen stored fixture','update request','Unicode text','1366x768 and 1920x1080')} |
        ConvertTo-Json -Depth 4 | Set-Content (Join-Path $evidence 'result.json') -Encoding UTF8
    Write-Output 'Certification editor checks passed (fixture only).'
} finally {
    if (Test-Path (Join-Path $evidence 'window.json')) {
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        $window = Get-Content (Join-Path $evidence 'window.json') -Raw | ConvertFrom-Json
        $element = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$window.hwnd)
        $process = Get-Process -Id $element.Current.ProcessId
        if (-not $process.Path.StartsWith($evidence + '\', [StringComparison]::OrdinalIgnoreCase)) {throw 'Unexpected fixture process.'}
        $null = $process.CloseMainWindow()
    }
}
