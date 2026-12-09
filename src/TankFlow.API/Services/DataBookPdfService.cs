using System.Globalization;
using System.Reflection;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using TankFlow.Domain.Quality;

namespace TankFlow.API.Services;

/// <summary>Gera um resumo do Data Book salvo; os documentos anexos continuam no ZIP.</summary>
public static class DataBookPdfService
{
    static DataBookPdfService() => GlobalFontSettings.FontResolver = new EmbeddedFontResolver();
    internal static void EnsureFontResolver() { /* Run the shared font initialization before creating a label. */ }

    public static byte[] Generate(DataBook dataBook)
    {
        using var document = new PdfDocument();
        document.Info.Title = $"Data Book - {dataBook.OrderNumber}";
        using var writer = new PdfWriter(document);
        writer.Line("TANKFLOW — RESUMO DO DATA BOOK", 17);
        writer.Line($"Ordem de produção: {dataBook.OrderNumber}");
        writer.Line($"Produto: {dataBook.ProductCode}");
        writer.Line($"Cliente: {dataBook.CustomerName}");
        writer.Line($"Gerado em (UTC): {dataBook.GeneratedAt:dd/MM/yyyy HH:mm} | Responsável: {dataBook.GeneratedBy}");
        writer.Line("Este resumo não inclui os documentos anexos, disponíveis no ZIP da OP.");
        writer.Section("Certificados de materiais", dataBook.MaterialCertificates);
        writer.Section("Procedimentos de soldagem", dataBook.WpsUsed);
        writer.Section("Soldadores", dataBook.Welders);
        writer.Section("Relatórios de ensaios não destrutivos", dataBook.NdtReports);
        writer.Section("Inspeções", dataBook.InspectionReports);
        writer.Section("Testes hidrostáticos", dataBook.HydrostaticTest);
        if (dataBook.NonConformances.Count > 0)
            writer.Section("Registros históricos de não conformidades", dataBook.NonConformances);
        writer.Finish();
        using var stream = new MemoryStream();
        document.Save(stream, false);
        return stream.ToArray();
    }

    internal sealed class PdfWriter : IDisposable
    {
        private const double Margin = 42;
        private readonly PdfDocument _document;
        private XGraphics? _graphics;
        private PdfPage? _page;
        private double _y;

        public PdfWriter(PdfDocument document) => _document = document;

        private void NewPage()
        {
            _graphics?.Dispose();
            _page = _document.AddPage();
            _graphics = XGraphics.FromPdfPage(_page);
            _y = Margin;
        }

        public void Line(string value, double size = 10)
        {
            if (_graphics is null) NewPage();
            var font = new XFont("TankFlow", size);
            var lineHeight = size + 6;
            // Wrap long words too; measure whole text elements so accents and surrogate pairs remain intact.
            foreach (var paragraph in value.Replace("\r", "").Split('\n'))
            {
                var elements = StringInfo.GetTextElementEnumerator(paragraph);
                var line = "";
                while (elements.MoveNext())
                {
                    var part = elements.GetTextElement();
                    if (part.Any(char.IsControl)) part = " ";
                    if (line.Length > 0 && _graphics!.MeasureString(line + part, font).Width > _page!.Width.Point - 2 * Margin)
                    {
                        Draw(line, font, lineHeight);
                        line = "";
                    }
                    line += part;
                }
                Draw(line, font, lineHeight);
            }
        }

        private void Draw(string line, XFont font, double lineHeight)
        {
            if (_y + lineHeight > _page!.Height.Point - Margin) NewPage();
            _graphics!.DrawString(line, font, XBrushes.Black,
                new XRect(Margin, _y, _page!.Width.Point - 2 * Margin, lineHeight), XStringFormats.TopLeft);
            _y += lineHeight;
        }

        public void Section(string title, IEnumerable<string> entries)
        {
            Line("");
            Line(title, 12);
            var items = entries.ToList();
            if (items.Count == 0) Line("Nenhum registro.");
            foreach (var item in items) Line("• " + item);
        }

        public void Finish() { _graphics?.Dispose(); _graphics = null; }
        public void Dispose() => Finish();
    }

    private sealed class EmbeddedFontResolver : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
            familyName == "TankFlow" ? new FontResolverInfo("TankFlow-Regular") : null;

        public byte[]? GetFont(string faceName)
        {
            if (faceName != "TankFlow-Regular") return null;
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TankFlow.API.Fonts.DejaVuSans.ttf")
                ?? throw new InvalidOperationException("Fonte do Data Book não encontrada.");
            using var result = new MemoryStream();
            stream.CopyTo(result);
            return result.ToArray();
        }
    }
}
