using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace LocalRag.Services;

/// <summary>Reads a PDF and cuts its text into small overlapping pieces.</summary>
public static partial class PdfChunker
{
    private const int ChunkSize = 1000;   // characters per chunk
    private const int Overlap = 150;      // characters repeated in the next chunk, so sentences aren't lost at a cut

    public static List<(int Page, string Text)> Read(byte[] pdf)
    {
        var chunks = new List<(int, string)>();
        using var document = PdfDocument.Open(pdf);
        foreach (var page in document.GetPages())
        {
            var text = Whitespace().Replace(ContentOrderTextExtractor.GetText(page), " ").Trim();
            chunks.AddRange(Split(text).Select(chunk => (page.Number, chunk)));
        }
        return chunks;
    }

    public static IEnumerable<string> Split(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = Math.Min(start + ChunkSize, text.Length);
            if (end < text.Length)
            {
                // Prefer to cut at a space, so words stay whole.
                var space = text.LastIndexOf(' ', end - 1, ChunkSize / 2);
                if (space > start) end = space;
            }

            yield return text[start..end].Trim();
            if (end == text.Length) yield break;
            start = end - Overlap;
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
