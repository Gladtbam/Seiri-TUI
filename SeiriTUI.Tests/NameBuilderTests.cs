using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;
using static SeiriTUI.Tests.TestFiles;

namespace SeiriTUI.Tests;

public class NameBuilderTests
{
    private static readonly MediaTags FullTags = new()
    {
        ShowName = "ShowName", Season = 1, Episode = 1, Quality = "BDRip", Resolution = "1080p", AudioCodec = "AAC",
        AudioChannel = "2.0", VideoCodec = "x265", BitDepth = "10bit", ReleaseGroup = "ReleaseGroup"
    };

    // ---------- 标签组装 ----------

    [Fact]
    public void AssemblesAllTags()
        => NameOf(Raw("a.mkv", FullTags)).Should().Be("ShowName - S01E01 - [BDRip-1080p][AAC 2.0][x265 10bit]-ReleaseGroup.mkv");

    [Fact]
    public void OmitsMissingTags()
    {
        var tags = FullTags with { AudioCodec = null, AudioChannel = null, ReleaseGroup = null };
        NameOf(Raw("a.mkv", tags)).Should().Be("ShowName - S01E01 - [BDRip-1080p][x265 10bit].mkv");
        NameOf(Raw("a.mkv", new MediaTags { ShowName = "Show", Episode = 1 })).Should().Be("Show - S01E01.mkv");
    }

    [Fact]
    public void WritesEpisodeRange()
        => NameOf(Raw("a.mkv", FullTags with { EpisodeEnd = 3 })).Should().Be("ShowName - S01E01-E03 - [BDRip-1080p][AAC 2.0][x265 10bit]-ReleaseGroup.mkv");

    [Fact]
    public void MovieNameHasNoSeasonOrEpisode()
        => NameOf(Parsed("Toy.Story.3.1080p.BluRay.x264-GRP.mkv"), WorkMode.Movie, seasonFolder: true).Should().Be("Toy Story 3 - [BD-1080p][x264]-GRP.mkv");

    [Fact]
    public void SeasonFolderFollowsFinalSeason()
        => NameOf(Parsed("Show S02E01.mkv"), seasonFolder: true).Should().Be(Path.Combine("Season 02", "Show - S02E01.mkv"));

    [Theory]
    [InlineData("Fate/Zero", "Fate／Zero - S01E01.mkv")]
    [InlineData("../../etc", "..／..／etc - S01E01.mkv")]
    public void PathSeparatorsInNamesDoNotCreateDirectories(string show, string expected)
        => NameOf(Raw("a.mkv", new MediaTags { Episode = 1 }), global: new MediaTags { ShowName = show }).Should().Be(expected);

    // ---------- 优先级 ----------

    [Fact]
    public void OverridesBeatGlobalWhichBeatsProbedWhichBeatsParsed()
    {
        var file = Raw("a.mkv", new MediaTags { ShowName = "Parsed", Episode = 5, VideoCodec = "x264", AudioCodec = "AAC", BitDepth = "8bit", Resolution = "480p" });
        NameOf(file).Should().Be("Parsed - S01E05 - [480p][AAC][x264 8bit].mkv");

        file.Probed = new MediaTags { VideoCodec = "x265", AudioCodec = "FLAC", BitDepth = "10bit" };
        NameOf(file).Should().Be("Parsed - S01E05 - [480p][FLAC][x265 10bit].mkv");

        var global = new MediaTags { ShowName = "Global", Season = 2, VideoCodec = "AV1", AudioCodec = "OPUS" };
        NameOf(file, global: global).Should().Be("Global - S02E05 - [480p][OPUS][AV1 10bit].mkv");

        file.Overrides = new MediaTags { Season = 3, VideoCodec = "VP9" };
        NameOf(file, global: global).Should().Be("Global - S03E05 - [480p][OPUS][VP9 10bit].mkv");
    }

    [Fact]
    public void ParsedSeasonIsUsedWhenGlobalSeasonIsEmpty()
    {
        NameOf(Parsed("Show S02E05.mkv")).Should().Be("Show - S02E05.mkv");
        NameOf(Parsed("Show S02E05.mkv"), global: new MediaTags { Season = 1 }).Should().Be("Show - S01E05.mkv");
        NameOf(Parsed("Show - 05.mkv")).Should().Be("Show - S01E05.mkv");
    }

