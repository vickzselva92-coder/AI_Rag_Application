using System.Text.RegularExpressions;

namespace LocalRag.Services;

/// <summary>A piece of an answer: plain text, or a citation when Number is set.</summary>
public record AnswerPart(string Text, int? Number = null);

/// <summary>Finds source numbers such as [1] or [1, 3] in an answer.</summary>
public static partial class Citations
{
    public static List<AnswerPart> Split(string answer, int sourceCount)
    {
        var parts = new List<AnswerPart>();
        var last = 0;
        foreach (Match match in Marker().Matches(answer))
        {
            var numbers = match.Groups[1].Value.Split(',')
                .Select(n => int.TryParse(n, out var number) ? number : 0)
                .ToList();

            // A number we never sent was made up by the model, so leave it as plain text.
            if (numbers.Any(n => n < 1 || n > sourceCount)) continue;

            if (match.Index > last) parts.Add(new(answer[last..match.Index]));
            parts.AddRange(numbers.Select(n => new AnswerPart($"[{n}]", n)));
            last = match.Index + match.Length;
        }

        if (last < answer.Length) parts.Add(new(answer[last..]));
        return parts;
    }

    [GeneratedRegex(@"\[(?:source\s*)?(\d+(?:\s*,\s*\d+)*)\]", RegexOptions.IgnoreCase)]
    private static partial Regex Marker();
}
