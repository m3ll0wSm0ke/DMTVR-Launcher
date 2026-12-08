using System.Text.RegularExpressions;

namespace DMTVR.Launcher.Core.Releases;

public enum NoteKind { Heading, Bullet, Paragraph }

public sealed record NoteLine(NoteKind Kind, string Text);

/// <summary>
/// Turns a release description (GitHub Markdown) into simple display lines: headings, bullets and paragraphs,
/// with Markdown punctuation removed. Nothing in the notes is ever executed or loaded (no images, no HTML).
/// </summary>
public static partial class ReleaseNotes
{
    public static List<NoteLine> Parse(string? markdown, int maxLines = 200)
    {
        var lines = new List<NoteLine>();
        if (string.IsNullOrWhiteSpace(markdown)) return lines;
        var para = new List<string>();
        void Flush() { if (para.Count > 0) { lines.Add(new(NoteKind.Paragraph, string.Join(' ', para))); para.Clear(); } }

        foreach (var raw in markdown.Replace("\r", "").Split('\n'))
        {
            if (lines.Count >= maxLines) break;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("<!--") || line.StartsWith("```") || HorizontalRule().IsMatch(line)) { Flush(); continue; }
            var h = Heading().Match(line);
            if (h.Success) { Flush(); lines.Add(new(NoteKind.Heading, Clean(h.Groups[1].Value))); continue; }
            var b = Bullet().Match(line);
            if (b.Success) { Flush(); lines.Add(new(NoteKind.Bullet, Clean(b.Groups[1].Value))); continue; }
            para.Add(Clean(line));
        }
        Flush();
        return lines.Where(l => l.Text.Length > 0).ToList();
    }

    static string Clean(string s)
    {
        s = Link().Replace(s, "$1");             // [text](url) -> text
        s = Image().Replace(s, "");
        s = Html().Replace(s, "");
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        return s.Trim();
    }

    [GeneratedRegex(@"^#{1,6}\s+(.*)$")] private static partial Regex Heading();
    [GeneratedRegex(@"^(?:[-*+]|\d+[.)])\s+(.*)$")] private static partial Regex Bullet();
    [GeneratedRegex(@"^(?:-{3,}|\*{3,}|_{3,})$")] private static partial Regex HorizontalRule();
    [GeneratedRegex(@"(?<!!)\[([^\]]*)\]\([^)]*\)")] private static partial Regex Link();
    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")] private static partial Regex Image();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Html();
}
