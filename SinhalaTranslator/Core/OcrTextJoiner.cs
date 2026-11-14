using System.Text;

namespace SinhalaTranslator.Core;

/// <summary>One line recognised by OCR and where it sits vertically (pixels).</summary>
public readonly record struct RecognizedLine(string Text, double Top, double Height);

/// <summary>
/// Joins OCR lines back into paragraphs: lines of a paragraph become one sentence flow,
/// a larger vertical gap starts a new paragraph, and words hyphenated across lines are rejoined.
/// </summary>
public static class OcrTextJoiner
{
    public static string Join(IReadOnlyList<RecognizedLine> lines)
    {
        var usable = lines.Where(l => !string.IsNullOrWhiteSpace(l.Text)).ToList();
        if (usable.Count == 0) return string.Empty;

        var heights = usable.Select(l => l.Height).Where(h => h > 0).OrderBy(h => h).ToList();
        var typicalHeight = heights.Count > 0 ? heights[heights.Count / 2] : 0;

        var sb = new StringBuilder();
        RecognizedLine? previous = null;

        foreach (var line in usable)
        {
            var text = line.Text.Trim();
            if (previous is null)
            {
                sb.Append(text);
            }
            else
            {
                var prev = previous.Value;
                var gap = line.Top - (prev.Top + prev.Height);
                var newParagraph = typicalHeight > 0 && gap > typicalHeight * 0.8;

                if (newParagraph)
                {
                    sb.Append("\n\n").Append(text);
                }
                else if (EndsWithSplitWord(sb) && text.Length > 0 && char.IsLower(text[0]))
                {
                    sb.Length -= 1;           // drop the hyphen: "control-" + "ler" -> "controller"
                    sb.Append(text);
                }
                else
                {
                    sb.Append(' ').Append(text);
                }
            }
            previous = line;
        }

        return sb.ToString();
    }

    private static bool EndsWithSplitWord(StringBuilder sb) =>
        sb.Length >= 2 && sb[^1] == '-' && char.IsLetter(sb[^2]);
}
