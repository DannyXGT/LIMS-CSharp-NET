param([string]$BundlePath='C:\Users\danny.jimenez\Downloads\ENTREGA_CODEX_MOTOR_INVERSO_BIBLIOTECA_LIMS.zip')
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runtime=Get-Content -LiteralPath (Join-Path $workspace 'artifacts/planificacion-dev/runtime.json') -Raw | ConvertFrom-Json
if($runtime.Host -ne '127.0.0.1' -or $runtime.Port -ne 55441){throw 'Se rechaza un servidor distinto del clúster local autorizado.'}
$previous=$env:LIMS_BIBLIOTECA_DEV_CONNECTION
try{
    $env:LIMS_BIBLIOTECA_DEV_CONNECTION="Host=127.0.0.1;Port=55441;Database=lims_biblioteca_dev;Username=$($runtime.Username);Password=$($runtime.Password)"
    $project=Join-Path $workspace 'Tools/Lims.Biblioteca.Dev/Lims.Biblioteca.Dev.csproj'
    dotnet build $project --no-restore -m:1 -v:q
    if($LASTEXITCODE -ne 0){throw 'No se pudo compilar la herramienta de desarrollo. Restaure sus dependencias primero.'}
    dotnet run --no-build --project $project -- init $BundlePath
    if($LASTEXITCODE -ne 0){throw 'No se pudo preparar Biblioteca en la base sintética.'}
    dotnet run --no-build --project $project -- demo (Join-Path $workspace 'artifacts/validation/biblioteca/development-demo.json')
    if($LASTEXITCODE -ne 0){throw 'Falló la demostración por el importador normal.'}
}finally{$env:LIMS_BIBLIOTECA_DEV_CONNECTION=$previous}
