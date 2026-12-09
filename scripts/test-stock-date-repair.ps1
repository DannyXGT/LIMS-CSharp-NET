param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$evidence = Join-Path $workspace 'artifacts/validation/stock-date-repair'
$cluster = [IO.Path]::GetFullPath((Join-Path $workspace 'artifacts/validation/stock-postgres/data'))
$postgres = 'C:/Program Files/PostgreSQL/18/bin'
if (-not $cluster.StartsWith($workspace + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {throw 'Unexpected test cluster.'}
New-Item -ItemType Directory -Path $evidence -Force | Out-Null
if (-not (Test-Path -LiteralPath (Join-Path $cluster 'PG_VERSION'))) {throw 'Provision the isolated Stock test cluster with scripts/test-stock.ps1 first.'}
& (Join-Path $postgres 'pg_ctl.exe') -D $cluster status
$started = $LASTEXITCODE -ne 0
if ($started) {
    & (Join-Path $postgres 'pg_ctl.exe') -D $cluster -o '-h 127.0.0.1 -p 55439' -l (Join-Path $evidence 'postgres.log') -w start
    if ($LASTEXITCODE) {throw 'Cannot start the isolated Stock test cluster.'}
}
$oldStockTestConnection = $env:LIMS_STOCK_TEST_CONNECTION
try {
    $env:LIMS_STOCK_TEST_CONNECTION = 'Host=127.0.0.1;Port=55439;Database=lims_stock_test;Username=stock_test;Pooling=false'
    $arguments = @('test',(Join-Path $workspace 'Tests/Backend/Lims.Infrastructure.Tests/Lims.Infrastructure.Tests.csproj'),
        '--no-restore','-m:1','-p:UseSharedCompilation=false','--filter',
        'FullyQualifiedName~PreparationDatePolicyPostgresTests|FullyQualifiedName~StockPostgresTests.HistoricalDateMigrationAllowsScreenshotFutureAndReversedStockDatesWithoutLosingAudit',
        '--logger','trx;LogFileName=stock-date-repair.trx','--results-directory',$evidence,'--verbosity','minimal')
    if ($SkipBuild) {$arguments += '--no-build'}
    & dotnet @arguments
    if ($LASTEXITCODE) {throw 'Stock date-repair regression failed.'}
} finally {
    $env:LIMS_STOCK_TEST_CONNECTION = $oldStockTestConnection
    if ($started) {& (Join-Path $postgres 'pg_ctl.exe') -D $cluster -m fast -w stop}
}
