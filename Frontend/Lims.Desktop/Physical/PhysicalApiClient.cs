using System.Net.Http.Json;
using Lims.Contracts.Physical;
using Lims.Desktop.Http;

namespace Lims.Desktop.Planning;

public sealed partial class PlanningApiClient
{
    public Task<PlanningCall<T>> Physical<T>(HttpMethod method,string path,object? body,CancellationToken ct)=>Send<T>(method,"/api/physical/"+path,body,ct);
    public async Task<PlanningCall<byte[]>> PhysicalFile(string path,object? body,CancellationToken ct)
    {
        try
        {
            using var request=new HttpRequestMessage(body is null?HttpMethod.Get:HttpMethod.Post,"/api/physical/"+path){Content=body is null?null:JsonContent.Create(body,options:Json)};
            using var response=await clients.CreateClient(ApiClientNames.PlanningImport).SendAsync(request,ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode?new(true,await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false),null,(int)response.StatusCode):new(false,null,await Error(response,ct).ConfigureAwait(false),(int)response.StatusCode);
        }
        catch(HttpRequestException){return new(false,null,"No se pudo conectar con la API. La solicitud permanece en el servidor.",0);}
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){return new(false,null,"El servidor no respondió a tiempo. Consulte el estado antes de reintentar.",0);}
    }
}
