param(
    [Parameter(Mandatory=$true)][string]$ApiDirectory,
    [string]$Reference = '13901f5624fb4657b2aaf7ed0dbd8ac6',
    [string]$OutputDirectory
)
# Read-only diagnosis of the deployed API. Does not run SQL, change IIS,
# enable logging, restart processes or read appsettings/credentials.
$ErrorActionPreference = 'Stop'
if ($Reference -notmatch '^[a-zA-Z0-9_-]{1,128}$') { throw 'Invalid support reference.' }
$stockApiRoot = (Get-Item -LiteralPath $ApiDirectory -ErrorAction Stop).FullName
if (-not (Test-Path -LiteralPath (Join-Path $stockApiRoot 'Lims.Api.dll'))) { throw 'Select the IIS API folder containing Lims.Api.dll.' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path ([IO.Path]::GetTempPath()) ('LIMS-Stock-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')) }
$null = New-Item -ItemType Directory -Path $OutputDirectory -Force
$stockReportPath = Join-Path (Get-Item -LiteralPath $OutputDirectory).FullName 'diagnostico-stock.txt'
$stockReport = [Collections.Generic.List[string]]::new()
function Add-StockReport([string]$Text) { $stockReport.Add($Text) }
function Hide-StockSecrets([string]$Text) {
    $stockSafe = [regex]::Replace($Text, '(?i)((?:["'']?(?:password|pwd|signingkey|clientsecret|client_secret|access_token|refresh_token|connectionstring)["'']?)\s*[=:]\s*)(?:"[^"]*"|''[^'']*''|[^;\s,}]+)', '$1[REDACTADO]')
    $stockSafe = [regex]::Replace($stockSafe, '(?i)(Bearer\s+)[a-zA-Z0-9._~+/=-]+', '$1[REDACTADO]')
    $stockSafe = [regex]::Replace($stockSafe, '\beyJ[a-zA-Z0-9_-]+\.[a-zA-Z0-9_-]+\.[a-zA-Z0-9_-]+\b', '[TOKEN REDACTADO]')
    return $stockSafe
}
Add-StockReport ('UTC: ' + [DateTime]::UtcNow.ToString('o'))
Add-StockReport ('Referencia: ' + $Reference)
Add-StockReport ('Carpeta API: ' + $stockApiRoot)
Add-StockReport 'Solo lectura del servicio. Este informe no confirma la causa sin una excepcion correlacionada.'
Add-StockReport ''
Add-StockReport 'BINARIOS EN DISCO (no prueba que el proceso los haya recargado):'
foreach ($stockAssemblyName in @('Lims.Api.dll','Lims.Application.dll','Lims.Domain.dll','Lims.Infrastructure.dll','Lims.Contracts.dll')) {
    $stockAssemblyPath = Join-Path $stockApiRoot $stockAssemblyName
    if (Test-Path -LiteralPath $stockAssemblyPath) {
        $stockAssembly = Get-Item -LiteralPath $stockAssemblyPath
        Add-StockReport ($stockAssemblyName + ' | version=' + $stockAssembly.VersionInfo.FileVersion + ' | UTC=' + $stockAssembly.LastWriteTimeUtc.ToString('o') + ' | SHA256=' + (Get-FileHash -LiteralPath $stockAssemblyPath -Algorithm SHA256).Hash)
    } else { Add-StockReport ($stockAssemblyName + ' | AUSENTE') }
}
Add-StockReport ''
$stockLogPrefix = Join-Path $stockApiRoot 'logs/stdout'
$stockWebConfigPath = Join-Path $stockApiRoot 'web.config'
if (Test-Path -LiteralPath $stockWebConfigPath) {
    $stockWebConfig = [xml][IO.File]::ReadAllText($stockWebConfigPath)
    $stockAspNet = $stockWebConfig.SelectSingleNode('//aspNetCore')
    if ($stockAspNet) {
        Add-StockReport ('IIS stdoutLogEnabled=' + $stockAspNet.GetAttribute('stdoutLogEnabled'))
        $stockConfiguredLog = $stockAspNet.GetAttribute('stdoutLogFile')
        if ($stockConfiguredLog) {
            $stockConfiguredLog = [Environment]::ExpandEnvironmentVariables($stockConfiguredLog)
            $stockLogPrefix = if ([IO.Path]::IsPathRooted($stockConfiguredLog)) { $stockConfiguredLog } else { Join-Path $stockApiRoot $stockConfiguredLog }
        }
    }
} else { Add-StockReport 'web.config no encontrado; confirmar si este servicio usa IIS.' }
$stockLogDirectory = Split-Path -Parent $stockLogPrefix
$stockLogPattern = (Split-Path -Leaf $stockLogPrefix) + '*.log'
Add-StockReport ('Carpeta logs: ' + $stockLogDirectory)
Add-StockReport ''
$stockMatched = $false
if (Test-Path -LiteralPath $stockLogDirectory) {
    $stockLogFiles = @(Get-ChildItem -LiteralPath $stockLogDirectory -Filter $stockLogPattern -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 20)
    foreach ($stockLogFile in $stockLogFiles) {
        foreach ($stockMatch in @(Select-String -LiteralPath $stockLogFile.FullName -Pattern $Reference -SimpleMatch -Context 5,40)) {
            $stockMatched = $true
            Add-StockReport ('ARCHIVO: ' + $stockLogFile.Name + ' | linea=' + $stockMatch.LineNumber)
            foreach ($stockContextLine in @($stockMatch.Context.PreContext) + @($stockMatch.Line) + @($stockMatch.Context.PostContext)) {
                Add-StockReport (Hide-StockSecrets $stockContextLine)
            }
            Add-StockReport ''
        }
    }
}
if (-not $stockMatched) {
    Add-StockReport 'No se encontro la referencia en los 20 stdout mas recientes.'
    Add-StockReport 'En IIS, seleccione el sitio de la API > Explorar y confirme esta carpeta.'
    Add-StockReport 'Si stdout estaba deshabilitado, habilitelo temporalmente con permiso de escritura para el App Pool, capture una reproduccion y vuelva a deshabilitarlo.'
    Add-StockReport 'La reproduccion genera otra referencia: vuelva a ejecutar este script con -Reference NUEVA_REFERENCIA.'
}
[IO.File]::WriteAllLines($stockReportPath, $stockReport, [Text.UTF8Encoding]::new($false))
Write-Output $stockReportPath
