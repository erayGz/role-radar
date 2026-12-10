using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace JobRadar.Services;

public static class ResumeReader
{
    public const int MaximumSize = 3 * 1024 * 1024;
    public const int MaximumText = 24_000;

    public static async Task<string> ReadAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length is <= 0 or > MaximumSize)
        {
            throw new InvalidDataException("Choose a CV file between 1 byte and 3 MB.");
        }

        await using var stream = file.OpenReadStream();
        return Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".pdf" => ReadPdf(stream, cancellationToken),
            ".docx" => ReadWord(stream),
            ".txt" => await ReadTextAsync(stream, cancellationToken),
            _ => throw new InvalidDataException("Choose a PDF, DOCX, or TXT file.")
        };
    }

    private static string ReadPdf(Stream stream, CancellationToken cancellationToken)
    {
        using var document = PdfDocument.Open(stream);
        if (document.NumberOfPages > 12)
        {
            throw new InvalidDataException("Upload a PDF CV with at most 12 pages.");
        }

        var result = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.AppendLine(ContentOrderTextExtractor.GetText(page));
            if (result.Length >= MaximumText) break;
        }
        return result.ToString(0, Math.Min(result.Length, MaximumText));
    }

    private static string ReadWord(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = archive.GetEntry("word/document.xml");
        if (entry is null || entry.Length > 4_000_000)
        {
            throw new InvalidDataException("This DOCX does not contain a readable Word document.");
        }

        using var content = entry.Open();
        using var reader = XmlReader.Create(content, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 4_000_000
        });
        var document = XDocument.Load(reader);
        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var result = new StringBuilder();
        foreach (var paragraph in document.Descendants(word + "p"))
        {
            foreach (var run in paragraph.Descendants(word + "t"))
            {
                result.Append(run.Value);
            }
            result.AppendLine();
            if (result.Length >= MaximumText) break;
        }
        return result.ToString(0, Math.Min(result.Length, MaximumText));
    }

    private static async Task<string> ReadTextAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        var text = new char[MaximumText];
        var length = await reader.ReadBlockAsync(text, cancellationToken);
        return new string(text, 0, length);
    }
}
