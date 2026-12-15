param([Parameter(Mandatory=$true)][string]$ApiOrigin,[string]$PortalOrigin='https://magenta-tarsier-d2b085.netlify.app')
$ErrorActionPreference='Stop'
$apiUri=$null
if(-not [Uri]::TryCreate($ApiOrigin,[UriKind]::Absolute,[ref]$apiUri) -or $apiUri.Scheme -ne 'https' -or $apiUri.UserInfo -or $apiUri.AbsolutePath -ne '/' -or $apiUri.Query -or $apiUri.Fragment){throw 'Indique el origen HTTPS real de la API, sin credenciales ni rutas adicionales.'}
$origin=$apiUri.GetLeftPart([UriPartial]::Authority)
$results=@()
foreach($path in @('/health/live','/programacion/index.html')){
  try { $response=Invoke-WebRequest -Uri ($origin+$path) -UseBasicParsing -TimeoutSec 15; $results += [pscustomobject]@{Operacion=$path;Estado=$response.StatusCode;Resultado='Disponible con TLS validado'} }
  catch { $results += [pscustomobject]@{Operacion=$path;Estado='FALLO';Resultado=$_.Exception.Message} }
}
$day=(Get-Date).ToString('yyyy-MM-dd')
$query=$origin+'/api/planning/daily?Day='+$day
try {
  $response=Invoke-WebRequest -Uri $query -Method Options -Headers @{Origin=$PortalOrigin;'Access-Control-Request-Method'='GET';'Access-Control-Request-Headers'='authorization'} -UseBasicParsing -TimeoutSec 15
  $allow=$response.Headers['Access-Control-Allow-Origin']
  $results += [pscustomobject]@{Operacion='CORS del portal';Estado=if($allow -eq $PortalOrigin){'OK'}else{'FALLO'};Resultado=if($allow){$allow}else{'La API no autoriza el origen del portal. Revise ProgrammingWeb:AllowedOrigins.'}}
} catch { $results += [pscustomobject]@{Operacion='CORS del portal';Estado='FALLO';Resultado=$_.Exception.Message} }
try {
  $response=Invoke-WebRequest -Uri $query -UseBasicParsing -TimeoutSec 15
  $results += [pscustomobject]@{Operacion='Sesion obligatoria';Estado='FALLO';Resultado='La consulta sin credenciales no fue rechazada. Revisar la API antes de habilitar el portal.'}
} catch {
  $status=if($_.Exception.Response){[int]$_.Exception.Response.StatusCode}else{0}
  $results += [pscustomobject]@{Operacion='Sesion obligatoria';Estado=if($status -eq 401){'OK'}else{'FALLO'};Resultado=if($status -eq 401){'API rechaza acceso anonimo (401)'}else{$_.Exception.Message}}
}
$results|Format-Table -AutoSize -Wrap
if($results|Where-Object Estado -eq 'FALLO'){throw 'El preflight encontro comprobaciones pendientes. No se modificaron datos ni configuracion.'}
