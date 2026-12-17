using Nebula.Core.Safety;

namespace Nebula.Agent.Test.Safety;

public sealed class PathContainmentTest : IDisposable
{
    private readonly string workspace = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"nebula-ws-{Guid.NewGuid():N}")).FullName;
    private readonly string outside = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"nebula-out-{Guid.NewGuid():N}")).FullName;

    [Fact]
    public void is_under_must_allow_child_inside_root()
    {
        Assert.True(PathContainment.IsUnder(
            Path.Combine(workspace, "sub", "file.txt"),
            workspace));
    }

    [Fact]
    public void is_under_must_allow_root_itself()
    {
        Assert.True(PathContainment.IsUnder(workspace, workspace));
    }

    [Fact]
    public void is_under_must_block_dotdot_escape()
    {
        Assert.False(PathContainment.IsUnder(
            Path.Combine(workspace, "..", "escape.txt"),
            workspace));
    }

    [Fact]
    public void is_under_must_block_absolute_outside_path()
    {
        Assert.False(PathContainment.IsUnder(outside, workspace));
    }

    [Fact]
    public void is_under_must_reject_null_or_empty()
    {
        Assert.False(PathContainment.IsUnder(string.Empty, workspace));
        Assert.False(PathContainment.IsUnder(workspace, string.Empty));
    }

    [Fact]
    public void is_under_must_block_symlink_escaping_workspace()
    {
        var link = Path.Combine(workspace, "evil-link");
        File.CreateSymbolicLink(link, Path.Combine(outside, "secret.txt"));

        Assert.False(PathContainment.IsUnder(link, workspace));
    }

    [Fact]
    public void is_under_must_allow_symlink_pointing_inside_workspace()
    {
        var target = Path.Combine(workspace, "real.txt");
        File.WriteAllText(target, "data");
        var link = Path.Combine(workspace, "good-link");
        File.CreateSymbolicLink(link, target);

        Assert.True(PathContainment.IsUnder(link, workspace));
    }

    [Fact]
    public void is_under_must_block_symlinked_directory_escaping_workspace()
    {
        var linkDir = Path.Combine(workspace, "evil-dir");
        Directory.CreateSymbolicLink(linkDir, outside);

        Assert.False(PathContainment.IsUnder(
            Path.Combine(linkDir, "file.txt"),
            workspace));
    }

    [Fact]
    public void is_under_must_resolve_symlink_before_existing_nested_directory()
    {
        Directory.CreateDirectory(Path.Combine(outside, "existing", "nested"));
        var linkDir = Path.Combine(workspace, "linked");
        Directory.CreateSymbolicLink(linkDir, outside);

        Assert.False(PathContainment.IsUnder(
            Path.Combine(linkDir, "existing", "nested", "new-file.txt"),
            workspace));
    }

    [Fact]
    public void is_under_must_fail_closed_when_symlink_depth_exceeds_limit()
    {
        var realDirectory = Directory.CreateDirectory(Path.Combine(workspace, "real")).FullName;
        var target = realDirectory;
        for (var index = 0; index < 9; index++)
        {
            var link = Path.Combine(workspace, $"link-{index}");
            Directory.CreateSymbolicLink(link, target);
            target = link;
        }

        Assert.False(PathContainment.IsUnder(
            Path.Combine(target, "new-file.txt"),
            workspace));
    }

    [Fact]
    public void is_under_must_allow_symlink_depth_at_limit()
    {
        var realDirectory = Directory.CreateDirectory(Path.Combine(workspace, "real-at-limit")).FullName;
        var target = realDirectory;
        for (var index = 0; index < 8; index++)
        {
            var link = Path.Combine(workspace, $"allowed-link-{index}");
            Directory.CreateSymbolicLink(link, target);
            target = link;
        }

        Assert.True(PathContainment.IsUnder(
            Path.Combine(target, "new-file.txt"),
            workspace));
    }

    [Fact]
    public void is_under_must_resolve_dangling_symlink_target()
    {
        var link = Path.Combine(workspace, "dangling-link");
        File.CreateSymbolicLink(link, Path.Combine(outside, "missing-target"));

        Assert.False(PathContainment.IsUnder(
            Path.Combine(link, "child.txt"),
            workspace));
    }

    [Fact]
    public void is_under_must_resolve_symlinked_root()
    {
        var realRoot = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"nebula-real-{Guid.NewGuid():N}")).FullName;
        var linkRoot = Path.Combine(
            Path.GetTempPath(),
            $"nebula-link-{Guid.NewGuid():N}");
        Directory.CreateSymbolicLink(linkRoot, realRoot);
        try
        {
            Assert.True(PathContainment.IsUnder(
                Path.Combine(linkRoot, "sub", "file.txt"),
                linkRoot));
            Assert.True(PathContainment.IsUnder(linkRoot, linkRoot));
        }
        finally
        {
            Directory.Delete(linkRoot);
            Directory.Delete(realRoot, recursive: true);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(workspace, recursive: true); } catch { }
        try { Directory.Delete(outside, recursive: true); } catch { }
    }
}
