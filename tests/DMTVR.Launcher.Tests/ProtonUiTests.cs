using System.Text.RegularExpressions;

namespace DMTVR.Launcher.Tests;

/// <summary>
/// Wine / Proton (Steam Deck) has no Windows fonts: the owner's Deck showed every icon as an empty box (2026-12-09).
/// The UI may only use the fonts it ships, and icons are drawn paths, never icon-font characters.
/// </summary>
public class ProtonUiTests
{
    static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DMTVR.Launcher.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DMTVR.Launcher.App");
    }

    static IEnumerable<string> UiFiles() => Directory.EnumerateFiles(AppDir(), "*.xaml", SearchOption.AllDirectories)
        .Concat(Directory.EnumerateFiles(Path.Combine(AppDir(), "Views"), "*.cs"))
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void No_windows_only_fonts_or_icon_font_glyphs()
    {
        var bad = new Regex(@"Segoe|Bahnschrift|Cascadia|Consolas|&#xE[0-9A-F]{3};|[\uE700-\uF8FF]");
        // Comments may name the old fonts; XAML comments are blanked (keeping line numbers), C# comment lines skipped.
        var xamlComment = new Regex(@"<!--.*?-->", RegexOptions.Singleline);
        var hits = UiFiles().SelectMany(f => xamlComment.Replace(File.ReadAllText(f), m => new string('\n', m.Value.Count(c => c == '\n')))
                .Split('\n').Select((l, i) => (f, i, l)))
            .Where(x => !x.l.TrimStart().StartsWith("//") && bad.IsMatch(x.l)).Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}: {x.l.Trim()}").ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void Bundled_fonts_ship_with_their_licences()
    {
        var fonts = Path.Combine(AppDir(), "Fonts");
        foreach (var f in new[] { "selawk.ttf", "selawkb.ttf", "selawksb.ttf", "BarlowSemiCondensed-Bold.ttf", "BarlowSemiCondensed-SemiBold.ttf",
                                   "OFL-Selawik.txt", "OFL-BarlowSemiCondensed.txt" })
            Assert.True(File.Exists(Path.Combine(fonts, f)), f);
        var csproj = File.ReadAllText(Path.Combine(AppDir(), "DMTVR.Launcher.App.csproj"));
        Assert.Contains(@"<Resource Include=""Fonts\*.ttf"" />", csproj);
    }
}
