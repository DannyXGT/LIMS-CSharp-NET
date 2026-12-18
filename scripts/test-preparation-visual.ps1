param([string]$EvidenceFolder = 'preparation-management-ui')
$ErrorActionPreference = 'Stop'
# Commands configure only the in-process fixture; no desktop input or production API is used.
& (Join-Path $PSScriptRoot 'validate-standards-visual.ps1') -Action Command -EvidenceFolder $EvidenceFolder -Command (@{ action='group'; kind='Curva' } | ConvertTo-Json -Compress)
& (Join-Path $PSScriptRoot 'validate-standards-visual.ps1') -Action Command -EvidenceFolder $EvidenceFolder -Command (@{ action='groupEditor'; kind='Curva' } | ConvertTo-Json -Compress)
& (Join-Path $PSScriptRoot 'validate-standards-visual.ps1') -Action Command -EvidenceFolder $EvidenceFolder -Command (@{ action='groupScenario'; kind='Curva'; code='CURVA-VISUAL'; volumes=@(0.1); finalVolumes=@(5); standardVolume=0.25; solvent=4 } | ConvertTo-Json -Compress)
& (Join-Path $PSScriptRoot 'validate-standards-visual.ps1') -Action Command -EvidenceFolder $EvidenceFolder -Command (@{ action='preparationRender'; kind='Curva' } | ConvertTo-Json -Compress)
