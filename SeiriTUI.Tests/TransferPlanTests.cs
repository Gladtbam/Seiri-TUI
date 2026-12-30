using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;

namespace SeiriTUI.Tests;

/// <summary>执行前的检查。这里的每一种情况，漏掉都意味着用户丢失文件。</summary>
public class TransferPlanTests
{
    private static MediaFile File(string name, string target, bool assumed = false, bool alternate = false)
    {
        var file = TestFiles.Raw(name);
        file.Preview = new NamePreview(target, EpisodeAssumed: assumed, AlternateVersion: alternate);
        return file;
    }

    private static TransferPlan Plan(TransferMode mode, IEnumerable<MediaFile> files, params string[] onDisk)
    {
        var existing = onDisk.Select(name => Path.GetFullPath(Path.Combine(TestFiles.Root, name))).ToHashSet(PathRules.Comparer);
        return TransferPlan.Create(files, TestFiles.Root, mode, existing.Contains);
    }

    private static (string Name, TransferStatus Status)[] Describe(TransferPlan plan) => [.. plan.Items.Select(item => (item.File.Name, item.Status))];

    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public void FileAlreadyAtItsDestinationIsLeftAlone(TransferMode mode)
        => Plan(mode, [File("a.mkv", "a.mkv")], "a.mkv").Items.Should().ContainSingle().Which.Status.Should().Be(TransferStatus.AlreadyInPlace);

    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public void ExistingTargetIsNeverOverwritten(TransferMode mode)
        => Plan(mode, [File("a.mkv", "b.mkv")], "a.mkv", "b.mkv").Ready.Should().BeEmpty();

    [Fact]
    public void FilesWithTheSameTargetAreAllRejected()
    {
        var plan = Plan(TransferMode.Move, [File("NCOP.mkv", "S01E01.mkv"), File("NCED.mkv", "S01E01.mkv"), File("02.mkv", "S01E02.mkv")]);

        plan.Rejected.Should().HaveCount(2).And.OnlyContain(item => item.Status == TransferStatus.DuplicateTarget);
        plan.Ready.Should().ContainSingle().Which.File.Name.Should().Be("02.mkv");
    }

    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public void AssumedEpisodesGiveWayToTheRecognizedOne(TransferMode mode)
        => Describe(Plan(mode, [File("NCOP.mkv", "S01E01.mkv", assumed: true), File("01.mkv", "S01E01.mkv"), File("12.5.mkv", "S01E01.mkv", assumed: true)]))
            .Should().Equal(("NCOP.mkv", TransferStatus.AssumedEpisodeTaken), ("01.mkv", TransferStatus.Ready), ("12.5.mkv", TransferStatus.AssumedEpisodeTaken));

    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public void DifferentTitleGivesWayToTheSameTitle(TransferMode mode)
    {
        var other = File("b.ass", "S01E01.ass");
        other.Preview = other.Preview with { TitleUnconfirmed = true };
        Describe(Plan(mode, [other, File("a.ass", "S01E01.ass")])).Should().Equal(("b.ass", TransferStatus.TitleTaken), ("a.ass", TransferStatus.Ready));
    }

    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public void AlternateVersionGivesWayToTheRegularEpisode(TransferMode mode)
        => Describe(Plan(mode, [File("23(NC Ver.).mkv", "S01E23.mkv", alternate: true), File("23.mkv", "S01E23.mkv")]))
            .Should().Equal(("23(NC Ver.).mkv", TransferStatus.AlternateVersionTaken), ("23.mkv", TransferStatus.Ready));

    [Fact]
    public void OnlyAlternateVersionStillOutranksAssumedEpisodes()
        => Describe(Plan(TransferMode.Move, [File("01(TV Ver.).mkv", "S01E01.mkv", alternate: true), File("NCOP.mkv", "S01E01.mkv", assumed: true)]))
            .Should().Equal(("01(TV Ver.).mkv", TransferStatus.Ready), ("NCOP.mkv", TransferStatus.AssumedEpisodeTaken));

    /// <summary>只有长版和电视版、没有普通正片时，无法判断该留哪个。</summary>
    [Fact]
    public void TwoAlternateVersionsAreBothRejected()
        => Plan(TransferMode.Move, [File("01(Long Ver.).mkv", "S01E01.mkv", alternate: true), File("01(TV Ver.).mkv", "S01E01.mkv", alternate: true)])
            .Rejected.Should().HaveCount(2).And.OnlyContain(item => item.Status == TransferStatus.DuplicateTarget);

    /// <summary>两个文件都识别为第 1 集时无法判断该留哪个，仍然全部跳过。</summary>
    [Fact]
    public void TwoRecognizedEpisodesAreStillRejectedTogetherWithAssumedOnes()
        => Plan(TransferMode.Move, [File("01.mkv", "S01E01.mkv"), File("01v2.mkv", "S01E01.mkv"), File("NCOP.mkv", "S01E01.mkv", assumed: true)])
            .Rejected.Should().HaveCount(3).And.OnlyContain(item => item.Status == TransferStatus.DuplicateTarget);

    /// <summary>没认出集数的文件正占着目标名：它不会让位，所以第 1 集也不能覆盖上去。</summary>
    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public void RecognizedEpisodeNeverOverwritesAnAssumedFileAlreadyThere(TransferMode mode)
        => Plan(mode, [File("01.mkv", "S01E01.mkv"), File("S01E01.mkv", "S01E01.mkv", assumed: true)], "01.mkv", "S01E01.mkv")
            .Ready.Should().BeEmpty();

    [Fact]
    public void ShiftingEpisodesMovesTheLastFileFirst()
    {
        var plan = Plan(TransferMode.Move, [File("1.mkv", "2.mkv"), File("2.mkv", "3.mkv"), File("3.mkv", "4.mkv")], "1.mkv", "2.mkv", "3.mkv");

        Describe(plan).Should().Equal(("3.mkv", TransferStatus.Ready), ("2.mkv", TransferStatus.Ready), ("1.mkv", TransferStatus.Ready));
    }

    [Fact]
    public void ChainStopsWhenItsEndIsBlocked()
        => Plan(TransferMode.Move, [File("1.mkv", "2.mkv"), File("2.mkv", "3.mkv")], "1.mkv", "2.mkv", "3.mkv")
            .Rejected.Should().HaveCount(2).And.OnlyContain(item => item.Status == TransferStatus.TargetExists);

    [Fact]
    public void SwappedNamesAreRejectedAndFilesWaitingForThemToo()
    {
        var plan = Plan(TransferMode.Move, [File("c.mkv", "a.mkv2"), File("a.mkv", "b.mkv"), File("b.mkv", "a.mkv")], "a.mkv", "b.mkv", "c.mkv");
        plan.Items.Where(item => item.File.Name != "c.mkv").Should().OnlyContain(item => item.Status == TransferStatus.Cycle);
        plan.Ready.Should().ContainSingle().Which.File.Name.Should().Be("c.mkv");
    }

    [Theory]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public void CopiesDoNotFreeTheSourceName(TransferMode mode)
        => Describe(Plan(mode, [File("1.mkv", "2.mkv"), File("2.mkv", "3.mkv")], "1.mkv", "2.mkv"))
            .Should().Equal(("1.mkv", TransferStatus.TargetExists), ("2.mkv", TransferStatus.Ready));

    [Fact]
    public void EveryRejectionHasAReason()
    {
        var file = File("a.mkv", "b.mkv");
        foreach (var status in Enum.GetValues<TransferStatus>())
            (new TransferItem(file, "b.mkv", status).Reason is null).Should().Be(status == TransferStatus.Ready);
    }
}
