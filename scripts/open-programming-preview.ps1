param([string]$ApiOrigin, [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $ApiOrigin) { $ApiOrigin = [Environment]::GetEnvironmentVariable('Desktop__ApiBaseUrl') }
if (-not $ApiOrigin) {
    $settingsPath = Join-Path $workspace 'Frontend/Lims.Desktop/appsettings.json'
    $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
    $ApiOrigin = $settings.Desktop.ApiBaseUrl
}
$address = $null
if (-not [Uri]::TryCreate($ApiOrigin, [UriKind]::Absolute, [ref]$address) -or
    $address.UserInfo -or $address.AbsolutePath -ne '/' -or $address.Query -or $address.Fragment -or
    ($address.Scheme -ne 'https' -and $address.AbsoluteUri -ne 'http://10.226.248.191:8080/')) {
    throw 'Utilice la direccion HTTPS del LIMS o su servidor interno autorizado http://10.226.248.191:8080/.'
}
$portal = [Uri]::new($address, '/programacion/index.html').AbsoluteUri
Write-Output ('Programacion real del LIMS: ' + $portal)
if (-not $CheckOnly) { Start-Process $portal }
