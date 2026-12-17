param([string]$BundlePath='C:\Users\danny.jimenez\Downloads\ENTREGA_CODEX_MOTOR_INVERSO_BIBLIOTECA_LIMS.zip',[switch]$IncludePlanningRegression)
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runtime=Get-Content -LiteralPath (Join-Path $workspace 'artifacts/planificacion-dev/runtime.json') -Raw | ConvertFrom-Json
if($runtime.Host -ne '127.0.0.1' -or $runtime.Port -ne 55441){throw 'Solo clúster PostgreSQL local autorizado.'}
if(-not(Test-Path -LiteralPath $BundlePath)){throw 'Falta el paquete de evidencia indicado.'}
$oldConnection=$env:LIMS_PLANNING_TEST_CONNECTION
$oldBundle=$env:LIMS_BIBLIOTECA_BUNDLE
try{
    $env:LIMS_PLANNING_TEST_CONNECTION="Host=127.0.0.1;Port=55441;Database=lims_planning_dev;Username=$($runtime.Username);Password=$($runtime.Password)"
    $env:LIMS_BIBLIOTECA_BUNDLE=[IO.Path]::GetFullPath($BundlePath)
    $result=Join-Path $workspace 'artifacts/validation/biblioteca'
    dotnet test (Join-Path $workspace 'Tests/Backend/Lims.Application.Tests/Lims.Application.Tests.csproj') --no-restore -m:1 -v:q --logger 'trx;LogFileName=application-final.trx' --results-directory $result
    if($LASTEXITCODE -ne 0){throw 'Falló la regresión de aplicación.'}
    $filter=if($IncludePlanningRegression){'FullyQualifiedName~PlanningPostgresTests'}else{'FullyQualifiedName~Biblioteca'}
    $postgresLog=if($IncludePlanningRegression){'trx;LogFileName=planning-regression-final.trx'}else{'trx;LogFileName=biblioteca-postgres-final.trx'}
    dotnet test (Join-Path $workspace 'Tests/Backend/Lims.Infrastructure.Tests/Lims.Infrastructure.Tests.csproj') --no-restore --filter $filter -m:1 -v:q --logger $postgresLog --results-directory $result
    if($LASTEXITCODE -ne 0){throw 'Fallaron las pruebas PostgreSQL.'}
    dotnet test (Join-Path $workspace 'Tests/Backend/Lims.Api.Tests/Lims.Api.Tests.csproj') --no-restore --filter 'FullyQualifiedName~BibliotecaNormalXlsxApi|DisplayName~biblioteca' -m:1 -v:q --logger 'trx;LogFileName=biblioteca-api-focused-final.trx' --results-directory $result
    if($LASTEXITCODE -ne 0){throw 'Fallaron las pruebas de API/permisos.'}
}finally{
    $env:LIMS_PLANNING_TEST_CONNECTION=$oldConnection
    $env:LIMS_BIBLIOTECA_BUNDLE=$oldBundle
}
