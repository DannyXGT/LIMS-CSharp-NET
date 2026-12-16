param([string]$PostgresBin = 'C:\Program Files\PostgreSQL\18\bin')
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$evidence = Join-Path $workspace 'artifacts\validation\users'
$cluster = [IO.Path]::GetFullPath((Join-Path $workspace 'artifacts\validation\stock-postgres\data'))
if (-not $cluster.StartsWith($workspace + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'El cluster debe estar dentro del proyecto.' }
New-Item -ItemType Directory -Path $evidence -Force | Out-Null
if (-not (Test-Path -LiteralPath (Join-Path $cluster 'PG_VERSION'))) {
    & (Join-Path $PostgresBin 'initdb.exe') -D $cluster -U stock_test --auth=trust --encoding=UTF8 --locale=C
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo inicializar PostgreSQL aislado.' }
}
& (Join-Path $PostgresBin 'pg_ctl.exe') -D $cluster status
$started = $LASTEXITCODE -ne 0
$previousConnection = $env:LIMS_STOCK_TEST_CONNECTION
try {
    if ($started) {
        if (Get-NetTCPConnection -LocalPort 55439 -State Listen -ErrorAction SilentlyContinue) { throw 'El puerto de pruebas está ocupado.' }
        Start-Process -FilePath (Join-Path $PostgresBin 'postgres.exe') -ArgumentList @('-D', ('"' + $cluster + '"'), '-h', '127.0.0.1', '-p', '55439') -WindowStyle Hidden -RedirectStandardOutput (Join-Path $evidence 'server.out.log') -RedirectStandardError (Join-Path $evidence 'server.err.log')
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        do {
            & (Join-Path $PostgresBin 'pg_isready.exe') -h 127.0.0.1 -p 55439 -U stock_test -q
            if ($LASTEXITCODE -eq 0) { break }
            Start-Sleep -Milliseconds 100
        } while ([DateTime]::UtcNow -lt $deadline)
        if ($LASTEXITCODE -ne 0) { throw 'No inició PostgreSQL aislado.' }
    }
    $exists = & (Join-Path $PostgresBin 'psql.exe') -h 127.0.0.1 -p 55439 -U stock_test -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = 'lims_stock_test'"
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo consultar la base aislada.' }
    if ($exists -ne '1') { & (Join-Path $PostgresBin 'createdb.exe') -h 127.0.0.1 -p 55439 -U stock_test lims_stock_test }
    $env:LIMS_STOCK_TEST_CONNECTION = 'Host=127.0.0.1;Port=55439;Database=lims_stock_test;Username=stock_test;Pooling=false'
    foreach ($project in @('Tests\Backend\Lims.Infrastructure.Tests\Lims.Infrastructure.Tests.csproj', 'Tests\Backend\Lims.Api.Tests\Lims.Api.Tests.csproj', 'Tests\Frontend\Lims.Desktop.Tests\Lims.Desktop.Tests.csproj')) {
        dotnet test (Join-Path $workspace $project) --no-restore -m:1 -p:Platform=x64 --filter 'FullyQualifiedName~UserAdministration' --logger 'trx;LogFilePrefix=users' --results-directory (Join-Path $evidence 'results') --verbosity quiet
        if ($LASTEXITCODE -ne 0) { throw ('Fallaron las pruebas: ' + $project) }
    }
} finally {
    $env:LIMS_STOCK_TEST_CONNECTION = $previousConnection
    if ($started) { & (Join-Path $PostgresBin 'pg_ctl.exe') -D $cluster -m fast -w stop }
}
