param(
    [Parameter(Mandatory=$true)][string]$ApiDirectory,
    [string]$ReportRoot='\\DESKTOP-HHFK993\LIMS_Shared\Formatos\Reportes'
)
$ErrorActionPreference='Stop'
$apiPath=(Resolve-Path -LiteralPath $ApiDirectory).ProviderPath
if(-not (Test-Path -LiteralPath (Join-Path $apiPath 'Lims.Api.dll') -PathType Leaf)){throw 'Indique la carpeta publicada de Lims.Api que utiliza IIS.'}
if(-not [IO.Path]::IsPathRooted($ReportRoot) -or $ReportRoot -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+)'){throw 'ReportRoot debe ser una ruta absoluta o UNC.'}
$settingsPath=Join-Path $apiPath 'appsettings.Production.json'
$settings=if(Test-Path -LiteralPath $settingsPath){Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json}else{[pscustomobject]@{}}
if($settings -isnot [pscustomobject]){throw 'La configuración debe contener un objeto JSON.'}
if($null -eq $settings.Physical){$settings | Add-Member -NotePropertyName Physical -NotePropertyValue ([pscustomobject]@{}) -Force}
$settings.Physical | Add-Member -NotePropertyName ReportRoot -NotePropertyValue $ReportRoot -Force
$json=$settings | ConvertTo-Json -Depth 64
if(Test-Path -LiteralPath $settingsPath){Copy-Item -LiteralPath $settingsPath -Destination ($settingsPath+'.before-physical-'+[Guid]::NewGuid().ToString('N')+'.bak')}
$temporary=Join-Path $apiPath ('physical-settings-'+[Guid]::NewGuid().ToString('N')+'.tmp')
try{[IO.File]::WriteAllText($temporary,$json,[Text.UTF8Encoding]::new($false));Move-Item -LiteralPath $temporary -Destination $settingsPath -Force}
finally{if(Test-Path -LiteralPath $temporary){Remove-Item -LiteralPath $temporary -Force}}
Write-Output "Configuración guardada: $settingsPath"
Write-Output "Reportes: $ReportRoot\JOB\Método"
Write-Output 'Recicle el Application Pool de la API. Su identidad necesita permisos de lectura y escritura tanto en el recurso compartido como en NTFS. Este script no modifica permisos ni comprueba escritura con la identidad de IIS.'