    [Fact]
    public void BlankTextCountsAsNotSpecified()
        => NameOf(Raw("a.mkv", new MediaTags { ShowName = "Parsed", Episode = 1 }), global: new MediaTags { ShowName = "  " }).Should().Be("Parsed - S01E01.mkv");

    [Fact]
    public void EpisodeOverrideDoesNotCombineWithParsedRangeEnd()
        => NameOf(Raw("a.mkv", FullTags with { Episode = 1, EpisodeEnd = 3 }, new MediaTags { Episode = 5 })).Should().Contain("S01E05 -");

    [Fact]
    public void EpisodeRangeCanBeOverridden()
        => NameOf(Raw("a.mkv", new MediaTags { ShowName = "S", Episode = 1 }, new MediaTags { Episode = 5, EpisodeEnd = 8 })).Should().Be("S - S01E05-E08.mkv");

    [Fact]
    public void ReportsWhenEpisodeWasNotRecognized()
    {
        Build(WorkMode.Series, Parsed("[Group] Show [NCOP].mkv"))[0].EpisodeAssumed.Should().BeTrue();
        Build(WorkMode.Series, Parsed("[Group] Show [01].mkv"))[0].EpisodeAssumed.Should().BeFalse();
    }

    // ---------- 起始集 ----------

    private static string[] Number(int start, params string[] names)
        => [.. NameBuilder.Build([.. names.Select(Parsed)], new NamingOptions(WorkMode.Series, new MediaTags { ShowName = "S" }, start)).Select(preview => preview.RelativePath)];

    [Fact]
    public void StartEpisodeNumbersFilesInOrderAndKeepsSubtitlesWithTheirVideo()
        => Number(10, "E01.mkv", "E01.sc.ass", "E01.jptc.ass", "E02.mkv", "Random.mkv").Should().Equal(
            "S - S01E10.mkv", "S - S01E10.zh-Hans.ass", "S - S01E10.繁日雙語.zh-Hant.ass", "S - S01E11.mkv", "S - S01E12.mkv");

    [Fact]
    public void StartEpisodeKeepsRangeLengthAndContinuesAfterIt()
        => Number(10, "Show E01-E03.mkv", "Show E04.mkv").Should().Equal("S - S01E10-E12.mkv", "S - S01E13.mkv");

    [Fact]
    public void EpisodeOverrideWinsOverStartEpisode()
        => NameOf(Raw("a.mkv", new MediaTags { ShowName = "S", Episode = 1 }, new MediaTags { Episode = 99 }), startEpisode: 10).Should().Be("S - S01E99.mkv");

    // ---------- 外挂文件 ----------

    [Fact]
    public void OnlySubtitlesGetLanguageSuffix()
    {
        var tags = new MediaTags { ShowName = "Show", Episode = 1, Language = "zh-Hans" };
        NameOf(Raw("a.ass", tags)).Should().Be("Show - S01E01.zh-Hans.ass");
        NameOf(Raw("a.mkv", tags)).Should().Be("Show - S01E01.mkv");
        NameOf(Raw("a.mka", tags)).Should().Be("Show - S01E01.mka");
        NameOf(Raw("a.srt", tags with { Language = null }), global: new MediaTags { Language = "zh-CN" }).Should().Be("Show - S01E01.zh-CN.srt");
        NameOf(Raw("a.ass", tags with { BilingualLabel = "简日双语" })).Should().Be("Show - S01E01.简日双语.zh-Hans.ass");
    }

    /// <summary>播放器要求字幕与视频的主文件名一致，因此字幕也必须使用从视频读到的参数。</summary>
    [Fact]
    public void ExternalFilesShareProbedTagsWithTheirVideo()
    {
        var video = Parsed("[G] Show [01][1080p][x265_flac].mkv");
        video.Probed = new MediaTags { AudioCodec = "FLAC", AudioChannel = "5.1", BitDepth = "10bit" };

        var previews = Build(WorkMode.Series, video, Parsed("[G] Show [01][1080p][x265_flac].sc.ass"), Parsed("[G] Show [01][1080p][x265_flac].mka"));

        previews.Select(preview => preview.RelativePath).Should().Equal(
            "Show - S01E01 - [1080p][FLAC 5.1][x265 10bit]-G.mkv",
            "Show - S01E01 - [1080p][FLAC 5.1][x265 10bit]-G.zh-Hans.ass",
            "Show - S01E01 - [1080p][FLAC 5.1][x265 10bit]-G.mka");
    }

