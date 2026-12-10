using System.IO.Compression;
using System.Text;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Domain.Orders;
using Xunit;

namespace StudentEscrow.Application.Tests;

// The product type the Buyer chose decides which file the Seller can deliver (plan 4.1).
public sealed class ProductTypeTests
{
    private const string Types = """<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/xml"/></Types>""";
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj<<>>endobj\ntrailer<<>>\nstartxref\n0\n%%EOF");

    private static byte[] Package(params (string Name, string Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        return buffer.ToArray();
    }
    private static readonly byte[] Docx = Package(("[Content_Types].xml", Types), ("word/document.xml", "<w:document/>"));
    private static readonly byte[] Pptx = Package(("[Content_Types].xml", Types), ("ppt/presentation.xml", "<p:presentation/>"));

    private static Task<byte[]> Read(byte[] bytes, string name, string? type) => OrderRules.ReadFileAsync(new MemoryStream(bytes), "product", name, default, type);
    private static async Task<string> Refused(byte[] bytes, string name, string? type) =>
        (await Assert.ThrowsAsync<ApplicationError>(() => Read(bytes, name, type))).Code;

    [Fact]
    public async Task ADocumentOrderTakesPdfWordAndPowerPoint()
    {
        Assert.Equal(Pdf, await Read(Pdf, "report.pdf", ProductTypes.Document));
        Assert.Equal(Docx, await Read(Docx, "report.docx", ProductTypes.Document));
        Assert.Equal(Pptx, await Read(Pptx, "slides.pptx", ProductTypes.Document));
    }

    [Fact]
    public async Task EachTypeRefusesTheOtherTypesFiles()
    {
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(EscrowOrderTests.Zip("index.html", "<h1>x</h1>"), "code.zip", ProductTypes.Document));
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(Docx, "report.docx", ProductTypes.Source));
        // Drafts sealed before the choice existed deliver source code.
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(Pdf, "report.pdf", null));
    }

    [Fact]
    public async Task RenamedOrMacroEnabledFilesAreRefused()
    {
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(Encoding.ASCII.GetBytes("MZ not a document"), "setup.pdf", ProductTypes.Document));
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(EscrowOrderTests.Zip("index.html", "<h1>x</h1>"), "renamed.docx", ProductTypes.Document));
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(Pptx, "slides.docx", ProductTypes.Document));
        var macro = Package(("[Content_Types].xml", Types), ("word/document.xml", "<w:document/>"), ("word/vbaProject.bin", "macro"));
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(macro, "report.docx", ProductTypes.Document));
        var declared = Package(("[Content_Types].xml", Types.Replace("application/xml", "application/vnd.ms-word.document.macroEnabled.main+xml")), ("word/document.xml", "<w:document/>"));
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(declared, "report.docx", ProductTypes.Document));
        Assert.Equal("INVALID_FILE_FORMAT", await Refused(Docx, "report.docm", ProductTypes.Document));
    }

    [Fact]
    public async Task DocumentsStopAt20MbAndSourceAt50Mb()
    {
        var big = new byte[20_000_001];
        Assert.Equal("FILE_TOO_LARGE", await Refused(big, "big.pdf", ProductTypes.Document));
        Assert.Equal(50_000_000, ProductTypes.Limit(ProductTypes.Source));
    }

    [Fact]
    public void TheTypeIsSealedIntoTheTerms()
    {
        var draft = new OrderDraft { DeploymentId = Guid.NewGuid(), Buyer = Fixtures.Buyer, Seller = Fixtures.Seller, Arbiter = Fixtures.Arbiter,
            Description = "Báo cáo", AmountWei = "1000", ReviewWindow = 300, ProductType = ProductTypes.Source };
        OrderRules.Seal(draft, 31337, Fixtures.Contract);
        var source = draft.TermsHash;
        draft.ProductType = ProductTypes.Document;
        OrderRules.Seal(draft, 31337, Fixtures.Contract);
        Assert.NotEqual(source, draft.TermsHash);
        Assert.Contains("\"productType\":\"document\"", draft.TermsJson);
        Assert.Equal("INVALID_PRODUCT_TYPE", Assert.Throws<ApplicationError>(() => ProductTypes.Normalize("video")).Code);
        Assert.Equal(ProductTypes.Source, ProductTypes.Normalize(null));
    }

    [Fact]
    public void PublishedTermsKeepTheirHashes()
    {
        Assert.Equal("2026-12-v4", StandardTerms.Current.Version);
        Assert.NotNull(StandardTerms.Find("2026-11-v3"));
        Assert.NotNull(StandardTerms.Find("2026-11-v2"));
        Assert.NotNull(StandardTerms.Find("2026-11-v1"));
        Assert.Contains("20 MB", StandardTerms.Current.Text);
    }
}
