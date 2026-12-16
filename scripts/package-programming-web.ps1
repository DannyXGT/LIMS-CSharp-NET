param([string]$ApiOrigin)
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
& (Join-Path $PSScriptRoot 'sync-programming-theme.ps1') -Check
if($ApiOrigin){
  $parsed=$null
  if(-not [Uri]::TryCreate($ApiOrigin,[UriKind]::Absolute,[ref]$parsed) -or $parsed.Scheme -ne 'https' -or $parsed.AbsolutePath -ne '/' -or $parsed.UserInfo -or $parsed.Query -or $parsed.Fragment){throw 'Para Netlify indique la direccion HTTPS real de la API. Sin -ApiOrigin se prepara el portal para el mismo servidor del LIMS.'}
  $ApiOrigin=$parsed.GetLeftPart([UriPartial]::Authority)
}
$output=Join-Path $workspace 'artifacts/daily-programming'
$stage=Join-Path $output ('package-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$source=Join-Path $workspace 'Frontend/Lims.Programming.Web'
$files=@('index.html','config.js','favicon.svg','login-laboratory.png','lims-theme.css','styles.css','icons.js','api.js','access.js','app.js','views.js','motion.js','sw.js','_headers')
foreach($file in $files){Copy-Item -LiteralPath (Join-Path $source $file) -Destination (Join-Path $stage $file)}
if($ApiOrigin){
  $config=@{apiBaseUrl=$ApiOrigin;requestTimeoutMs=25000}|ConvertTo-Json -Compress
  [IO.File]::WriteAllText((Join-Path $stage 'config.js'),('window.LIMS_PROGRAMMING_CONFIG=Object.freeze('+$config+');'),[Text.UTF8Encoding]::new($false))
  $headers=Get-Content -LiteralPath (Join-Path $stage '_headers') -Raw
  $headers=$headers.Replace("connect-src 'self' https: http://127.0.0.1:* http://localhost:*",("connect-src 'self' "+$ApiOrigin))
  [IO.File]::WriteAllText((Join-Path $stage '_headers'),$headers,[Text.UTF8Encoding]::new($false))
}
$name=if($ApiOrigin){'Programacion-Fisica-Netlify.zip'}else{'Programacion-Fisica-Web.zip'}
$zip=Join-Path $output $name
Compress-Archive -LiteralPath @($files|ForEach-Object {Join-Path $stage $_}) -DestinationPath $zip -Force
Write-Output ('Paquete: '+$zip)
if($ApiOrigin){Write-Output ('API: '+$ApiOrigin);Write-Output 'Para Netlify, configurar ProgrammingWeb:AllowedOrigins en la API.'}
else {Write-Output 'Portal real para el mismo servidor del LIMS. El flujo habitual push.cmd/actualizar ya lo incluye en la publicacion de la API.'}
