using System.Drawing.Printing;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Skia.Helpers;
using SkiaSharp;

namespace LadderTemplates.App;

/// <summary>ページを PDF とプリンタに出す。</summary>
public static class PrintOutput
{
    private const int PrinterDpi = 300;

    public static async Task WritePdf(Stream stream, IReadOnlyList<PrintPage> pages, string title)
    {
        using var doc = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = title, Creator = "ラダーテンプレート管理", Creation = DateTime.Now, Modified = DateTime.Now, RasterDpi = 72 });
        foreach (var page in pages)
        {
            var canvas = doc.BeginPage((float)(page.Width * 72 / 96), (float)(page.Height * 72 / 96));
            await Draw(canvas, page, 72, outlines: true);
            doc.EndPage();
        }
        doc.Close();
    }

    private static async Task Draw(SKCanvas canvas, PrintPage page, double dpi, bool outlines)
    {
        // canvas の拡大率と、RenderAsync の dpi は使われないので、ページの側で大きさを合わせる
        page.Outlines = outlines;
        page.Zoom = dpi / 96;
        try
        {
            var size = new Size(page.Width, page.Height);
            page.Measure(size);
            page.Arrange(new Rect(size));
            await DrawingContextHelper.RenderAsync(canvas, page, new Rect(size * page.Zoom), new Vector(96, 96));
        }
        finally { (page.Outlines, page.Zoom) = (false, 1); }
    }

    /// <summary>プリンタの名前。最初がいつものプリンタ。</summary>
    [SupportedOSPlatform("windows")]
    public static List<string> Printers()
    {
        var usual = new PrinterSettings().PrinterName;
        return [.. PrinterSettings.InstalledPrinters.Cast<string>().OrderBy(p => p != usual).ThenBy(p => p)];
    }

    /// <returns>やめたとき false (PDF に出すプリンタで、保存先を選ばなかったなど)</returns>
    [SupportedOSPlatform("windows")]
    public static async Task<bool> Print(IReadOnlyList<PrintPage> pages, string title, string printer, string paper, bool landscape, int copies)
    {
        // 画面の部品は画面のスレッドでしか描けないので、先に画像にする。続きは別のスレッドで送り、画面を止めない
        var images = new List<byte[]>();
        foreach (var page in pages)
        {
            using var bitmap = new SKBitmap(new SKImageInfo((int)Math.Round(page.Width * PrinterDpi / 96), (int)Math.Round(page.Height * PrinterDpi / 96), SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                await Draw(canvas, page, PrinterDpi, outlines: false);
            }
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            images.Add(data.ToArray());
        }
        return await Task.Run(() => Send(images, title, printer, paper, landscape, copies));
    }

    [SupportedOSPlatform("windows")]
    private static bool Send(List<byte[]> images, string title, string printer, string paper, bool landscape, int copies)
    {
        using var doc = new PrintDocument { DocumentName = title, PrintController = new StandardPrintController() };
        doc.PrinterSettings.PrinterName = printer;
        if (!doc.PrinterSettings.IsValid) throw new InvalidOperationException($"プリンタが見つかりません: {printer}");
        var kind = paper == "A3" ? PaperKind.A3 : PaperKind.A4;
        var size = doc.PrinterSettings.PaperSizes.Cast<PaperSize>().FirstOrDefault(p => p.Kind == kind)
            ?? throw new InvalidOperationException($"このプリンタでは{paper}を使えません。別の用紙かプリンタを選んでください。");
        doc.DefaultPageSettings.PaperSize = size;
        doc.DefaultPageSettings.Landscape = landscape;
        // 部数を扱えないプリンタでは、同じページを繰り返し送る
        var repeat = 1;
        if (copies > doc.PrinterSettings.MaximumCopies) repeat = copies;
        else
        {
            doc.PrinterSettings.Copies = (short)copies;
            doc.PrinterSettings.Collate = true;
        }
        var index = 0;
        doc.PrintPage += (_, e) =>
        {
            using var stream = new MemoryStream(images[index % images.Count]);
            using var image = System.Drawing.Image.FromStream(stream);
            // 原点は印刷できる範囲の左上なので、紙の左上に合わせる
            e.Graphics!.DrawImage(image, -e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY, (float)e.PageBounds.Width, e.PageBounds.Height);
            e.HasMorePages = ++index < images.Count * repeat;
        };
        try { doc.Print(); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; }
        return true;
    }
}
