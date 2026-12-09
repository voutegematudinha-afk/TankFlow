using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TankFlow.API.Intelligence;

internal record IntelPlan(string? Tool,string Engine,string? Model=null,int? InputTokens=null,int? OutputTokens=null);
internal interface IIntentProvider
{
    Task<IntelPlan> Route(string question,string role,CancellationToken ct);
}
internal sealed class ProviderUnavailable : Exception;
internal sealed class IndustrialIntentProvider(HttpClient http,IConfiguration config) : IIntentProvider
{
    public async Task<IntelPlan> Route(string question,string role,CancellationToken ct)
    {
        if(LocalIntentProvider.Unsupported(question))return new(null,"catalog");
        var known=new LocalIntentProvider().Select(question);
        if(known!=null || !config.GetValue("Intelligence:LocalModel:Enabled",false))return new(known,"catalog");
        var model=config["Intelligence:LocalModel:Name"]??"";
        if(!Regex.IsMatch(model,@"^[A-Za-z0-9][A-Za-z0-9._:-]{0,79}$") || model.Contains("cloud",StringComparison.OrdinalIgnoreCase))throw new ProviderUnavailable();
        var allowed=IntelCatalog.Tools.Where(t=>IntelCatalog.Allowed(t,role)).ToArray();
        var choices=allowed.Select(t=>t.Id).Append("unknown").ToArray();
        try{
            // Inspect capability and upstream metadata before sending the question.
            using var metadata=await http.PostAsJsonAsync("api/show",new {model},ct);
            if(!metadata.IsSuccessStatusCode)throw new ProviderUnavailable();
            var info=await metadata.Content.ReadFromJsonAsync<JsonElement>(ct);
            if(info.TryGetProperty("remote_host",out var host)&&!string.IsNullOrEmpty(host.ToString()) ||
                info.TryGetProperty("remote_model",out var remote)&&!string.IsNullOrEmpty(remote.ToString()) ||
                !info.TryGetProperty("capabilities",out var caps)||caps.ValueKind!=JsonValueKind.Array||!caps.EnumerateArray().Any(c=>c.ToString()=="completion"))
                throw new ProviderUnavailable();
            var payload=new {model,stream=false,format=new {type="object",properties=new {tool=new {type="string",@enum=choices}},required=new[]{"tool"},additionalProperties=false},
                messages=new[]{new{role="system",content="Classifique uma pergunta industrial, sem executá-la. Escolha uma única consulta ou unknown para ações, ambiguidade ou temas indisponíveis. Catálogo: "+string.Join("; ",allowed.Select(t=>t.Id+": "+t.Title))},new{role="user",content=question}},
                options=new {temperature=0,num_predict=40,num_ctx=2048}};
            using var res=await http.PostAsJsonAsync("api/chat",payload,ct);if(!res.IsSuccessStatusCode)throw new ProviderUnavailable();
            var data=await res.Content.ReadFromJsonAsync<JsonElement>(ct);
            if(!data.TryGetProperty("done",out var done)||done.ValueKind!=JsonValueKind.True)throw new ProviderUnavailable();
            using var parsed=JsonDocument.Parse(data.GetProperty("message").GetProperty("content").GetString()??"");
            var key=parsed.RootElement.GetProperty("tool").GetString();
            int? Tokens(string prop)=>data.TryGetProperty(prop,out var v)&&v.TryGetInt32(out var n)&&n>=0?n:null;
            return new(allowed.Any(t=>t.Id==key)?key:null,"ollama-local",model,Tokens("prompt_eval_count"),Tokens("eval_count"));
        }catch(Exception ex) when(ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or NotSupportedException){throw new ProviderUnavailable();}
    }
}
