param([Parameter(Mandatory=$true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$release=Join-Path $workspace ('artifacts/releases/Biblioteca-'+$Version)
$stage=Join-Path $release 'api-build'
$archive=Join-Path $release ('Lims.Api-Biblioteca-'+$Version+'.zip')
if(Test-Path -LiteralPath $archive){throw 'El paquete ya existe; no se sobrescribe.'}
New-Item -ItemType Directory -Path $stage -Force | Out-Null
& dotnet publish (Join-Path $workspace 'Backend/Lims.Api/Lims.Api.csproj') -c Release -r win-x64 --self-contained false --no-restore -m:1 "-p:Version=$Version" "-p:FileVersion=$Version.0" -o $stage
if($LASTEXITCODE -ne 0){throw 'No se pudo publicar la API local.'}
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::Open($archive,[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($file in Get-ChildItem -LiteralPath $stage -Recurse -File){
        $relative=$file.FullName.Substring($stage.Length+1).Replace('\','/')
        # The server keeps its effective connection, JWT keys and IIS settings.
        if($relative -match '^appsettings[^/]*\.json$' -or $relative -eq 'web.config'){continue}
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$relative,[IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}finally{$zip.Dispose()}
$manifest=[pscustomobject]@{Version=$Version;Api=$archive;SHA256=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash;ApiFileVersion=(Get-Item -LiteralPath (Join-Path $stage 'Lims.Api.dll')).VersionInfo.FileVersion;PreservesServerConfiguration=$true;RequiresNewSql=$false;Scope='Paquete local. Sin despliegue ni acceso a produccion.'}
$manifest|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $release 'api-manifest.json') -Encoding UTF8
$manifest