    // ---------- 字幕模式 ----------

    [Theory]
    [InlineData("SubsPlease", "zh-CN", null, "video.SubsPlease.zh-CN.ass")]
    [InlineData(null, "zh-CN", null, "video.zh-CN.ass")]
    [InlineData("GroupName", null, null, "video.GroupName.ass")]
    [InlineData(null, null, null, "video.ass")]
    [InlineData(null, "zh-Hans", "简日双语", "video.简日双语.zh-Hans.ass")]
    [InlineData("Group", "zh-Hant", "繁日雙語", "video.繁日雙語(Group).zh-Hant.ass")]
    public void SubtitleIsNamedAfterMatchedVideo(string? group, string? language, string? label, string expected)
    {
        var video = Raw("video.mkv", new MediaTags { Season = 1, Episode = 1, Resolution = "1080p" });
        var subtitle = Raw("other.ass", new MediaTags { Season = 1, Episode = 1, ReleaseGroup = group, Language = language, BilingualLabel = label });

        var previews = Build(WorkMode.Subtitle, video, subtitle);

        previews[0].RelativePath.Should().Be("video.mkv", "字幕模式不改视频的名称");
        previews[1].RelativePath.Should().Be(expected);
        previews[1].MatchedVideo.Should().BeSameAs(video);
    }

    [Fact]
    public void SubtitlesMatchVideosByEpisodeEvenWithDifferentTitles()
    {
        var first = Parsed("[VCB-Studio] Anime Title [01][1080p].mkv");
        var second = Parsed("[VCB-Studio] Anime Title [02][1080p].mkv");

        var previews = Build(WorkMode.Subtitle, first, second, Parsed("[Sakurato] Different Name [01][CHS].ass"), Parsed("[Sakurato] Different Name [02][CHS].ass"));

        previews[2].MatchedVideo.Should().BeSameAs(first);
        previews[3].MatchedVideo.Should().BeSameAs(second);
    }

    /// <summary>已经与视频对应的字幕保持原名；随视频发布的 .sc 等写法仍转换成标准代码。</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData(".zh-Hans", ".zh-Hans")]
    [InlineData(".SweetSub", ".SweetSub")]
    [InlineData(".北宇治字幕组.zh-Hant", ".北宇治字幕组.zh-Hant")]
    [InlineData(".简日双语.zh-Hans", ".简日双语.zh-Hans")]
    [InlineData(".简日双语(Sakurato).zh-Hans", ".简日双语(Sakurato).zh-Hans")]
    [InlineData(".繁日雙語(c.c动漫).zh-Hant", ".繁日雙語(c.c动漫).zh-Hant")]
    [InlineData(".zh-Hans.简日双语", ".简日双语.zh-Hans")] // 2.2.0 及以前把语言放在标签前面
    [InlineData(".zh-Hans.简日双语(Sakurato)", ".简日双语(Sakurato).zh-Hans")]
    [InlineData(".sc", ".VCB-Studio.zh-Hans")]
    public void SubtitlesAlreadyNamedAfterTheVideoStayTheSame(string suffix, string expected)
    {
        const string video = "[VCB-Studio] Show [01][Ma10p_1080p][x265_flac]";
        var subtitle = Parsed($"{video}{suffix}.ass");
        Build(WorkMode.Subtitle, Parsed($"{video}.mkv"), subtitle)[1].FileName.Should().Be($"{video}{expected}.ass");

        subtitle.Overrides = new MediaTags { ReleaseGroup = "Mine" };
        Build(WorkMode.Subtitle, Parsed($"{video}.mkv"), subtitle)[1].FileName.Should().Contain("Mine", "手动填写的字幕组优先");
    }

