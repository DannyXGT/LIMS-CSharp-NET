$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runtime=Get-Content (Join-Path $workspace 'artifacts/planificacion-dev/runtime.json') -Raw|ConvertFrom-Json
if($runtime.Host -ne '127.0.0.1' -or $runtime.Port -ne 55441 -or $runtime.Database -ne 'lims_planning_dev'){throw 'Solo se permite el clúster local aislado.'}
$saved=$env:LIMS_PLANNING_TEST_CONNECTION
$env:LIMS_PLANNING_TEST_CONNECTION="Host=127.0.0.1;Port=55441;Database=lims_planning_dev;Username=$($runtime.Username);Password=$($runtime.Password)"
$output=Join-Path $workspace 'artifacts/physical-phase1/regression'
try {
    $cases=@(
        @{Project='Tests/Backend/Lims.Application.Tests/Lims.Application.Tests.csproj';Filter='';Name='application'},
        @{Project='Tests/Backend/Lims.Infrastructure.Tests/Lims.Infrastructure.Tests.csproj';Filter='FullyQualifiedName~PlanningPostgresTests';Name='planning-postgres'},
        @{Project='Tests/Backend/Lims.Infrastructure.Tests/Lims.Infrastructure.Tests.csproj';Filter='FullyQualifiedName~PhysicalOriginalTemplateTests';Name='original-templates'},
        @{Project='Tests/Backend/Lims.Api.Tests/Lims.Api.Tests.csproj';Filter='';Name='api'},
        @{Project='Tests/Frontend/Lims.Desktop.Tests/Lims.Desktop.Tests.csproj';Filter='';Name='desktop'}
    )
    foreach($case in $cases){
        $arguments=@('test',(Join-Path $workspace $case.Project),'--no-restore','-m:1','-p:UseSharedCompilation=false','--logger',"trx;LogFileName=$($case.Name).trx",'--results-directory',$output,'--verbosity','minimal')
        if($case.Filter){$arguments+=@('--filter',$case.Filter)}
        if($case.Name -eq 'desktop'){$arguments+=@('-p:Platform=x64')}
        & dotnet @arguments
        if($LASTEXITCODE -ne 0){throw "Fallo de regresión $($case.Name)."}
    }
}finally{$env:LIMS_PLANNING_TEST_CONNECTION=$saved}
