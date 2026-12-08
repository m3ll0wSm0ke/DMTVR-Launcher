using DMTVR.Launcher.Core.Install;

namespace DMTVR.Launcher.Tests;

public class PathGuardTests
{
    [Theory]
    [InlineData("DMTVR.exe")]
    [InlineData("DMTVR_Data/Managed/Assembly-CSharp.dll")]
    [InlineData(@"DMTVR_Data\UWB\libcef.dll")]
    [InlineData("MonoBleedingEdge/etc/mono/config")]
    public void Accepts_plain_relative_paths(string p) => Assert.True(PathGuard.IsSafeRelativePath(p));

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData(@"..\evil.dll")]
    [InlineData("DMTVR_Data/../../evil.dll")]
    [InlineData("/etc/passwd")]
    [InlineData(@"\Windows\System32\x.dll")]
    [InlineData(@"C:\Windows\x.dll")]
    [InlineData("C:x.dll")]
    [InlineData(@"\\server\share\x")]
    [InlineData("file.txt:stream")]
    [InlineData("a//b")]
    [InlineData("./a")]
    [InlineData("dir/")]
    [InlineData("trailing.")]
    [InlineData("CON")]
    [InlineData("data/nul.txt")]
    [InlineData("COM1.log")]
    [InlineData("")]
    [InlineData(" ")]
    public void Rejects_paths_that_could_escape_or_alias(string p) => Assert.False(PathGuard.IsSafeRelativePath(p));

    [Fact]
    public void ResolveUnder_stays_inside_the_root()
    {
        using var t = new TempDir();
        var full = PathGuard.ResolveUnder(t.Path, "DMTVR_Data/x.bin");
        Assert.StartsWith(Path.GetFullPath(t.Path), full);
        Assert.Throws<InvalidDataException>(() => PathGuard.ResolveUnder(t.Path, "../x.bin"));
        Assert.Throws<InvalidDataException>(() => PathGuard.ResolveUnder(t.Path, @"C:\x.bin"));
    }

    [Fact]
    public void Install_folder_rules()
    {
        Assert.True(PathGuard.IsUsableInstallDirectory(@"E:\Games\D.M.TVR", out _));
        Assert.False(PathGuard.IsUsableInstallDirectory(@"E:\", out _));
        Assert.False(PathGuard.IsUsableInstallDirectory(@"Games\D.M.TVR", out _));
        Assert.False(PathGuard.IsUsableInstallDirectory(@"\\server\share\game", out _));
        Assert.False(PathGuard.IsUsableInstallDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "D.M.TVR"), out var why));
        Assert.Contains("administrator", why);
    }
}
