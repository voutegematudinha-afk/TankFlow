using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TankFlow.API.Intelligence;
using Xunit;

namespace TankFlow.IntegrationTests;
public class IntelligenceProviderTests
{
    private sealed class Stub(bool remote,string reply,bool failure):HttpMessageHandler
    {
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            Calls++;var payload=await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("local-test",payload.GetProperty("model").GetString());
            if(request.RequestUri!.AbsolutePath=="/api/show"){
                Assert.False(payload.TryGetProperty("messages",out _));
                return new(HttpStatusCode.OK){Content=JsonContent.Create(new {capabilities=new[]{"completion"},remote_host=remote?"remote.example":null})};
            }
            Assert.Equal("/api/chat",request.RequestUri.AbsolutePath);
            var catalog=payload.GetProperty("format").GetProperty("properties").GetProperty("tool").GetProperty("enum").EnumerateArray().Select(v=>v.GetString()).ToArray();
            Assert.Contains("late",catalog);Assert.DoesNotContain("cost",catalog);Assert.DoesNotContain("quality",catalog);
            Assert.False(payload.GetProperty("stream").GetBoolean());Assert.Equal(40,payload.GetProperty("options").GetProperty("num_predict").GetInt32());
            return new(failure?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK){Content=JsonContent.Create(new {done=true,message=new {content=JsonSerializer.Serialize(new {tool=reply})},prompt_eval_count=100,eval_count=5})};
        }
    }
    [Theory]
    [InlineData("late","late")]
    [InlineData("cost",null)]
    [InlineData("unexpected",null)]
    public async Task ModelOnlySelectsAllowedReadTools(string reply,string? expected){
        using var stub=new Stub(false,reply,false);using var http=new HttpClient(stub){BaseAddress=new Uri("http://127.0.0.1:11434")};
        var provider=new IndustrialIntentProvider(http,Config());var plan=await provider.Route("Algo escapou do combinado?","Operador",default);
        Assert.Equal(expected,plan.Tool);Assert.Equal(100,plan.InputTokens);Assert.Equal(5,plan.OutputTokens);Assert.Equal(2,stub.Calls);
        var direct=await provider.Route("Quais OPs estão atrasadas?","Operador",default);Assert.Equal("late",direct.Tool);Assert.Equal(2,stub.Calls);
    }
    [Theory]
    [InlineData(true,1)]
    [InlineData(false,2)]
    public async Task ProviderRejectsUpstreamOrUnavailableService(bool remote,int calls){
        using var stub=new Stub(remote,"late",true);using var http=new HttpClient(stub){BaseAddress=new Uri("http://127.0.0.1:11434")};
        var provider=new IndustrialIntentProvider(http,Config());
        await Assert.ThrowsAsync<ProviderUnavailable>(()=>provider.Route("O que merece atenção?","Operador",default));Assert.Equal(calls,stub.Calls);
    }
    static IConfiguration Config()=>new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
        ["Intelligence:LocalModel:Enabled"]="true",["Intelligence:LocalModel:Name"]="local-test"}).Build();
}
