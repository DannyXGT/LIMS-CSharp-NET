param([string]$PostgresBin = 'C:\Program Files\PostgreSQL\18\bin', [switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$evidence = Join-Path $workspace 'artifacts\validation\chemical-supplies'
$cluster = [IO.Path]::GetFullPath((Join-Path $workspace 'artifacts\validation\stock-postgres\data'))
if (-not $cluster.StartsWith($workspace + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'The isolated cluster must stay inside the workspace.' }
New-Item -ItemType Directory -Path $evidence -Force | Out-Null
if (-not (Test-Path -LiteralPath (Join-Path $cluster 'PG_VERSION'))) {
    & (Join-Path $PostgresBin 'initdb.exe') -D $cluster -U stock_test --auth=trust --encoding=UTF8 --locale=C
    if ($LASTEXITCODE -ne 0) { throw 'Cannot initialize isolated PostgreSQL.' }
}
& (Join-Path $PostgresBin 'pg_ctl.exe') -D $cluster status
$started = $LASTEXITCODE -ne 0
$previousConnection = $env:LIMS_STOCK_TEST_CONNECTION
try {
    if ($started) {
        if (Get-NetTCPConnection -LocalPort 55439 -State Listen -ErrorAction SilentlyContinue) { throw 'The isolated test port is occupied.' }
        Start-Process -FilePath (Join-Path $PostgresBin 'postgres.exe') -ArgumentList @('-D', ('"' + $cluster + '"'), '-h', '127.0.0.1', '-p', '55439') -WindowStyle Hidden -RedirectStandardOutput (Join-Path $evidence 'server.out.log') -RedirectStandardError (Join-Path $evidence 'server.err.log')
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        do {
            & (Join-Path $PostgresBin 'pg_isready.exe') -h 127.0.0.1 -p 55439 -U stock_test -q
            if ($LASTEXITCODE -eq 0) { break }
            Start-Sleep -Milliseconds 100
        } while ([DateTime]::UtcNow -lt $deadline)
        if ($LASTEXITCODE -ne 0) { throw 'Isolated PostgreSQL did not start.' }
    }
    $exists = & (Join-Path $PostgresBin 'psql.exe') -h 127.0.0.1 -p 55439 -U stock_test -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = 'lims_stock_test'"
    if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect isolated database.' }
    if ($exists -ne '1') {
        & (Join-Path $PostgresBin 'createdb.exe') -h 127.0.0.1 -p 55439 -U stock_test lims_stock_test
        if ($LASTEXITCODE -ne 0) { throw 'Cannot create isolated database.' }
    }
    $env:LIMS_STOCK_TEST_CONNECTION = 'Host=127.0.0.1;Port=55439;Database=lims_stock_test;Username=stock_test;Pooling=false'
    foreach ($project in @('Tests\Backend\Lims.Infrastructure.Tests\Lims.Infrastructure.Tests.csproj', 'Tests\Backend\Lims.Api.Tests\Lims.Api.Tests.csproj')) {
        $projectPath = Join-Path $workspace $project
        if (-not $SkipBuild) {
            dotnet restore $projectPath --ignore-failed-sources -p:NuGetAudit=false
            if ($LASTEXITCODE -ne 0) { throw 'Test restore failed.' }
            dotnet test $projectPath --no-restore -m:1 --filter 'FullyQualifiedName~ChemicalSupply' --logger 'trx;LogFilePrefix=chemical-supplies' --results-directory (Join-Path $evidence 'results')
        } else {
            dotnet test $projectPath --no-build --no-restore -m:1 --filter 'FullyQualifiedName~ChemicalSupply' --logger 'trx;LogFilePrefix=chemical-supplies' --results-directory (Join-Path $evidence 'results')
        }
        if ($LASTEXITCODE -ne 0) { throw 'Chemical supplies tests failed.' }
    }
} finally {
    $env:LIMS_STOCK_TEST_CONNECTION = $previousConnection
    if ($started) { & (Join-Path $PostgresBin 'pg_ctl.exe') -D $cluster -m fast -w stop }
}
