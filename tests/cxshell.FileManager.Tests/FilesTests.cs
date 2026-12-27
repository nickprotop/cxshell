using SharpConsoleUI;
using SharpConsoleUI.Controls;
using SharpConsoleUI.Drivers;
using SharpConsoleUI.Parsing;

namespace cxshell.FileManager.Tests;

public class FilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("files-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Make(string name, string content = "x")
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private Window Open(int width = 120, int height = 40) =>
        FileManagerWindow.CreateWindow(new ConsoleWindowSystem(new HeadlessConsoleDriver(width, height)), _dir);

    private static List<string> Names(Window w) =>
        w.FindControl<TableControl>("fileTable")!.Rows.Select(r => MarkupParser.Remove(r.Cells[0])).ToList();

    [Theory]
    [InlineData("photo[1].jpg")]
    [InlineData("[red]alert.txt")]
    [InlineData("a[b.txt")]
    public void AName_IsShownAsItIs(string name)
    {
        Make(name);
        Assert.EndsWith(" " + name, Assert.Single(Names(Open())));
    }

    [Fact]
    public void EveryFileIsListed_AndHiddenFoldersDoNotPushOutTheOthers()
    {
        for (var i = 0; i < 60; i++) Directory.CreateDirectory(Path.Combine(_dir, $".hidden{i}"));
        Directory.CreateDirectory(Path.Combine(_dir, "Documents"));
        for (var i = 0; i < 130; i++) Make($"f{i}.txt");

        var window = Open();

        Assert.Equal(191, Names(window).Count);
        var tree = window.FindControl<TreeControl>("dirTree")!;
        Assert.Equal("Documents", MarkupParser.Remove(Assert.Single(tree.RootNodes[0].Children).Text));
    }

    [Fact]
    public void ALinkWhoseTargetIsGone_DoesNotHideTheOtherFiles()
    {
        if (OperatingSystem.IsWindows()) return;
        File.CreateSymbolicLink(Path.Combine(_dir, "broken"), "/nonexistent");
        Make("z.txt");
        Assert.Equal(2, Names(Open()).Count);
    }

    [Fact]
    public void OnASmallTerminal_TheWindowFits()
    {
        var window = Open(80, 24);
        Assert.True(window.Width <= 80);
        Assert.True(window.Height <= 24);
    }

    [Fact]
    public void Copy_NeverReplacesAFile()
    {
        var file = Make("a.txt", "first");
        Assert.Equal("a (2).txt", Path.GetFileName(FileOperations.CopyInto(file, _dir)));
        Assert.Equal("a (3).txt", Path.GetFileName(FileOperations.CopyInto(file, _dir)));
        Assert.Equal(".bashrc (2)", Path.GetFileName(FileOperations.CopyInto(Make(".bashrc"), _dir)));
        Assert.Equal("first", File.ReadAllText(file));
    }

    [Fact]
    public void AFolder_IsCopiedWithItsContent_AndLinksStayLinks()
    {
        if (OperatingSystem.IsWindows()) return;
        Make("src/sub/a.txt", "hello");
        File.CreateSymbolicLink(Path.Combine(_dir, "src", "up"), ".."); // following it would never end
        var to = Directory.CreateDirectory(Path.Combine(_dir, "to")).FullName;

        var copy = FileOperations.CopyInto(Path.Combine(_dir, "src"), to);

        Assert.Equal("hello", File.ReadAllText(Path.Combine(copy, "sub", "a.txt")));
        Assert.Equal("..", new FileInfo(Path.Combine(copy, "up")).LinkTarget);
    }

    [Fact]
    public void AFolder_DoesNotGoIntoItself()
    {
        Make("src/a.txt");
        var inside = Directory.CreateDirectory(Path.Combine(_dir, "src", "inside")).FullName;
        var src = Path.Combine(_dir, "src");

        Assert.Throws<IOException>(() => FileOperations.CopyInto(src, inside));
        Assert.Throws<IOException>(() => FileOperations.Move(src, Path.Combine(inside, "src")));
        Assert.Empty(Directory.GetFileSystemEntries(inside));
        Assert.True(File.Exists(Path.Combine(src, "a.txt")));
    }

    [Fact]
    public void ACancelledCopy_LeavesNothingBehind()
    {
        Make("src/a.txt");
        var to = Directory.CreateDirectory(Path.Combine(_dir, "to")).FullName;
        Assert.ThrowsAny<OperationCanceledException>(() =>
            FileOperations.CopyInto(Path.Combine(_dir, "src"), to, new CancellationToken(canceled: true)));
        Assert.Empty(Directory.GetFileSystemEntries(to));
    }

    [Fact]
    public void MoveAndRename_NeverReplaceAFile()
    {
        var a = Make("a.txt", "a");
        var b = Make("b.txt", "b");
        Assert.Throws<IOException>(() => FileOperations.RenameFile(a, "b.txt"));
        Assert.Throws<IOException>(() => FileOperations.Move(a, b));
        Assert.Equal("b", File.ReadAllText(b));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("sub/name")]
    public void ANameThatIsNotAName_IsRefused(string name) =>
        Assert.Throws<IOException>(() => FileOperations.RenameFile(Make("a.txt"), name));

    [Fact]
    public void DeletingALink_KeepsWhatItPointsTo()
    {
        if (OperatingSystem.IsWindows()) return;
        Make("real/a.txt");
        var link = Path.Combine(_dir, "link");
        File.CreateSymbolicLink(link, Path.Combine(_dir, "real"));
        var broken = Path.Combine(_dir, "broken");
        File.CreateSymbolicLink(broken, "/nonexistent");

        FileOperations.DeleteFile(link);
        FileOperations.DeleteFile(broken);

        Assert.True(File.Exists(Path.Combine(_dir, "real", "a.txt")));
        Assert.False(FileOperations.Exists(link));
        Assert.False(FileOperations.Exists(broken));
    }

    [Fact]
    public void AProgram_DoesNotLookLikeText()
    {
        Assert.True(FileOperations.LooksLikeText(Make("a.txt", "héllo\n")));
        Assert.True(FileOperations.LooksLikeText(Make("empty", "")));
        Assert.False(FileOperations.LooksLikeText(Make("prog", "ELF\0\0")));
    }

    [Fact]
    public void ADestination_CanBeRelativeOrFromHome()
    {
        var docs = Directory.CreateDirectory(Path.Combine(_dir, "Docs")).FullName;
        Assert.Equal(docs, FileOperations.ResolveFolder(_dir, "Docs"));
        Assert.Equal(docs, FileOperations.ResolveFolder("/", docs));
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), FileOperations.ResolveFolder(_dir, "~"));
        Assert.Throws<IOException>(() => FileOperations.ResolveFolder(_dir, "nowhere"));
    }
}
