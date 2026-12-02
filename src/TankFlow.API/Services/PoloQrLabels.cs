using PdfSharp.Drawing;
using PdfSharp.Pdf;
using QRCoder;

namespace TankFlow.API.Services;

internal static class PoloQrLabels
{
    internal sealed record Label(string OrderNumber, string Description, string Url, string Title);

    internal static Uri? BaseUri(IConfiguration config)
    {
        var value = config["PoloQr:PublicBaseUrl"]?.Trim();
        if (value is null || value.Length > 160 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.IsLoopback || string.IsNullOrWhiteSpace(uri.Host) ||
            uri.IdnHost.TrimEnd('.').EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.IdnHost.TrimEnd('.').Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return null;
        return uri;
    }

    internal static byte[] Png(string url)
    {
        using var matrix = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(matrix);
        return png.GetGraphic(5);
    }

    internal static byte[] Pdf(IReadOnlyList<Label> labels, CancellationToken ct)
    {
        DataBookPdfService.EnsureFontResolver();
        using var pdf = new PdfDocument();
        pdf.Info.Title = "POLO QR — Etiquetas";
        const int labelsPerPage = 10;
        for (var start = 0; start < labels.Count; start += labelsPerPage)
        {
            var page = pdf.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            using var graphics = XGraphics.FromPdfPage(page);
            for (var offset = 0; offset < Math.Min(labelsPerPage, labels.Count - start); offset++)
            {
                ct.ThrowIfCancellationRequested();
                Draw(graphics, labels[start + offset], offset % 2, offset / 2);
            }
        }
        using var stream = new MemoryStream();
        pdf.Save(stream, false);
        return stream.ToArray();
    }

    private static void Draw(XGraphics g, Label label, int col, int row)
    {
        const double labelWidth = 264, labelHeight = 142, qrSize = 105;
        var x = 29 + col * (labelWidth + 9);
        var y = 25 + row * (labelHeight + 8);
        g.DrawRectangle(XPens.LightGray, x, y, labelWidth, labelHeight);
        g.DrawRectangle(new XSolidBrush(XColor.FromArgb(240, 120, 36)), x, y, labelWidth, 4);
        g.DrawString("POLO QR · " + label.Title, new XFont("TankFlow", 11), XBrushes.Black, new XPoint(x + 9, y + 20));
        using var data = QRCodeGenerator.GenerateQrCode(label.Url, QRCodeGenerator.ECCLevel.M);
        // ModuleMatrix includes the quiet zone; draw coordinates in points, preserving it.
        var size = qrSize / data.ModuleMatrix.Count;
        for (var r = 0; r < data.ModuleMatrix.Count; r++)
        {
            var modules = data.ModuleMatrix[r];
            for (var c = 0; c < modules.Length;)
            {
                if (!modules[c]) { c++; continue; }
                var start = c++;
                while (c < modules.Length && modules[c]) c++;
                g.DrawRectangle(XBrushes.Black, x + 6 + start * size, y + 26 + r * size, (c - start) * size, size);
            }
        }
        WriteLines(g, label.OrderNumber, new XFont("TankFlow", 11), x + 116, y + 46, 2);
        WriteLines(g, label.Description, new XFont("TankFlow", 9), x + 116, y + 78, 4);
    }

    private static void WriteLines(XGraphics g, string value, XFont font, double x, double y, int limit)
    {
        const double width = 136;
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(value);
        var line = "";
        var number = 0;
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (element.Any(char.IsControl)) element = " ";
            if (g.MeasureString(line + element + (number == limit - 1 ? "…" : ""), font).Width > width)
            {
                if (++number == limit)
                {
                    g.DrawString(line + "…", font, XBrushes.Black, new XPoint(x, y));
                    return;
                }
                g.DrawString(line, font, XBrushes.Black, new XPoint(x, y));
                y += 12;
                line = "";
            }
            line += element;
        }
        g.DrawString(line, font, XBrushes.Black, new XPoint(x, y));
    }
}
