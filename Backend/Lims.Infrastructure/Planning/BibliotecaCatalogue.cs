using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresBiblioteca
{
    // Project only the requested page, in two batch reads. Catalogue evidence is never a JOB panel.
    private static async Task EnrichCataloguePage(NpgsqlConnection c,NpgsqlTransaction tx,List<BibliotecaEntry> entries,CancellationToken ct)
    {
        if(entries.Count==0)return;
        var references=new Dictionary<string,List<(string Kind,Dictionary<string,string> Data)>>(StringComparer.Ordinal);
        await using(var cmd=Cmd(c,tx,"SELECT code,kind,data::text FROM biblioteca.references WHERE version=@v AND code=ANY(@codes) ORDER BY code,kind,data::text",("v",entries[0].Version),("codes",entries.Select(e=>e.Code).ToArray())))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var code=r.GetString(0);if(!references.TryGetValue(code,out var list))references.Add(code,list=[]);
            list.Add((r.GetString(1),Decode<Dictionary<string,string>>(r.GetString(2))));
        }
        var observations=new Dictionary<string,List<(BibliotecaObservation Observation,string Signature,string Report,string[] Sources)>>(StringComparer.Ordinal);
        await using(var cmd=Cmd(c,tx,"""
            SELECT o.test_key,o.data::text,o.signature,o.report_base,
              ARRAY(SELECT DISTINCT s.name FROM biblioteca.observation_sources os JOIN biblioteca.sources s ON s.hash=os.source WHERE os.observation=o.hash ORDER BY s.name)
            FROM biblioteca.observations o WHERE o.test_key=ANY(@tests) ORDER BY o.test_key,o.report_base,o.hash
            """,("tests",entries.Select(e=>BibliotecaEngine.Key(e.TestName)).ToArray())))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var key=r.GetString(0);if(!observations.TryGetValue(key,out var list))observations.Add(key,list=[]);
            list.Add((Decode<BibliotecaObservation>(r.GetString(1)),r.GetString(2),r.GetString(3),r.GetFieldValue<string[]>(4)));
        }
        for(var i=0;i<entries.Count;i++)
        {
            var entry=entries[i];var refs=references.GetValueOrDefault(entry.Code)??[];var observed=observations.GetValueOrDefault(BibliotecaEngine.Key(entry.TestName))??[];
            var methods=refs.Where(r=>r.Kind=="metodo").Select(r=>r.Data.GetValueOrDefault("metodo_literal")??"")
                .Concat(observed.Select(o=>o.Observation.Context.TestMethod??"")).Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToArray();
            var analytes=refs.Where(r=>r.Kind=="analito").Select(r=>new BibliotecaCas(r.Data.GetValueOrDefault("cas")??"",r.Data.GetValueOrDefault("nombre_analito")??"",
                string.Join(" · ",new[]{r.Data.GetValueOrDefault("tipo_fuente"),r.Data.GetValueOrDefault("reporte_evidencia")}.Where(s=>!string.IsNullOrWhiteSpace(s))),r.Data.GetValueOrDefault("estado")??"REFERENCIA_NO_APROBADA"))
                .Concat(observed.SelectMany(o=>o.Observation.Cas.Select(a=>a with{Category=o.Observation.SourceType,Source=string.Join("; ",o.Sources)+" · "+o.Observation.Context.ReportNo})))
                .GroupBy(a=>(a.Cas,a.Name,a.Category)).Select(g=>g.First() with{Source=string.Join("; ",g.Select(a=>a.Source).Distinct(StringComparer.Ordinal))}).ToArray();
            entries[i]=entry with{Catalogue=new(methods,analytes,observed.SelectMany(o=>o.Sources).Distinct(StringComparer.Ordinal).ToArray(),observed.Select(o=>o.Signature).Distinct(StringComparer.Ordinal).Count(),observed.Select(o=>o.Report).Distinct(StringComparer.Ordinal).Count())};
        }
    }
}
