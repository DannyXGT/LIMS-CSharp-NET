$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$url='http://127.0.0.1:4173/'
$ready=$false
try { $response=Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 2; $ready=$response.Content -match 'Programaci.n f.sica.+LIMS' } catch { }
if(-not $ready){
  $node=(Get-Command node.exe -ErrorAction Stop).Source
  $output=Join-Path $workspace 'artifacts/daily-programming'
  New-Item -ItemType Directory -Force -Path $output | Out-Null
  Start-Process -FilePath $node -ArgumentList @(('"'+(Join-Path $PSScriptRoot 'preview-programming-web.mjs')+'"')) -WorkingDirectory $workspace -WindowStyle Hidden -RedirectStandardOutput (Join-Path $output 'preview.log') -RedirectStandardError (Join-Path $output 'preview-error.log') | Out-Null
  for($attempt=0;$attempt -lt 30;$attempt++){
    Start-Sleep -Milliseconds 200
    try { $response=Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 1; if($response.StatusCode -eq 200){$ready=$true;break} } catch { }
  }
}
if(-not $ready){throw 'No se pudo abrir la vista local. Revise artifacts/daily-programming/preview-error.log.'}
Start-Process ($url+'?demo=1')
