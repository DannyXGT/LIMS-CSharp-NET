[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string]$Mensaje = 'Actualiza LIMS',
    [ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')]
    [string]$Tag,
    [switch]$SoloPush
)

$ErrorActionPreference = 'Stop'
if ($SoloPush -and $Tag) { throw 'Use -SoloPush o -Tag, no ambos.' }
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function Invoke-Git([string[]]$GitArguments) {
    # Windows PowerShell does not stop automatically when a native command fails.
    $ErrorActionPreference = 'Continue'
    $output = @(& git @GitArguments 2>&1)
    $gitExitCode = $LASTEXITCODE
    $lines = @($output | ForEach-Object { $_.ToString() })
    if ($gitExitCode -ne 0) {
        throw "Fallo git $($GitArguments -join ' ') (salida $gitExitCode):`n$($lines -join [Environment]::NewLine)"
    }
    return $lines
}

Push-Location -LiteralPath $repository
try {
    $root = (Invoke-Git -GitArguments @('rev-parse', '--show-toplevel')) -join ''
    if ([IO.Path]::GetFullPath($root) -ne $repository) { throw 'El script debe estar en la carpeta scripts de este repositorio.' }
    $branch = (Invoke-Git -GitArguments @('branch', '--show-current')) -join ''
    if (-not $branch) { throw 'HEAD no tiene una rama activa. Cambie a su rama antes de publicar.' }
    foreach ($state in @('MERGE_HEAD', 'CHERRY_PICK_HEAD', 'REVERT_HEAD', 'rebase-merge', 'rebase-apply')) {
        $statePath = (Invoke-Git -GitArguments @('rev-parse', '--git-path', $state)) -join ''
        if (Test-Path -LiteralPath $statePath) { throw "Hay una operacion Git pendiente ($state). Termine esa operacion antes de publicar." }
    }
    $head = (Invoke-Git -GitArguments @('rev-parse', '--verify', 'HEAD')) -join ''
    $remoteTags = @()
    if (-not $SoloPush) {
        # Consult before staging/committing. A network/authentication failure stops here.
        $remoteTags = @(Invoke-Git -GitArguments @('ls-remote', '--tags', '--refs', 'origin'))
        $localTags = @(Invoke-Git -GitArguments @('tag', '--list', 'v*'))
        if (-not $Tag) {
            $versions = @(@($localTags) + @($remoteTags | ForEach-Object { ($_ -split '\s+')[1] -replace '^refs/tags/', '' }) |
                Where-Object { $_ -match '^v[0-9]+\.[0-9]+\.[0-9]+$' } |
                ForEach-Object { [version]$_.Substring(1) } | Sort-Object -Descending)
            $Tag = if ($versions.Count) { 'v{0}.{1}.{2}' -f $versions[0].Major, $versions[0].Minor, ($versions[0].Build + 1) } else { 'v0.1.0' }
        }
        if ($remoteTags | Where-Object { ($_ -split '\s+')[1] -eq "refs/tags/$Tag" }) {
            throw "La etiqueta $Tag ya existe en origin. Ejecute sin -Tag para elegir la siguiente version."
        }
        $reuseTag = $Tag -in $localTags
        if ($reuseTag) {
            $tagHead = (Invoke-Git -GitArguments @('rev-parse', "refs/tags/$Tag`^{commit}")) -join ''
            $pending = @(Invoke-Git -GitArguments @('status', '--porcelain'))
            if ($tagHead -ne $head -or $pending.Count) {
                throw "La etiqueta local $Tag pertenece a otro estado del proyecto. Ejecute sin -Tag para elegir una nueva."
            }
        }
    }

    Write-Host "Rama: $branch"
    if (-not $SoloPush) { Write-Host "Version: $Tag" }
    Write-Host 'Incluyendo todos los cambios del repositorio (se respetan las exclusiones de .gitignore)...'
    Invoke-Git -GitArguments @('add', '--all') | ForEach-Object { Write-Host $_ }
    $staged = @(Invoke-Git -GitArguments @('diff', '--cached', '--name-only'))
    if ($staged.Count) {
        Invoke-Git -GitArguments @('commit', '-m', $Mensaje) | ForEach-Object { Write-Host $_ }
    } else {
        Write-Host 'No hay cambios nuevos: se enviaran los commits existentes.'
    }

    if ($SoloPush) {
        Invoke-Git -GitArguments @('push', 'origin', "HEAD:refs/heads/$branch") | ForEach-Object { Write-Host $_ }
        Write-Host 'Push completado. No se creo ninguna etiqueta de publicacion.'
    } else {
        if (-not $reuseTag) { Invoke-Git -GitArguments @('tag', $Tag) | ForEach-Object { Write-Host $_ } }
        try {
            # Never publish the tag if updating the branch fails. Do not force or overwrite tags.
            Invoke-Git -GitArguments @('push', '--atomic', 'origin', "HEAD:refs/heads/$branch", "refs/tags/${Tag}:refs/tags/$Tag") |
                ForEach-Object { Write-Host $_ }
        } catch {
            Write-Host "El commit y la etiqueta $Tag siguen guardados localmente. Para reintentar el mismo envio: .\push.cmd -Tag $Tag"
            throw
        }
        Write-Host "Push completado: $branch y $Tag. GitHub Actions publicara la API si sus comprobaciones pasan."
    }
} finally {
    Pop-Location
}
