param([switch]$Check)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$themePath = Join-Path $workspace 'Frontend/Lims.DesignSystem/Themes/LimsTheme.xaml'
[xml]$theme = [IO.File]::ReadAllText($themePath)
$ns = [Xml.XmlNamespaceManager]::new($theme.NameTable)
$ns.AddNamespace('ui','http://schemas.microsoft.com/winfx/2006/xaml/presentation')
$ns.AddNamespace('x','http://schemas.microsoft.com/winfx/2006/xaml')
$lines = [Collections.Generic.List[string]]::new()
$lines.Add('/* Generated from Lims.DesignSystem/Themes/LimsTheme.xaml. Run scripts/sync-programming-theme.ps1. */')
foreach ($mode in @('Light','Dark')) {
  $selector = if ($mode -eq 'Light') { ':root' } else { ':root[data-theme="dark"]' }
  $lines.Add($selector + ' {')
  $dictionary = $theme.SelectSingleNode("//ui:ResourceDictionary.ThemeDictionaries/ui:ResourceDictionary[@x:Key='$mode']",$ns)
  foreach ($color in $dictionary.SelectNodes('ui:Color',$ns)) {
    $key = $color.GetAttribute('Key','http://schemas.microsoft.com/winfx/2006/xaml')
    $cssKey = '--' + ([regex]::Replace($key,'([a-z0-9])([A-Z])','$1-$2')).ToLowerInvariant()
    $value = $color.InnerText.Trim()
    if ($value.Length -eq 9) { $value = '#' + $value.Substring(3,6) + $value.Substring(1,2) }
    $lines.Add('  ' + $cssKey + ': ' + $value.ToLowerInvariant() + ';')
  }
  if ($mode -eq 'Light') {
    $radius = $theme.SelectSingleNode("//ui:CornerRadius[@x:Key='LimsControlCornerRadius']",$ns).InnerText
    $font = $theme.SelectSingleNode("//ui:FontFamily[@x:Key='LimsFontFamily']",$ns).InnerText
    $lines.Add('  --lims-control-radius: ' + $radius + 'px;')
    $lines.Add('  --lims-font-family: "' + $font + '", "Segoe UI", system-ui, sans-serif;')
  }
  $lines.Add('}')
}
$expected = ($lines -join "`n") + "`n"
$target = Join-Path $workspace 'Frontend/Lims.Programming.Web/lims-theme.css'
if ($Check) {
  if (-not [IO.File]::Exists($target) -or [IO.File]::ReadAllText($target) -cne $expected) { throw 'El tema web no coincide con el tema nativo. Ejecute scripts/sync-programming-theme.ps1.' }
  Write-Output 'Tema web verificado contra LimsTheme.xaml (Light/Dark, fuente y radio).'
} else { [IO.File]::WriteAllText($target,$expected,[Text.UTF8Encoding]::new($false)); Write-Output 'Tema web sincronizado con LimsTheme.xaml.' }
# Embed the unmodified native PNG in an SVG asset supported by existing preview servers.
$logoBytes = [IO.File]::ReadAllBytes((Join-Path $workspace 'Frontend/Lims.Desktop/Assets/Branding/LIMS.png'))
$logo = '<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256"><image width="256" height="256" href="data:image/png;base64,' + [Convert]::ToBase64String($logoBytes) + '"/></svg>' + "`n"
$logoTarget = Join-Path $workspace 'Frontend/Lims.Programming.Web/favicon.svg'
if ($Check) {
  if ([IO.File]::ReadAllText($logoTarget) -cne $logo) { throw 'El logotipo web no coincide con el recurso nativo.' }
} else { [IO.File]::WriteAllText($logoTarget,$logo,[Text.UTF8Encoding]::new($false)) }
