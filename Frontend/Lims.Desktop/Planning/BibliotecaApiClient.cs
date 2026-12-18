using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Lims.Contracts.Planning;
using Lims.Desktop.Http;

namespace Lims.Desktop.Planning;

public sealed partial class PlanningApiClient
{
    public Task<PlanningCall<BibliotecaPage>> Biblioteca(string search,int page,int size,CancellationToken ct)=>Send<BibliotecaPage>(HttpMethod.Get,$"/api/planning/biblioteca/?search={Uri.EscapeDataString(search)}&page={page.ToString(CultureInfo.InvariantCulture)}&pageSize={size.ToString(CultureInfo.InvariantCulture)}",null,ct);
    public Task<PlanningCall<BibliotecaDetail>> BibliotecaDetail(string code,CancellationToken ct)=>Send<BibliotecaDetail>(HttpMethod.Get,"/api/planning/biblioteca/entries/"+Uri.EscapeDataString(code),null,ct);
    public Task<PlanningCall<BibliotecaIssuePage>> BibliotecaIssues(string search,int page,CancellationToken ct)=>Send<BibliotecaIssuePage>(HttpMethod.Get,"/api/planning/biblioteca/issues?search="+Uri.EscapeDataString(search)+"&page="+page.ToString(CultureInfo.InvariantCulture)+"&pageSize=500",null,ct);
    public Task<PlanningCall<object>> PublishBiblioteca(string code,BibliotecaEdit edit,CancellationToken ct)=>Send<object>(HttpMethod.Put,"/api/planning/biblioteca/entries/"+Uri.EscapeDataString(code),edit,ct);
    public Task<PlanningCall<object>> BibliotecaAlias(BibliotecaAlias alias,CancellationToken ct)=>Send<object>(HttpMethod.Post,"/api/planning/biblioteca/aliases",alias,ct);
    public Task<PlanningCall<object>> BibliotecaPanel(BibliotecaPanelEdit edit,CancellationToken ct)=>Send<object>(HttpMethod.Post,"/api/planning/biblioteca/panels",edit,ct);
    public Task<PlanningCall<object>> BibliotecaRule(BibliotecaClassificationRule rule,CancellationToken ct)=>Send<object>(HttpMethod.Post,"/api/planning/biblioteca/rules",rule,ct);
    public Task<PlanningCall<BibliotecaMassPreview>> BibliotecaRecalculate(BibliotecaMassRequest request,CancellationToken ct)=>Send<BibliotecaMassPreview>(HttpMethod.Post,"/api/planning/biblioteca/recalculate-open",request,ct);
    public Task<PlanningCall<object>> BibliotecaActivation(BibliotecaActivation request,CancellationToken ct)=>Send<object>(HttpMethod.Put,"/api/planning/biblioteca/activation",request,ct);
    public Task<PlanningCall<IReadOnlyList<BibliotecaResolution>>> BibliotecaJob(string job,CancellationToken ct)=>Send<IReadOnlyList<BibliotecaResolution>>(HttpMethod.Get,"/api/planning/biblioteca/jobs/"+Uri.EscapeDataString(job),null,ct);
    public Task<PlanningCall<BibliotecaBundlePreview>> BibliotecaImportPreview(string path,CancellationToken ct)=>BibliotecaFile<BibliotecaBundlePreview>(path,"import-preview",null,null,ct);
    public Task<PlanningCall<BibliotecaImportResult>> BibliotecaImport(string path,string kind,string? previewToken,CancellationToken ct)=>BibliotecaFile<BibliotecaImportResult>(path,"import",kind,previewToken,ct);
    private async Task<PlanningCall<T>> BibliotecaFile<T>(string path,string operation,string? kind,string? previewToken,CancellationToken ct)
    {
        try
        {
            if(new FileInfo(path).Length>32*1024*1024)return new(false,default,"Máximo 32 MiB por archivo.",400);
            using var content=new MultipartFormDataContent();using var file=new StreamContent(File.OpenRead(path));file.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");content.Add(file,"file",Path.GetFileName(path));if(kind is not null)content.Add(new StringContent(kind),"kind");
            if(previewToken is not null)content.Add(new StringContent(previewToken),"previewToken");
            using var response=await clients.CreateClient(ApiClientNames.PlanningImport).PostAsync("/api/planning/biblioteca/"+operation,content,ct).ConfigureAwait(false);
            if(!response.IsSuccessStatusCode){var failure=await Failure(response,ct).ConfigureAwait(false);return new(false,default,failure.Message,(int)response.StatusCode){ErrorCode=failure.Code,CorrelationId=failure.CorrelationId};}
            return new(true,await response.Content.ReadFromJsonAsync<T>(Json,ct).ConfigureAwait(false),null,(int)response.StatusCode);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){return new(false,default,"La carga excedió el tiempo de espera. Actualiza el catálogo para verificar si se publicó antes de reintentar.",0);}
        catch(Exception e)when(e is IOException or HttpRequestException){return new(false,default,"No se pudo incorporar el archivo: "+e.Message,0);}
    }
}
