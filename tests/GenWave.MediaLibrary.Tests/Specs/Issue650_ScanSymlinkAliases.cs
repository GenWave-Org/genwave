// gh-#650 — The scan lists each physical file once, by its real path.
//
// BDD specification — xUnit. A symlink under Library:MediaRoot that points back into the root used
// to list every file behind it twice (once by the link path, once by the real one). The catalog's
// identity is the path, so the second sighting became a ghost `discovered` row of the same file.
// MediaTreeWalker now skips links into the root, follows links out of it, and never walks a folder
// twice (which also ends symlink loops). A missing root still fails the tick, as before.

using GenWave.MediaLibrary.Scan;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureScanSymlinkAliases
{
    static string Touch(string dir, string name)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, [0x66, 0x4C, 0x61, 0x43]);
        return path;
    }

    static List<string> Walk(string root) => MediaTreeWalker.EnumerateFiles(root).Order(StringComparer.Ordinal).ToList();

    static void WithTempDirs(Action<string, string> body)
    {
        var root = TestMedia.NewTempDir();
        var outside = TestMedia.NewTempDir();
        try { body(root, outside); }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — an alias inside the root is listed once, by its real path
    // ---------------------------------------------------------------------

    public sealed class ScenarioAFolderLinkBackIntoTheRoot
    {
        [Fact]
        public void EachFileBehindItIsListedOnceByItsRealPath() => WithTempDirs((root, _) =>
        {
            // Given root/inner/a.flac and root/link → root/inner
            var real = Touch(Path.Combine(root, "inner"), "a.flac");
            Directory.CreateSymbolicLink(Path.Combine(root, "link"), Path.Combine(root, "inner"));

            // When the root is walked / Then only the real path comes back
            Assert.Equal([real], Walk(root));
        });
    }

    public sealed class ScenarioAFileLinkBackIntoTheRoot
    {
        [Fact]
        public void TheLinkIsSkippedAndTheRealFileIsListed() => WithTempDirs((root, _) =>
        {
            // Given root/a.flac and root/alias.flac → root/a.flac
            var real = Touch(root, "a.flac");
            File.CreateSymbolicLink(Path.Combine(root, "alias.flac"), real);

            Assert.Equal([real], Walk(root));
        });
    }

    // ---------------------------------------------------------------------
    // HAPPY PATH — a link out of the root still works (the only path the root has for it)
    // ---------------------------------------------------------------------

    public sealed class ScenarioAFolderLinkOutOfTheRoot
    {
        [Fact]
        public void ItIsFollowedAndListedByTheLinkPath() => WithTempDirs((root, outside) =>
        {
            // Given outside/b.flac and root/nas → outside, beside root/a.flac
            var local = Touch(root, "a.flac");
            Touch(outside, "b.flac");
            var link = Path.Combine(root, "nas");
            Directory.CreateSymbolicLink(link, outside);

            Assert.Equal([local, Path.Combine(link, "b.flac")], Walk(root));
        });

        [Fact]
        public void AFileLinkOutOfTheRootIsListedByTheLinkPath() => WithTempDirs((root, outside) =>
        {
            var target = Touch(outside, "b.flac");
            var link = Path.Combine(root, "b.flac");
            File.CreateSymbolicLink(link, target);

            Assert.Equal([link], Walk(root));
        });
    }

    // ---------------------------------------------------------------------
    // SAD PATH — loops end, two links to one outside folder list it once, dangling links are skipped
    // ---------------------------------------------------------------------

    public sealed class ScenarioLinksThatWouldRepeatOrLoop
    {
        [Fact]
        public void ALoopBackToAnOutsideFolderEnds() => WithTempDirs((root, outside) =>
        {
            // Given root/nas → outside, and outside/again → outside (a loop)
            Touch(outside, "b.flac");
            var link = Path.Combine(root, "nas");
            Directory.CreateSymbolicLink(link, outside);
            Directory.CreateSymbolicLink(Path.Combine(outside, "again"), outside);

            Assert.Equal([Path.Combine(link, "b.flac")], Walk(root));
        });

        [Fact]
        public void TwoLinksToOneOutsideFolderListItOnce() => WithTempDirs((root, outside) =>
        {
            Touch(outside, "b.flac");
            Directory.CreateSymbolicLink(Path.Combine(root, "nas1"), outside);
            Directory.CreateSymbolicLink(Path.Combine(root, "nas2"), outside);

            Assert.Single(Walk(root));
        });

        [Fact]
        public void ADanglingLinkIsSkipped() => WithTempDirs((root, outside) =>
        {
            var real = Touch(root, "a.flac");
            File.CreateSymbolicLink(Path.Combine(root, "gone.flac"), Path.Combine(outside, "missing.flac"));
            Directory.CreateSymbolicLink(Path.Combine(root, "gone"), Path.Combine(outside, "missing-dir"));

            Assert.Equal([real], Walk(root));
        });
    }

    // ---------------------------------------------------------------------
    // SAD PATH — a missing root still fails the tick (a mount outage never reads as "all gone")
    // ---------------------------------------------------------------------

    public sealed class ScenarioTheRootIsMissing
    {
        [Fact]
        public void TheWalkThrows()
        {
            var missing = Path.Combine(Path.GetTempPath(), $"gw650-missing-{Guid.NewGuid():N}");
            Assert.Throws<DirectoryNotFoundException>(() => Walk(missing));
        }
    }

    // ---------------------------------------------------------------------
    // WIRE — a scan tick over an alias adds one row, not a ghost pair
    // ---------------------------------------------------------------------

    [Collection(DatabaseCollection.Name)]
    [Trait("Category", "Integration")]
    public sealed class ScenarioAScanTickOverAnAlias(DatabaseFixture db)
    {
        [Fact]
        public async Task OneRowIsDiscoveredForOnePhysicalFile()
        {
            await db.ResetAsync();
            var repo = Harness.Repo(db);
            var root = TestMedia.NewTempDir();
            try
            {
                // Given root/inner/a.flac and root/link → root/inner
                Touch(Path.Combine(root, "inner"), "a.flac");
                Directory.CreateSymbolicLink(Path.Combine(root, "link"), Path.Combine(root, "inner"));

                // When one scan tick runs
                var (scan, queue) = Harness.Scanner(repo, root);
                await scan.ScanOnceAsync(CancellationToken.None);

                // Then exactly one row was discovered
                Assert.Single(Harness.DrainIds(queue));
            }
            finally { Directory.Delete(root, recursive: true); }
        }
    }
}