    /// <summary>视频名里的双语标签说的是内嵌字幕，外挂的单语字幕不能跟着变成双语。</summary>
    [Theory]
    [InlineData("Show.S01E05.简日双语.zh-Hans.ass", "Show.S01E05.简日双语.zh-Hans.ass")]
    [InlineData("Show.S01E05.简日双语.SweetSub.zh-Hans.ass", "Show.S01E05.简日双语.SweetSub.zh-Hans.ass")]
    [InlineData("Show.S01E05.简日双语.简日双语(SweetSub).zh-Hans.ass", "Show.S01E05.简日双语.简日双语(SweetSub).zh-Hans.ass")]
    public void LabelInTheVideoNameDoesNotBelongToTheSubtitle(string subtitle, string expected)
        => Build(WorkMode.Subtitle, Parsed("Show.S01E05.简日双语.mkv"), Parsed(subtitle))[1].FileName.Should().Be(expected);

    /// <summary>视频名里有别的语言标识时，已经改好名的字幕仍以自己末尾的语言为准，包括旧版写出的名称。</summary>
    [Theory]
    [InlineData(".zh-Hans.简英双语(SweetSub)")]
    [InlineData(".简英双语(SweetSub).zh-Hans")]
    public void LanguageInTheVideoNameDoesNotReplaceTheSubtitleLanguage(string suffix)
    {
        const string video = "[Group][Show][01][1080P][CHT_JPN][HEVC-10bit AAC]";
        Build(WorkMode.Subtitle, Parsed($"{video}.mkv"), Parsed($"{video}{suffix}.ass"))[1].FileName.Should().Be($"{video}.简英双语(SweetSub).zh-Hans.ass");
    }

    [Fact]
    public void SubtitleWithoutSeasonMatchesTheOnlySeasonPresent()
    {
        var video = Parsed("Show.S02E05.1080p.mkv");
        Build(WorkMode.Subtitle, video, Parsed("[Sub] Show [05][CHS].ass"))[1].MatchedVideo.Should().BeSameAs(video);
    }

    [Fact]
    public void AmbiguousOrDifferentSeasonIsNotMatched()
    {
        var second = Parsed("Show.S02E05.mkv");
        var third = Parsed("Show.S03E05.mkv");
        Build(WorkMode.Subtitle, second, third, Parsed("[Sub] Show [05].ass"))[2].MatchedVideo.Should().BeNull("两季都有第 5 集，无法判断");
        Build(WorkMode.Subtitle, second, third, Parsed("Show S03E05.ass"))[2].MatchedVideo.Should().BeSameAs(third);
        Build(WorkMode.Subtitle, second, Parsed("Show S01E05.ass"))[1].MatchedVideo.Should().BeNull("季数明确不同");
    }

    /// <summary>同一集有另一个版本的视频，或花絮被暂定为第 1 集时，字幕仍然跟随正片；另一个版本自己的字幕跟随它自己。</summary>
    [Theory]
    [InlineData("[VCB-Studio] Slime [23][x265_flac].sc.ass", "[VCB-Studio] Slime [23][x265_flac].mkv")]
    [InlineData("[VCB-Studio] Slime [23(Non Telop Ver.)][x265_flac].sc.ass", "[VCB-Studio] Slime [23(Non Telop Ver.)][x265_flac].mkv")]
    [InlineData("[VCB-Studio] Slime [01][x265_flac].sc.ass", "[VCB-Studio] Slime [01][x265_flac].mkv")]
    public void SubtitlesPreferTheRegularEpisode(string subtitle, string video)
        => TestFiles.Build(WorkMode.Subtitle,
                TestFiles.Parsed(subtitle),
                TestFiles.Parsed("[VCB-Studio] Slime [23(Non Telop Ver.)][x265_flac].mkv"),
                TestFiles.Parsed("[VCB-Studio] Slime [23][x265_flac].mkv"),
                TestFiles.Parsed("[VCB-Studio] Slime NCOP [x265_flac].mkv"),
                TestFiles.Parsed("[VCB-Studio] Slime [01][x265_flac].mkv"))[0]
            .MatchedVideo!.Name.Should().Be(video);

    [Fact]
    public void UnmatchedSubtitleFallsBackToEpisodeName()
        => Build(WorkMode.Subtitle, Parsed("Show 01.mkv"), Parsed("[Sub] Show [99][CHS].ass"))[1].RelativePath.Should().Be("Show - S01E99.Sub.zh-Hans.ass");

    [Fact]
    public void OtherModesDoNotMatchVideos()
        => Build(WorkMode.Series, Parsed("Show 01.mkv"), Parsed("Show 01.ass"))[1].MatchedVideo.Should().BeNull();
}
