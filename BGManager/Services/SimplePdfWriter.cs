using System.Drawing;
using System.Globalization;
using System.Text;

namespace BGManager.Services;

/// <summary>
/// 一页 PDF 的内容：整页 JPEG 位图 + 页面尺寸（点）。
/// </summary>
public sealed class PdfImagePage
{
    public PdfImagePage(byte[] jpegData, int pixelWidth, int pixelHeight, float widthPt, float heightPt)
    {
        JpegData = jpegData;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        WidthPt = widthPt;
        HeightPt = heightPt;
    }

    public byte[] JpegData { get; }
    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public float WidthPt { get; }
    public float HeightPt { get; }
}

/// <summary>
/// 极简 PDF 写入器：把每页 JPEG 位图按整页尺寸写入 PDF。
/// 用于"导出 PDF"时直接产出文件，避免依赖 Microsoft Print to PDF 等虚拟打印机的"打印到文件"，
/// 该方式在部分机器/驱动上只会生成空白页。
/// </summary>
public static class SimplePdfWriter
{
    public static void Save(string path, IReadOnlyList<PdfImagePage> pages)
    {
        if (pages == null || pages.Count == 0)
            throw new ArgumentException("PDF 至少需要一页内容", nameof(pages));

        // 先写同目录临时文件，成功后再替换目标，避免中途失败留下残缺 PDF
        string tempPath = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                WritePdf(fs, pages);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); }
                catch { /* 临时文件清理失败不影响主流程 */ }
            }
        }
    }

    private static void WritePdf(Stream fs, IReadOnlyList<PdfImagePage> pages)
    {
        // 对象编号：1=Catalog，2=Pages，之后每页占 3 个（Page / 内容流 / 图像）
        var offsets = new Dictionary<int, long>();

        void WriteAscii(string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            fs.Write(bytes, 0, bytes.Length);
        }

        void BeginObject(int id, string dictionary)
        {
            offsets[id] = fs.Position;
            WriteAscii($"{id} 0 obj\n{dictionary}\n");
        }

        void EndObject()
        {
            WriteAscii("endobj\n");
        }

        WriteAscii("%PDF-1.4\n");
        // 二进制标记，提示阅读器文件含二进制流
        fs.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);

        int pageCount = pages.Count;
        int firstPageObj = 3;

        // 目录对象
        BeginObject(1, "<< /Type /Catalog /Pages 2 0 R >>");
        EndObject();

        var kids = new StringBuilder();
        for (int i = 0; i < pageCount; i++)
            kids.Append(firstPageObj + i * 3).Append(" 0 R ");
        BeginObject(2, $"<< /Type /Pages /Kids [ {kids.ToString().TrimEnd()} ] /Count {pageCount} >>");
        EndObject();

        for (int i = 0; i < pageCount; i++)
        {
            var page = pages[i];
            int pageObj = firstPageObj + i * 3;
            int contentObj = pageObj + 1;
            int imageObj = pageObj + 2;

            // 页面对象
            BeginObject(pageObj,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(page.WidthPt)} {Num(page.HeightPt)}] " +
                $"/Resources << /XObject << /Im0 {imageObj} 0 R >> /ProcSet [/PDF /ImageC] >> " +
                $"/Contents {contentObj} 0 R >>");
            EndObject();

            // 内容流：把整页图像铺满页面
            var content = $"q\n{Num(page.WidthPt)} 0 0 {Num(page.HeightPt)} 0 0 cm\n/Im0 Do\nQ\n";
            var contentBytes = Encoding.ASCII.GetBytes(content);
            BeginObject(contentObj, $"<< /Length {contentBytes.Length} >>\nstream");
            fs.Write(contentBytes, 0, contentBytes.Length);
            WriteAscii("\nendstream");
            EndObject();

            // 图像对象（JPEG 直通，不重新编码）
            BeginObject(imageObj,
                $"<< /Type /XObject /Subtype /Image /Width {page.PixelWidth} /Height {page.PixelHeight} " +
                $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {page.JpegData.Length} >>\nstream");
            fs.Write(page.JpegData, 0, page.JpegData.Length);
            WriteAscii("\nendstream");
            EndObject();
        }

        // 交叉引用表
        int objectCount = firstPageObj + pageCount * 3;      // 对象总数 + 1（编号从 0 起算的 Size）
        long xrefOffset = fs.Position;
        var xref = new StringBuilder();
        xref.Append("xref\n");
        xref.Append($"0 {objectCount}\n");
        xref.Append("0000000000 65535 f \n");
        for (int id = 1; id < objectCount; id++)
        {
            offsets.TryGetValue(id, out long offset);
            xref.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }
        xref.Append("trailer\n");
        xref.Append($"<< /Size {objectCount} /Root 1 0 R >>\n");
        xref.Append("startxref\n");
        xref.Append(xrefOffset.ToString(CultureInfo.InvariantCulture)).Append('\n');
        xref.Append("%%EOF\n");
        WriteAscii(xref.ToString());
    }

    private static string Num(float value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}