using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// How a bundled widget reaches the user's folder, and what happens to it on the next
/// update.
///
/// These exist because the rule used to be one line — skip the folder if it exists — and it
/// cost most of a day. A fix to the usage widget was written, committed, and never ran:
/// the folder existed, so nothing was copied, and the bug kept reproducing against a source
/// file that no longer contained it. Two of the cases below would have caught that in a
/// second, and the fourth is the reason the old rule existed at all.
/// </summary>
public class WidgetInstallTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "cutout-install-" + Guid.NewGuid().ToString("n")[..8]);

    private string Bundled => Path.Combine(_root, "bundled");
    private string AppData => Path.Combine(_root, "appdata");
    private string Installed(string file) => Path.Combine(AppData, "widgets", "demo", file);

    public WidgetInstallTests() => Directory.CreateDirectory(Path.Combine(Bundled, "demo"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* a temp folder */ }
    }

    /// <summary>Writes what the app ships, standing in for a new build.</summary>
    private void Ship(string file, string contents) =>
        File.WriteAllText(Path.Combine(Bundled, "demo", file), contents);

    private void Install() => new WidgetRegistry(AppData).InstallBundledWidgets(Bundled);

    [Fact]
    public void FirstRunCopiesTheWidgetIn()
    {
        Ship("widget.js", "v1");
        Install();

        Assert.Equal("v1", File.ReadAllText(Installed("widget.js")));
    }

    /// <summary>
    /// The case that was broken. A contributor edits the repo, rebuilds, restarts, and has
    /// to see their change — otherwise they are debugging a file that is not running.
    /// </summary>
    [Fact]
    public void AnUntouchedFileIsUpdatedByTheNextVersion()
    {
        Ship("widget.js", "v1");
        Install();

        Ship("widget.js", "v2");
        Install();

        Assert.Equal("v2", File.ReadAllText(Installed("widget.js")));
    }

    /// <summary>
    /// A folder installed before any of this was recorded has no entry for its files, and
    /// has to start receiving updates. Being byte-identical to what is bundled is what
    /// proves nobody has touched it, so the run that sees them agree claims the file and
    /// every run after that treats it normally.
    /// </summary>
    [Fact]
    public void AnUnrecordedFileIsClaimedOnceItMatchesTheBundle()
    {
        Ship("widget.js", "v1");

        // Installed by hand, exactly as shipped, with nothing written down about it.
        Directory.CreateDirectory(Path.GetDirectoryName(Installed("widget.js"))!);
        File.WriteAllText(Installed("widget.js"), "v1");

        Install();                     // claims it: identical to the bundle
        Ship("widget.js", "v2");
        Install();                     // and now updates it

        Assert.Equal("v2", File.ReadAllText(Installed("widget.js")));
    }

    /// <summary>
    /// The limit of what provenance can know, pinned deliberately.
    ///
    /// With no record, a file holding an older shipped version is indistinguishable from one
    /// the user rewrote — both simply differ from what is bundled now. Guessing wrong in the
    /// permissive direction destroys the user's work, so it guesses the other way and says so
    /// in the log. The cost is one missed update for a folder that predates the record; the
    /// alternative cost is somebody's customised widget silently reverting.
    /// </summary>
    [Fact]
    public void AnUnrecordedFileThatDiffersIsTreatedAsTheUsers()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Installed("widget.js"))!);
        File.WriteAllText(Installed("widget.js"), "could be theirs, could be v1");

        Ship("widget.js", "v2");
        Install();

        Assert.Equal("could be theirs, could be v1", File.ReadAllText(Installed("widget.js")));
    }

    /// <summary>
    /// The reason the old rule existed, and it still holds. Editing a widget is most of the
    /// point of them being HTML, and an update must never take that away.
    /// </summary>
    [Fact]
    public void AnEditedFileSurvivesTheNextVersion()
    {
        Ship("widget.js", "v1");
        Install();

        File.WriteAllText(Installed("widget.js"), "mine");

        Ship("widget.js", "v2");
        Install();

        Assert.Equal("mine", File.ReadAllText(Installed("widget.js")));
    }

    /// <summary>
    /// And it keeps surviving. A single-pass check would leave the edit alone once and then
    /// overwrite it on the run after, because by then the recorded hash and the file agree.
    /// </summary>
    [Fact]
    public void AnEditedFileKeepsSurvivingOnEveryLaterRun()
    {
        Ship("widget.js", "v1");
        Install();

        File.WriteAllText(Installed("widget.js"), "mine");

        Ship("widget.js", "v2");
        Install();
        Install();
        Install();

        Assert.Equal("mine", File.ReadAllText(Installed("widget.js")));
    }

    /// <summary>
    /// An edit to one file does not freeze the rest of the widget. This is the shape the old
    /// rule got wrong at folder granularity: one customised stylesheet stopped every other
    /// file in the folder from ever updating again.
    /// </summary>
    [Fact]
    public void OneEditedFileDoesNotHoldBackTheOthers()
    {
        Ship("widget.js", "v1");
        Ship("widget.css", "css1");
        Install();

        File.WriteAllText(Installed("widget.css"), "my css");

        Ship("widget.js", "v2");
        Ship("widget.css", "css2");
        Install();

        Assert.Equal("v2", File.ReadAllText(Installed("widget.js")));
        Assert.Equal("my css", File.ReadAllText(Installed("widget.css")));
    }

    /// <summary>A file the user added is theirs, and nothing here has an opinion about it.</summary>
    [Fact]
    public void FilesTheUserAddedAreLeftAlone()
    {
        Ship("widget.js", "v1");
        Install();

        File.WriteAllText(Installed("extra.js"), "theirs");
        Install();

        Assert.Equal("theirs", File.ReadAllText(Installed("extra.js")));
    }

    /// <summary>
    /// Provenance is bookkeeping, not widget content, so it stays out of the folders the
    /// content server can reach.
    /// </summary>
    [Fact]
    public void TheRecordIsNotWrittenIntoAWidgetFolder()
    {
        Ship("widget.js", "v1");
        Install();

        Assert.True(File.Exists(Path.Combine(AppData, "widgets", ".shipped.json")));
        Assert.False(File.Exists(Installed(".shipped.json")));
    }

    /// <summary>An unreadable record must not overwrite anything, and must not crash.</summary>
    [Fact]
    public void ACorruptRecordLeavesEveryEditedFileAlone()
    {
        Ship("widget.js", "v1");
        Install();

        File.WriteAllText(Installed("widget.js"), "mine");
        File.WriteAllText(Path.Combine(AppData, "widgets", ".shipped.json"), "{ not json");

        Ship("widget.js", "v2");
        Install();

        Assert.Equal("mine", File.ReadAllText(Installed("widget.js")));
    }
}
