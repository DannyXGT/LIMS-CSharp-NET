param([string]$ApiOrigin,[switch]$PreviewOnly)
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
& (Join-Path $PSScriptRoot 'sync-programming-theme.ps1') -Check
if(-not $PreviewOnly){
  $parsed=$null
  if(-not [Uri]::TryCreate($ApiOrigin,[UriKind]::Absolute,[ref]$parsed) -or $parsed.Scheme -ne 'https' -or $parsed.AbsolutePath -ne '/' -or $parsed.UserInfo -or $parsed.Query -or $parsed.Fragment){throw 'Indique -ApiOrigin https://servidor-api o use -PreviewOnly para una revision sin conexion.'}
  $ApiOrigin=$parsed.GetLeftPart([UriPartial]::Authority)
}
$output=Join-Path $workspace 'artifacts/daily-programming'
$stage=Join-Path $output ('package-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$source=Join-Path $workspace 'Frontend/Lims.Programming.Web'
$files=@('index.html','config.js','favicon.svg','lims-theme.css','styles.css','icons.js','api.js','app.js','views.js','motion.js','demo.js','sw.js','_headers')
foreach($file in $files){Copy-Item -LiteralPath (Join-Path $source $file) -Destination (Join-Path $stage $file)}
if(-not $PreviewOnly){
  $config=@{apiBaseUrl=$ApiOrigin;requestTimeoutMs=25000}|ConvertTo-Json -Compress
  [IO.File]::WriteAllText((Join-Path $stage 'config.js'),('window.LIMS_PROGRAMMING_CONFIG=Object.freeze('+$config+');'),[Text.UTF8Encoding]::new($false))
  $headers=Get-Content -LiteralPath (Join-Path $stage '_headers') -Raw
  $headers=$headers.Replace("connect-src 'self' https: http://127.0.0.1:* http://localhost:*",("connect-src 'self' "+$ApiOrigin))
  [IO.File]::WriteAllText((Join-Path $stage '_headers'),$headers,[Text.UTF8Encoding]::new($false))
}
$name=if($PreviewOnly){'Programacion-Fisica-Revision.zip'}else{'Programacion-Fisica-Netlify.zip'}
$zip=Join-Path $output $name
Compress-Archive -LiteralPath @($files|ForEach-Object {Join-Path $stage $_}) -DestinationPath $zip -Force
Write-Output ('Paquete: '+$zip)
if($PreviewOnly){Write-Output 'REVISION: datos ficticios con ?demo=1. No configurar este paquete como reemplazo operativo del sitio.'}
else {Write-Output ('API: '+$ApiOrigin);Write-Output 'Antes de publicar: instalar el SQL en Planning, dar permisos y configurar ProgrammingWeb:AllowedOrigins en la API.'}
