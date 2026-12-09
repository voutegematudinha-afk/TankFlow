using System.IO.Compression;
using System.Xml.Linq;
using System.Xml;
using PdfSharp.Pdf;
using TankFlow.API.Services;

namespace TankFlow.API.Intelligence;
internal static class IntelExport
{
    static IEnumerable<string[]> Lines(IntelAnswer a)
    {
        yield return ["POLO Intelligence",a.Title];
        yield return ["Consulta UTC",a.At.ToString("u")];yield return ["Escopo",a.Scope];yield return ["Critério e limites",a.Basis];
        yield return ["Resultado",$"{a.Count} ocorrência(s); exibindo {a.Rows.Count}."];
        yield return ["Registro","Constatação","Recomendação","Fonte","ID"];
        foreach(var r in a.Rows)yield return [r.Reference,r.Finding,r.Recommendation,r.Source,r.Id??""];
    }
    internal static byte[] Pdf(IntelAnswer a)
    {
        DataBookPdfService.EnsureFontResolver();using var doc=new PdfDocument();doc.Info.Title=a.Title;
        using var w=new DataBookPdfService.PdfWriter(doc);
        foreach(var row in Lines(a))w.Line(string.Join(" · ",row.Where(v=>v.Length>0)));
        w.Finish();using var s=new MemoryStream();doc.Save(s,false);return s.ToArray();
    }
    internal static byte[] Excel(IntelAnswer a)
    {
        XNamespace ss="http://schemas.openxmlformats.org/spreadsheetml/2006/main",rel="http://schemas.openxmlformats.org/package/2006/relationships",
            office="http://schemas.openxmlformats.org/officeDocument/2006/relationships",types="http://schemas.openxmlformats.org/package/2006/content-types";
        using var output=new MemoryStream();
        using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true)){
            void Part(string name,XElement root){using var s=zip.CreateEntry(name).Open();root.Save(s);}
            XElement Relationship(string kind,string target)=>new(rel+"Relationship",new XAttribute("Id","rId1"),new XAttribute("Type",office.NamespaceName+"/"+kind),new XAttribute("Target",target));
            Part("[Content_Types].xml",new(types+"Types",new XElement(types+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
                new[]{"workbook","worksheet"}.Select((s,i)=>new XElement(types+"Override",new XAttribute("PartName",i==0?"/xl/workbook.xml":"/xl/worksheets/sheet1.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml."+(i==0?"sheet.main":"worksheet")+"+xml")))));
            Part("_rels/.rels",new(rel+"Relationships",Relationship("officeDocument","xl/workbook.xml")));
            Part("xl/_rels/workbook.xml.rels",new(rel+"Relationships",Relationship("worksheet","worksheets/sheet1.xml")));
            Part("xl/workbook.xml",new(ss+"workbook",new XElement(ss+"sheets",new XElement(ss+"sheet",new XAttribute("name","Análise POLO"),new XAttribute("sheetId",1),new XAttribute(office+"id","rId1")))));
            Part("xl/worksheets/sheet1.xml",new(ss+"worksheet",new XElement(ss+"sheetData",Lines(a).Select((r,i)=>new XElement(ss+"row",new XAttribute("r",i+1),
                r.Select((v,j)=>new XElement(ss+"c",new XAttribute("r",$"{(char)('A'+j)}{i+1}"),new XAttribute("t","inlineStr"),new XElement(ss+"is",new XElement(ss+"t",new string(v.Where(XmlConvert.IsXmlChar).ToArray()))))))))));
        }
        return output.ToArray();
    }
}
