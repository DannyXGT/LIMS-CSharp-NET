$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runtime=Get-Content (Join-Path $workspace 'artifacts/planificacion-dev/runtime.json') -Raw|ConvertFrom-Json
if($runtime.Host -ne '127.0.0.1' -or $runtime.Port -ne 55441 -or $runtime.Database -ne 'lims_planning_dev'){throw 'Solo se permite el clúster local aislado.'}
$saved=$env:LIMS_PLANNING_TEST_CONNECTION
$savedEvidence=$env:LIMS_PHYSICAL_EVIDENCE
$env:LIMS_PLANNING_TEST_CONNECTION="Host=127.0.0.1;Port=55441;Database=lims_planning_dev;Username=$($runtime.Username);Password=$($runtime.Password)"
$env:LIMS_PHYSICAL_EVIDENCE=Join-Path $workspace 'artifacts/physical-phase1/tests'
try {
    $cases=@(
        @{Project='Tests/Backend/Lims.Application.Tests/Lims.Application.Tests.csproj';Filter='FullyQualifiedName~PhysicalRulesTests';Name='physical-rules'},
        @{Project='Tests/Backend/Lims.Infrastructure.Tests/Lims.Infrastructure.Tests.csproj';Filter='FullyQualifiedName~PlanningPostgresTests.Physical';Name='physical-postgres'},
        @{Project='Tests/Backend/Lims.Infrastructure.Tests/Lims.Infrastructure.Tests.csproj';Filter='FullyQualifiedName~PhysicalOriginalTemplateTests';Name='original-templates'},
        @{Project='Tests/Backend/Lims.Api.Tests/Lims.Api.Tests.csproj';Filter='FullyQualifiedName~PlanningAuthorizationTests.Physical';Name='physical-authorization'}
    )
    foreach($case in $cases){
        dotnet test (Join-Path $workspace $case.Project) --no-restore -m:1 -p:UseSharedCompilation=false --filter $case.Filter --logger "trx;LogFileName=$($case.Name).trx" --results-directory $env:LIMS_PHYSICAL_EVIDENCE --verbosity minimal
        if($LASTEXITCODE -ne 0){throw "Fallo $($case.Name)."}
    }
}finally{$env:LIMS_PLANNING_TEST_CONNECTION=$saved;$env:LIMS_PHYSICAL_EVIDENCE=$savedEvidence}
