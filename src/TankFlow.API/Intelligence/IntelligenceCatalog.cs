using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TankFlow.API.Intelligence;

// A provider selects one tool. It receives no database connection, credential or factory records.
internal sealed class LocalIntentProvider
{
    internal static string Fold(string value) => string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
    internal static bool Unsupported(string question)
    {
        var q=Fold(question);
        return Regex.IsMatch(q,@"\b(aprove|aprovar|libere|liberar|exclua|excluir|altere|alterar|encerre|conclua|delete|update|insert|select)\b")
            || Regex.IsMatch(q,@"\b(ontem|mensal|anual|mes passado|semana passada|trimestre|ano passado)\b|\d{1,4}[/]\d{1,2}");
    }
    public string? Select(string question)
    {
        var q=Fold(question);
        var exact=IntelCatalog.Tools.FirstOrDefault(t=>Fold(t.Example)==q || Fold(t.Title)==q);
        if(exact!=null)return exact.Id;
        // More specific compound concepts precede their parent topics.
        foreach(var (pattern,id) in Rules) if(Regex.IsMatch(q,pattern)) return id;
        return null;
    }
    static readonly (string,string)[] Rules=[
        ("consolidad|gerencial","management"),("previs|prever|quando.*(conclu|termin)|estim.*conclu","forecast"),
        ("risco|proxim.*(prazo|entrega)|prazo.*proxim","risk"),("databook|data book|documenta","documents"),
        ("(recorr|reincid).*manuten|manuten.*(recorr|reincid)","maintenance-repeat"),("recorr|reincid|reabert","recurring"),("calibr","calibration"),("manuten","maintenance"),("qualidade|inspec","quality"),
        ("seman","weekly"),("gargalo|impedimento|bloqueio","bottleneck"),("custo|financeir","cost"),("materia[il]|solda","inputs"),
        ("exced|estour|consum.*(horas|previst)|horas.*(mais|acima|previst)|mais horas","overrun"),
        ("produtiv|desempenho|horas","effort"),("penden|critic","pending"),("atras|vencid","late"),
        ("inconsist|sem prazo","missing"),("diari|resumo.*produ|situa.*produ","daily")
    ];
}

internal record IntelTool(string Id,string Title,string Example,string Scope="production");
internal record IntelRow(string Reference,string Finding,string Recommendation,string Source,string? Id=null,string? Kind=null);
internal record IntelAnswer(string Tool,string Title,string Basis,DateTime At,string Scope,int Count,List<IntelRow> Rows);
internal static class IntelCatalog
{
    internal static readonly IntelTool[] Tools=[
        new("late","OPs atrasadas","Quais OPs estão atrasadas?"),new("risk","Risco de prazo","Quais obras apresentam risco de atraso?"),
        new("daily","Resumo diário","Como está a produção hoje?"),new("weekly","Produção semanal","Gerar relatório semanal de produção"),
        new("documents","Data Books incompletos","Quais Data Books estão incompletos?","quality"),
        new("quality","Relatório de qualidade","Como estão as inspeções?","quality"),
        new("calibration","Calibração","Quais equipamentos estão com calibração vencida?","quality"),
        new("maintenance","Manutenção","Quais manutenções vencem em até sete dias?","management"),
        new("pending","Prioridades e pendências","Quais são as principais pendências da fábrica?"),
        new("recurring","Reincidências","Quais pendências voltaram a abrir?"),
        new("maintenance-repeat","Manutenções recorrentes","Quais equipamentos têm recorrência de manutenção?","management"),
        new("bottleneck","Gargalos produtivos","Onde estão os maiores gargalos?"),
        new("effort","Desempenho das OPs","Como está a produtividade?"),new("overrun","Horas acima do plano","Quais OPs estão consumindo mais horas que o previsto?"),
        new("forecast","Previsão de conclusão","Qual a previsão de conclusão das OPs?"),
        new("inputs","Materiais e soldagem","Quais OPs têm materiais ou soldadores vinculados?"),
        new("cost","Custos de mão de obra","Quais custos de mão de obra estão registrados?","management"),
        new("missing","Inconsistências de planejamento","Quais OPs estão sem prazo?"),
        new("management","Relatório gerencial consolidado","Gerar relatório gerencial consolidado","management")
    ];
    internal static bool Allowed(IntelTool t,string role)=>t.Scope=="production" || role=="Admin" || role=="Qualidade" && t.Scope=="quality";
}
