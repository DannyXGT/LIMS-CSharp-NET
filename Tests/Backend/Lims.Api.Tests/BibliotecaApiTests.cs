using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Xml.Linq;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Lims.Api.Tests;

public sealed class BibliotecaApiFactAttribute : FactAttribute
{
    public BibliotecaApiFactAttribute(){if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION"))||string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIMS_BIBLIOTECA_BUNDLE")))Skip="Requiere PostgreSQL local y paquete de Biblioteca explícitos.";}
}
public sealed partial class PlanningAuthorizationTests
{
    [BibliotecaApiFact]public async Task BibliotecaNormalXlsxApiImportAndReadUsePostgresWithSyntheticJobsAndPreserveClosedJobs()
    {
        var cs=new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION"));
        if(cs.Host!="127.0.0.1"||cs.Port!=55441||cs.Database!="lims_planning_dev")throw new InvalidOperationException("Solo PostgreSQL local autorizado.");
        cs.Database="postgres";var admin=cs.ConnectionString;var dbName="lims_biblioteca_api_"+Guid.NewGuid().ToString("N");
        await using(var c=new NpgsqlConnection(admin)){await c.OpenAsync();await using var cmd=new NpgsqlCommand("CREATE DATABASE "+dbName,c);await cmd.ExecuteNonQueryAsync();}
        cs.Database=dbName;
        try
        {
            await using var planning=new PlanningDatabase(cs.ConnectionString);
            await using(var c=await planning.Source.OpenConnectionAsync())
            {
                var sql="CREATE TABLE public.usuarios(id integer PRIMARY KEY,nombre text,activo boolean); INSERT INTO public.usuarios VALUES(42,'Actor sintético',true);"+
                    PlanningSchema.Sql+PlanningNotesSchema.Sql+PlanningControlsSchema.Sql+PlanningOfficialSchema.Sql+PlanningReviewSchema.Sql+PlanningIdentitySchema.Sql+PlanningIdentitySchema.AccessSql+ReportListSchema.Sql+ReportScheduleSchema.Sql+ReportClosureSchema.Sql+ApiReactFixture+ReactPlanningSchema.Sql+BibliotecaSchema.Sql;
                await using var cmd=new NpgsqlCommand(sql,c);await cmd.ExecuteNonQueryAsync();
            }
            var bundle=await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable("LIMS_BIBLIOTECA_BUNDLE")!);
            using var productionSettings=new BibliotecaProductionSettings(cs.ConnectionString);
            _factory.SetIdentity("Administrador",PlanningPermissions.All.ToArray());
            await using var factory=_factory.WithWebHostBuilder(builder=>{builder.UseEnvironment("Production");builder.ConfigureServices(services=>
            {services.RemoveAll<PlanningDatabase>();services.RemoveAll<PlanningIdentityDatabase>();services.AddSingleton(new PlanningDatabase(cs.ConnectionString));services.AddSingleton(new PlanningIdentityDatabase(cs.ConnectionString));});});
            using var client=factory.CreateClient(new(){BaseAddress=new Uri("https://localhost")});client.DefaultRequestHeaders.Authorization=Token();
            async Task<HttpResponseMessage> Upload(string operation,string? token=null)
            {
                using var form=new MultipartFormDataContent();form.Add(new ByteArrayContent(bundle),"file","paquete-real.zip");if(token is not null)form.Add(new StringContent(token),"previewToken");return await client.PostAsync("/api/planning/biblioteca/"+operation,form);
            }
            _factory.SetIdentity("Analista",PlanningPermissions.View,PlanningPermissions.Import);
            Assert.Equal(HttpStatusCode.Forbidden,(await Upload("import-preview")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await Upload("import","anything")).StatusCode);
            _factory.SetIdentity("Administrador",PlanningPermissions.All.ToArray());
            Assert.Equal(HttpStatusCode.BadRequest,(await Upload("import")).StatusCode);
            var reviewed=await Upload("import-preview");Assert.True(reviewed.IsSuccessStatusCode,await reviewed.Content.ReadAsStringAsync());
            var packagePreview=(await reviewed.Content.ReadFromJsonAsync<BibliotecaBundlePreview>())!;Assert.Equal(2443,packagePreview.Added);
            Assert.Equal(HttpStatusCode.Conflict,(await Upload("import","stale-review")).StatusCode);
            Assert.Equal(0,(await client.GetFromJsonAsync<BibliotecaPage>("/api/planning/biblioteca/"))!.Total);
            var published=await Upload("import",packagePreview.Token);Assert.True(published.IsSuccessStatusCode,await published.Content.ReadAsStringAsync());
            var imported=(await published.Content.ReadFromJsonAsync<BibliotecaImportResult>())!;Assert.Equal(2443,imported.Names);Assert.Equal(2517,imported.Methods);Assert.Equal(1874,imported.Analytes);
            Assert.True((await (await Upload("import",packagePreview.Token)).Content.ReadFromJsonAsync<BibliotecaImportResult>())!.AlreadyImported);
            var catalogue=(await client.GetFromJsonAsync<BibliotecaPage>("/api/planning/biblioteca/?pageSize=500"))!;Assert.Equal(2443,catalogue.Total);Assert.Equal(500,catalogue.Items.Count);Assert.False(catalogue.Enabled);Assert.All(catalogue.Items,e=>Assert.NotNull(e.Catalogue));
            var nickel=(await client.GetFromJsonAsync<BibliotecaPage>("/api/planning/biblioteca/?search=Nickel%20Release&pageSize=500"))!.Items.Single(e=>e.TestName=="Nickel Release");
            Assert.NotEmpty(nickel.Catalogue!.Methods);Assert.Contains("observaciones",nickel.SourceJson,StringComparison.Ordinal);
            var extractable=(await client.GetFromJsonAsync<BibliotecaPage>("/api/planning/biblioteca/?search=7440-02-0&pageSize=500"))!.Items.Single(e=>e.TestName=="Extractable Metal Content");
            Assert.Contains(extractable.Catalogue!.Analytes,a=>a.Cas=="7440-02-0");Assert.DoesNotContain(nickel.Catalogue.Analytes,a=>a.Cas=="7440-02-0");
            var evidencePage=(await client.GetFromJsonAsync<BibliotecaPage>("/api/planning/biblioteca/?search=03_EVIDENCIA_FANATICS"))!;
            var phthalates=evidencePage.Items.Single(e=>e.TestName=="Determination of Phthalates");Assert.Equal(3,phthalates.Catalogue!.ObservedPanels);Assert.Equal(8,phthalates.Catalogue.IndependentReports);Assert.Contains("03_EVIDENCIA_FANATICS_CAS_POR_REPORTE.csv",phthalates.Catalogue.Sources);
            var enabled=await client.PutAsJsonAsync("/api/planning/biblioteca/activation",new BibliotecaActivation(true,"Validación local API sintética"));Assert.True(enabled.IsSuccessStatusCode,await enabled.Content.ReadAsStringAsync());
            var summary=BibliotecaXlsx(["Report #","Reg Date","Delivery Date","Buyer","Vendor"],[["SYNTHAPI","2026-12-17","2027-01-15","Synthetic Buyer","Synthetic Vendor"]]);
            var report=BibliotecaXlsx(["Report_no","Test_Name"],[["SYNTHAPI","Nickel Release"],["SYNTHAPI","Nickel Spot Test"],["SYNTHAPI","SYNTHETIC UNKNOWN"]]);
            using var form=new MultipartFormDataContent();form.Add(new ByteArrayContent(summary),"summary","synthetic-summary.xlsx");form.Add(new ByteArrayContent(report),"report","synthetic-report.xlsx");form.Add(new StringContent("Noon"),"window");form.Add(new StringContent("2026-12-17"),"day");
            var response=await client.PostAsync("/api/planning/imports/preview",form);Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());var preview=(await response.Content.ReadFromJsonAsync<PlanningImportPreview>())!;
            var applied=await client.PostAsync($"/api/planning/imports/{preview.Id}/confirm",null);Assert.True(applied.IsSuccessStatusCode,await applied.Content.ReadAsStringAsync());
            var rows=(await client.GetFromJsonAsync<ReportListPage>("/api/planning/report-list?Search=SYNTHAPI&View=All"))!.Items;
            Assert.Contains(rows,r=>r.Execution.Equivalence=="NICKEL RELEASE"&&r.Execution.Laboratory=="CHEMICAL");Assert.Contains(rows,r=>r.Execution.Equivalence=="NICKEL SPOT");Assert.DoesNotContain(rows,r=>r.Execution.OriginalTest=="SYNTHETIC UNKNOWN");
            var snapshots=(await client.GetFromJsonAsync<BibliotecaResolution[]>("/api/planning/biblioteca/jobs/SYNTHAPI"))!;Assert.Equal(3,snapshots.Length);Assert.Null(snapshots.Single(s=>s.Request.TestName=="SYNTHETIC UNKNOWN").ResolvedPlanning);
            var diff=(await (await client.PostAsJsonAsync("/api/planning/biblioteca/recalculate-open",new BibliotecaMassRequest("Diferencias en API"))).Content.ReadFromJsonAsync<BibliotecaMassPreview>())!;Assert.True(diff.Unmatched>0);
            var jobs=(await client.GetFromJsonAsync<PlanningPage>("/api/planning/jobs?Search=SYNTHAPI&Projection=Jobs"))!;Assert.Contains(jobs.Items,r=>r.Equivalence=="NICKEL RELEASE"&&r.Laboratory=="CHEMICAL");
            await using(var c=await planning.Source.OpenConnectionAsync()){await using var close=new NpgsqlCommand("UPDATE planning.episodes SET official_fields='{\"sampleStatus\":\"Report Closed\"}'",c);await close.ExecuteNonQueryAsync();}
            var closed=(await (await client.PostAsJsonAsync("/api/planning/biblioteca/recalculate-open",new BibliotecaMassRequest("Conservar cerrados en API"))).Content.ReadFromJsonAsync<BibliotecaMassPreview>())!;Assert.Equal(0,closed.Changed);Assert.True(closed.ClosedSkipped>=3);
            if(Environment.GetEnvironmentVariable("LIMS_BIBLIOTECA_UI_FIXTURE") is{} fixturePath)
                await File.WriteAllTextAsync(fixturePath,System.Text.Json.JsonSerializer.Serialize(catalogue with{Enabled=true,Items=new[]{nickel,extractable,phthalates}.Concat(catalogue.Items.Take(5)).ToArray()},System.Text.Json.JsonSerializerOptions.Web));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();await using var c=new NpgsqlConnection(admin);await c.OpenAsync();await using var cmd=new NpgsqlCommand("DROP DATABASE "+dbName+" WITH (FORCE)",c);await cmd.ExecuteNonQueryAsync();
        }
    }
    private sealed class BibliotecaProductionSettings : IDisposable
    {
        private readonly Dictionary<string,string?> _previous=[];
        internal BibliotecaProductionSettings(string connection)
        {
            foreach(var (name,value) in new Dictionary<string,string>{["ConnectionStrings__Lims"]=connection,["Authentication__Jwt__SigningKey"]=AuthenticationApiFactory.SigningKey,["Authentication__Jwt__Issuer"]="Lims.Api.Tests",["Authentication__Jwt__Audience"]="Lims.Api.Tests.Client"})
            {_previous.Add(name,Environment.GetEnvironmentVariable(name));Environment.SetEnvironmentVariable(name,value);}
        }
        public void Dispose(){foreach(var pair in _previous)Environment.SetEnvironmentVariable(pair.Key,pair.Value);}
    }
    private static byte[] BibliotecaXlsx(string[] headers,string[][] rows)
    {
        XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";XNamespace rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        using var memory=new MemoryStream();using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true))
        {
            void Part(string name,string text){using var writer=new StreamWriter(zip.CreateEntry(name).Open());writer.Write(text);}
            Part("xl/workbook.xml",new XDocument(new XElement(ns+"workbook",new XAttribute(XNamespace.Xmlns+"r",rel),new XElement(ns+"sheets",new XElement(ns+"sheet",new XAttribute("name","Synthetic"),new XAttribute("sheetId",1),new XAttribute(rel+"id","rId1"))))).ToString());
            Part("xl/_rels/workbook.xml.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            var data=new[]{headers}.Concat(rows).Select((values,r)=>new XElement(ns+"row",new XAttribute("r",r+1),values.Select((value,col)=>new XElement(ns+"c",new XAttribute("r",((char)('A'+col)).ToString()+(r+1).ToString(CultureInfo.InvariantCulture)),new XAttribute("t","inlineStr"),new XElement(ns+"is",new XElement(ns+"t",value))))));
            Part("xl/worksheets/sheet1.xml",new XDocument(new XElement(ns+"worksheet",new XElement(ns+"sheetData",data))).ToString());
        }
        return memory.ToArray();
    }
    private const string ApiReactFixture="""
        CREATE TABLE public.planificacion_activa(id bigserial PRIMARY KEY,job_prueba text UNIQUE NOT NULL,jobs text,report_no text,prueba text,nombre_prueba_plan text,test_name_tecnico text,laboratorio text,lab text,fecha_ingreso date,reg_date date,due_date date,delivery_date date,cliente text,buyer_name text,buyer_excel2 text,vendor text,servicio text,service_type text,tipo_prioridad text,usd numeric,usd_p text,pi_total_amt numeric,pi_currency text,sample_status text,status_tips text,close_date date,comentarios text,horario text,fecha_prueba date,prueba_completa boolean NOT NULL DEFAULT false,reporte_completo boolean NOT NULL DEFAULT false,created_at timestamptz DEFAULT now(),updated_at timestamptz DEFAULT now());
        CREATE TABLE public.planificacion_archivada(id bigserial PRIMARY KEY,job_prueba text UNIQUE NOT NULL,archived_reason text,updated_at timestamptz DEFAULT now());
        CREATE TABLE public.planificacion_test_map(id bigserial PRIMARY KEY,nombre_tecnico text UNIQUE NOT NULL,nombre_planificacion text NOT NULL,lab text,activo boolean NOT NULL DEFAULT true,test_name_tecnico text,nombre_prueba_plan text,nombre_tecnico_norm text GENERATED ALWAYS AS(upper(trim(nombre_tecnico))) STORED,planificacion_nombre_id bigint,created_at timestamptz DEFAULT now(),updated_at timestamptz DEFAULT now());
        CREATE TABLE public.planificacion_no_programar(tecnico_norm text PRIMARY KEY,updated_at timestamptz DEFAULT now());
        INSERT INTO public.planificacion_test_map(nombre_tecnico,nombre_planificacion,nombre_prueba_plan,lab) VALUES('Nickel Release','WRONG OLD','WRONG OLD','ANALYTICAL'),('Nickel Spot Test','WRONG OLD','WRONG OLD','ANALYTICAL');
        """;
}
