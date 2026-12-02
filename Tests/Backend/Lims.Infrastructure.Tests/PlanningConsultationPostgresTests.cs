using System.Text;
using System.Diagnostics;
using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;
using Npgsql;
using System.Reflection;

namespace Lims.Infrastructure.Tests;

public sealed class ReadOnlyConsultationDataFactAttribute : FactAttribute
{
    public ReadOnlyConsultationDataFactAttribute(){if(Environment.GetEnvironmentVariable("LIMS_CONSULTATION_READONLY")!="1")Skip="Solo se ejecuta explícitamente sobre la copia local histórica en modo de solo lectura.";}
}

public sealed partial class PlanningPostgresTests
{
    [ReadOnlyConsultationDataFact]
    public async Task ConsultationQueriesHistoricalLocalCopyWithReadOnlyConnectionsAndProducesReviewableEvidence()
    {
        var connection=new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION"));
        Assert.Equal("127.0.0.1",connection.Host);Assert.Equal(55441,connection.Port);Assert.Equal("lims_planning_dev",connection.Database);
        connection.Options="-c default_transaction_read_only=on";
        await using var database=new PlanningDatabase(connection.ConnectionString);var store=new PostgresPlanningStore(database);
        await using(var c=await database.Source.OpenConnectionAsync())
        {
            await using var cmd=new NpgsqlCommand("SHOW default_transaction_read_only",c);Assert.Equal("on",await cmd.ExecuteScalarAsync());
        }
        if(Environment.GetEnvironmentVariable("LIMS_CONSULTATION_EXPLAIN")=="1")
        {
            await using var c=await database.Source.OpenConnectionAsync();await using var tx=await c.BeginTransactionAsync();
            var method=typeof(PostgresPlanningStore).GetMethod("ConsultationSources",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var source=await (Task<(string Sql,(string,object?)[] Args,string Notice)>)method.Invoke(store,[c,tx,false,default(CancellationToken)])!;
            await using var explain=new NpgsqlCommand("EXPLAIN (ANALYZE,BUFFERS,FORMAT JSON) "+source.Sql+" SELECT sum(length(payload::text)) FROM consultation",c,tx);
            explain.CommandTimeout=90;
            explain.Parameters.AddWithValue("search","");explain.Parameters.AddWithValue("multiple",false);explain.Parameters.AddWithValue("jobs",Array.Empty<string>());explain.Parameters.AddWithValue("mode","Contains");explain.Parameters.AddWithValue("today",new DateOnly(2026,12,2));explain.Parameters.AddWithValue("batch",NpgsqlTypes.NpgsqlDbType.Uuid,DBNull.Value);
            explain.Parameters.AddWithValue("dueWindow",NpgsqlTypes.NpgsqlDbType.Date,DBNull.Value);
            foreach(var (name,value) in source.Args)explain.Parameters.AddWithValue(name,value??DBNull.Value);
            var plan=(await explain.ExecuteScalarAsync())!.ToString();await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("LIMS_CONSULTATION_EVIDENCE")+".plan.json",plan);
        }
        var timer=Stopwatch.StartNew();var page=await store.QueryAsync(new(Scope:"History",PageSize:100,Projection:"Jobs"),default);var elapsed=timer.ElapsedMilliseconds;
        Assert.NotEmpty(page.Items);Assert.True(page.Total>=page.Items.Count);Assert.All(page.Items,r=>Assert.NotEmpty(r.ConsultationSources!));
        var output=Environment.GetEnvironmentVariable("LIMS_CONSULTATION_EVIDENCE");
        timer.Restart();var operational=await store.QueryAsync(new(Scope:"Operational",PageSize:100,Projection:"Jobs"),default);var operationalMs=timer.ElapsedMilliseconds;
        timer.Restart();var searched=await store.QueryAsync(new(Search:page.Items[0].Job,SearchMode:"Exact",Projection:"Jobs"),default);var searchMs=timer.ElapsedMilliseconds;Assert.NotEmpty(searched.Items);
        if(output is not null)await File.WriteAllTextAsync(output,JsonSerializer.Serialize(new{Boundary="Historical local copy; default_transaction_read_only=on; not production",ElapsedMs=elapsed,OperationalMs=operationalMs,SearchMs=searchMs,OperationalTotal=operational.Total,Page=page}));
    }
    [PlanningDatabaseFact]
    public async Task ConsultationDoesNotAttachAnOlderNativeExecutionToANewerReactRegistration()
    {
        await using var db=await TestDatabase.Create();
        await db.Store.SaveEquivalenceAsync(new("Technical","PH","Chemical",false,null,"Clasificación de prueba"),1,default);
        var s=Summary();var preview=await db.Store.PreviewAsync(Input(s with{Job="REENTRY",Wip=s.Wip! with{InDate=new(2024,1,1),DueDate=new(2024,1,5)}},Report(2,"Technical") with{Job="REENTRY"}),1,default);
        await db.Store.ConfirmAsync(preview.Id,1,default);await db.Sql(ConsultationFixture);
        await db.Sql("UPDATE planning.executions SET digitized_at=now(),tested_on='2024-01-05'");
        await db.Sql("INSERT INTO public.planificacion_activa(job_prueba,jobs,prueba,laboratorio,fecha_ingreso,due_date) VALUES('REENTRY - PH','REENTRY','PH','Chemical',CURRENT_DATE,CURRENT_DATE)");
        var row=Assert.Single((await db.Store.QueryAsync(new(Search:"REENTRY",Scope:"Operational",Projection:"Jobs"),default)).Items);
        Assert.True(row.ConsultationConflict);Assert.Null(row.ExecutionId);Assert.False(row.CanEditNotes);Assert.NotEqual(new DateOnly(2024,1,1),row.InDate);
        Assert.Contains(row.ConsultationSources!,r=>r.ExecutionId is not null);
        Assert.Null(row.DigitizedAt);Assert.Null(row.TestedOn);Assert.Null(row.RealizedOn);Assert.False(row.Complete);
        var dossier=(await db.Store.ConsultationDossierAsync("REENTRY",default))!;Assert.True(dossier.ReadOnly);Assert.NotEmpty(dossier.History);Assert.NotEmpty(dossier.Sources);
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.executions"));Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.episodes"));
    }
    private const string ConsultationFixture=ReactFixture+"""
        ALTER TABLE public.planificacion_archivada ADD jobs text,ADD prueba text,ADD test_name_tecnico text,ADD laboratorio text,
          ADD fecha_ingreso date,ADD due_date date,ADD fecha_prueba date,ADD horario text,ADD buyer_name text,ADD vendor text,
          ADD prueba_completa boolean,ADD reporte_completo boolean;
        CREATE TABLE public.tabla_programacion_analitica(id bigint PRIMARY KEY,job text,prueba text,laboratorio text,
          fecha_ingreso date,due_date date,muestreo boolean,preparacion boolean,equipos boolean,reportado boolean,
          fecha_muestreo timestamptz,fecha_preparacion timestamptz,fecha_equipos timestamptz,fecha_reportado timestamptz,
          prioridad text,estado text,updated_at timestamptz,reporte_completo boolean);
        CREATE TABLE public.tabla_programacion_quimica(LIKE public.tabla_programacion_analitica INCLUDING ALL);
        """;

    [PlanningDatabaseFact]
    public async Task ConsultationFindsOldJobsGroupsClassificationsAndPreservesEveryNativeIdentityWithoutWrites()
    {
        await using var db=await TestDatabase.Create();
        await db.Store.SaveEquivalenceAsync(new("Technical A","DIMENSIONAL","Physical",false,null,"Clasificación verificada de prueba"),1,default);
        await db.Store.SaveEquivalenceAsync(new("Technical B","DIMENSIONAL","Physical",false,null,"Clasificación verificada de prueba"),1,default);
        var s=Summary();var input=Input(s with{Job="OLDJOB",Wip=s.Wip! with{InDate=new(2024,1,1),DueDate=new(2024,1,5)}},Report(2,"Technical A") with{Job="OLDJOB"},Report(3,"Technical B") with{Job="OLDJOB"});
        var preview=await db.Store.PreviewAsync(input,1,default);await db.Store.ConfirmAsync(preview.Id,1,default);
        var history=await db.Scalar("SELECT count(*) FROM planning.history");var episodes=await db.Scalar("SELECT count(*) FROM planning.episodes");
        Assert.Equal(0,(await db.Store.QueryAsync(new(Scope:"Operational",Projection:"Jobs"),default)).Total);
        var page=await db.Store.QueryAsync(new(Search:"OLDJOB",Scope:"Operational",Projection:"Jobs"),default);
        var row=Assert.Single(page.Items);Assert.Equal("DIMENSIONAL",row.PlanningTest);Assert.Null(row.ExecutionId);Assert.False(row.CanEditNotes);
        Assert.Equal(2,row.ConsultationSources!.Select(x=>x.ExecutionId).Distinct().Count());Assert.Null(page.Scope!.DueFrom);
        Assert.Equal("Sin información",row.Progress);Assert.Null(row.ProgressPercent);Assert.Equal("",row.Priority);
        Assert.Equal(0,(await db.Store.QueryAsync(new(Search:"OLDJOB",Scope:"Operational",From:new(2025,1,1),Projection:"Jobs"),default)).Total);
        var csv=Encoding.UTF8.GetString(await db.Store.ExportAsync(new(Search:"OLDJOB",Scope:"Operational",Projection:"Jobs"),default));Assert.Contains("DIMENSIONAL",csv);
        Assert.Equal(history,await db.Scalar("SELECT count(*) FROM planning.history"));Assert.Equal(episodes,await db.Scalar("SELECT count(*) FROM planning.episodes"));
        var dossier=(await db.Store.ConsultationDossierAsync("OLDJOB",default))!;Assert.Single(dossier.Tests);Assert.NotEmpty(dossier.History);
        await db.Sql("UPDATE planning.executions SET digitized_at=now(),tested_on=CURRENT_DATE WHERE original_test='Technical A'");
        var partial=Assert.Single((await db.Store.QueryAsync(new(Search:"OLDJOB",Projection:"Jobs"),default)).Items);
        Assert.Equal("Información incompleta",partial.DigitizationState);Assert.False(partial.Complete);Assert.Null(partial.ExecutionId);
        Assert.Contains(partial.ConsultationSources!,source=>source.OriginalTest=="Technical A"&&source.DigitizationState=="Digitado");
        Assert.Contains(partial.ConsultationSources!,source=>source.OriginalTest=="Technical B"&&source.DigitizationState=="Sin información");
    }

    [PlanningDatabaseFact]
    public async Task ConsultationReadsActiveArchivedAndTrackingWithRealProgressDatesAndSourceIdentities()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ConsultationFixture);
        await db.Sql("""
            INSERT INTO public.planificacion_activa(id,job_prueba,jobs,prueba,laboratorio,fecha_ingreso,due_date,buyer_name,vendor)
              VALUES(10,'ACTIVE - PH','ACTIVE','PH','Chemical','2026-01-01',CURRENT_DATE,'Buyer real','Vendor real'),
                    (11,'ACTIVE - AZO','ACTIVE','AZO','Chemical','2026-01-01',CURRENT_DATE,'Buyer real','Vendor real');
            INSERT INTO public.tabla_programacion_analitica(id,job,prueba,preparacion,equipos,reportado,fecha_preparacion,fecha_equipos,updated_at)
              VALUES(50,'ACTIVE','PH',true,false,false,'2026-12-02T15:00:00Z',NULL,now()),
                    (51,'ACTIVE','AZO',true,true,true,NULL,'2026-12-02T17:30:00Z',now());
            UPDATE public.tabla_programacion_analitica SET reportado=false,reporte_completo=true WHERE id=51;
            INSERT INTO public.planificacion_archivada(id,job_prueba,jobs,prueba,laboratorio,fecha_ingreso,due_date,archived_reason)
              VALUES(20,'ARCHIVED - AZO','ARCHIVED','AZO','Chemical','2024-01-01','2024-01-05','Reportado');
            INSERT INTO public.tabla_programacion_quimica(id,job,prueba,laboratorio,muestreo,preparacion,equipos,reportado,fecha_reportado,estado,updated_at)
              VALUES(70,'TRACKONLY','FIBRA','Chemical',true,true,true,true,'2026-12-02T02:00:00Z','Activo',now());
            """);
        var page=await db.Store.QueryAsync(new(Search:"ACTIVE,ARCHIVED,TRACKONLY",SearchMode:"Exact",Scope:"Operational",Projection:"Jobs"),default);
        Assert.Equal(4,page.Total);Assert.Equal(3,page.Counts!.Jobs);
        var ph=Assert.Single(page.Items,r=>r.Job=="ACTIVE"&&r.Equivalence=="PH");Assert.Equal("PREPARACION",ph.Progress);Assert.Equal(50,ph.ProgressPercent);Assert.Equal("CIERRE",ph.Priority);
        Assert.Equal("Buyer real",ph.Buyer);Assert.Equal("Vendor real",ph.Vendor);Assert.Equal(Guid.Empty,ph.EpisodeId);Assert.False(ph.CanEditNotes);Assert.True(ph.InCurrentPlanning);
        Assert.Contains(ph.ConsultationSources!,s=>s.Source=="public.planificacion_activa"&&s.Id=="10");
        Assert.Contains(ph.ConsultationSources!,s=>s.Source=="public.tabla_programacion_analitica"&&s.Id=="50");
        var azo=Assert.Single(page.Items,r=>r.Job=="ACTIVE"&&r.Equivalence=="AZO");Assert.Equal("REPORTADO",azo.Progress);Assert.Equal(100,azo.ProgressPercent);Assert.Equal(new DateOnly(2026,12,2),azo.RealizedOn);
        var archived=Assert.Single(page.Items,r=>r.Job=="ARCHIVED");Assert.Equal("REPORTADO",archived.Progress);Assert.False(archived.InCurrentPlanning);
        var tracking=Assert.Single(page.Items,r=>r.Job=="TRACKONLY");Assert.Equal("REPORTADO",tracking.Progress);Assert.Equal(new DateOnly(2026,12,1),tracking.RealizedOn);Assert.True(tracking.InCurrentPlanning);
        var dossier=(await db.Store.ConsultationDossierAsync("ACTIVE",default))!;Assert.True(dossier.ReadOnly);Assert.Equal(2,dossier.Tests.Count);Assert.Empty(dossier.History);
        Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM planning.episodes"));Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM planning.history"));
    }

    [PlanningDatabaseFact]
    public async Task ConsultationPagingCountsAndProgressFiltersUseTheWholeCombinedSet()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ConsultationFixture);
        await db.Sql("""
            INSERT INTO public.planificacion_activa(job_prueba,jobs,prueba,laboratorio,fecha_ingreso,due_date)
              SELECT 'PAGED - TEST'||i,'PAGED','TEST'||i,'Chemical',CURRENT_DATE,CURRENT_DATE FROM generate_series(1,12) i;
            INSERT INTO public.tabla_programacion_analitica(id,job,prueba,muestreo,preparacion,equipos,reportado,updated_at)
              SELECT i,'PAGED','TEST'||i,true,i%2=0,false,false,now() FROM generate_series(1,12) i;
            INSERT INTO public.planificacion_activa(job_prueba,jobs,prueba,laboratorio,fecha_ingreso,due_date)
              VALUES('PAGED-REV1 - PH','PAGED-REV1','PH','Chemical',CURRENT_DATE,CURRENT_DATE),('NOPROGRAM - TECH','NOPROGRAM','TECH','NO PROGRAMAR',CURRENT_DATE,CURRENT_DATE);
            """);
        var first=await db.Store.QueryAsync(new(Search:"PAGED",SearchMode:"Exact",Scope:"Operational",PageSize:5,Projection:"Jobs"),default);
        var last=await db.Store.QueryAsync(new(Search:"PAGED",SearchMode:"Exact",Scope:"Operational",PageSize:5,Page:3,Projection:"Jobs"),default);
        Assert.Equal(12,first.Total);Assert.Equal(5,first.Items.Count);Assert.Equal(2,last.Items.Count);Assert.Equal(12,last.Counts!.Pending);
        var filtered=await db.Store.QueryAsync(new(Search:"PAGED",SearchMode:"Exact",Scope:"Operational",PageSize:5,ColumnFilters:"{\"Progress\":\"PREPARACION\"}",Projection:"Jobs"),default);
        Assert.Equal(6,filtered.Total);Assert.Equal(5,filtered.Items.Count);Assert.All(filtered.Items,r=>Assert.Equal("PREPARACION",r.Progress));
        Assert.Equal(0,(await db.Store.QueryAsync(new(Search:"PAGED-REV1",Projection:"Jobs"),default)).Total);
        Assert.Equal(0,(await db.Store.QueryAsync(new(Search:"NOPROGRAM",Scope:"Operational",Projection:"Jobs"),default)).Total);
        Assert.Single((await db.Store.QueryAsync(new(Search:"NOPROGRAM",State:"NoProgramar",Scope:"Operational",Projection:"Jobs"),default)).Items);
        await db.Sql("INSERT INTO public.planificacion_activa(job_prueba,jobs,prueba,laboratorio,due_date) VALUES('WINDOW - A','WINDOW','A','Chemical',CURRENT_DATE),('WINDOW - B','WINDOW','B','Chemical',CURRENT_DATE-100)");
        var window=await db.Store.QueryAsync(new(Scope:"Operational",Projection:"Jobs"),default);
        var windowRow=Assert.Single(window.Items,r=>r.Job=="WINDOW");Assert.Equal("A",windowRow.Equivalence);Assert.Equal("",windowRow.Priority);
        Assert.Equal(2,(await db.Store.QueryAsync(new(Search:"WINDOW",SearchMode:"Exact",Projection:"Jobs"),default)).Total);
    }
}
