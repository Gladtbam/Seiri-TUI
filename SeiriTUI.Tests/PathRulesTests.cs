using FluentAssertions;
using SeiriTUI.Services;

namespace SeiriTUI.Tests;

public class PathRulesTests
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Fact]
    public void ExpandsTheHomeDirectory()
    {
        PathRules.Expand(" ~ ").Should().Be(Path.GetFullPath(Home));
        PathRules.Expand("~/Downloads").Should().Be(Path.Combine(Home, "Downloads"));
        PathRules.Expand("  ").Should().BeEmpty();
    }

    [Theory]
    [InlineData("D:\\My Show\"", @"D:\My Show")] // PowerShell 5 传入 "D:\My Show\" 的结果
    [InlineData("\"D:\\My Show\"", @"D:\My Show")]
    [InlineData(@"D:/番剧\第一季", @"D:\番剧\第一季")]
    public void CleansUpWindowsPaths(string path, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 有盘符");
        PathRules.Expand(path).Should().Be(expected);
        PathRules.Expand(@"~\Downloads").Should().Be(Path.Combine(Home, "Downloads"));
    }
}
