using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;

namespace SeiriTUI.Tests;

/// <summary>执行前的检查。这里的每一种情况，漏掉都意味着用户丢失文件。</summary>
public class TransferPlanTests
{
    private static MediaFile File(string name, string target)
    {
        var file = TestFiles.Raw(name);
        file.Preview = new NamePreview(target);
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
