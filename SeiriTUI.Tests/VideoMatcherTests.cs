using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;

namespace SeiriTUI.Tests;

/// <summary>字幕与视频的片名写法不同，或者一个目录里有几部动画时的匹配。</summary>
public class VideoMatcherTests
{
    private const string Bocchi = "[A] Bocchi the Rock [01][1080p].mkv";
    private const string Frieren = "[VCB-Studio] Sousou no Frieren [01][Ma10p_1080p][x265_flac].mkv";

    private static NamePreview Match(string subtitle, params string[] videos) => Match(TestFiles.Parsed(subtitle), null, videos);

    private static NamePreview Match(MediaFile subtitle, string? globalShowName, params string[] videos)
        => NameBuilder.Build([subtitle, .. videos.Select(TestFiles.Parsed)], new NamingOptions(WorkMode.Subtitle, new MediaTags { ShowName = globalShowName }))[0];

    private static void ShouldMatch(NamePreview preview, string video)
    {
        preview.MatchedVideo?.Name.Should().Be(video);
        preview.VideoAmbiguous.Should().BeFalse();
    }

    private static void ShouldBeAmbiguous(NamePreview preview)
    {
        preview.MatchedVideo.Should().BeNull();
        preview.VideoAmbiguous.Should().BeTrue();
    }

    [Theory]
    [InlineData("[字幕组] 葬送のフリーレン [01][CHS].ass")]
    [InlineData("葬送的芙莉莲 第01话.cht.ass")]
    [InlineData("01.ass")]
    public void TitleIsIgnoredWhenThereIsOnlyOneShow(string subtitle)
        => ShouldMatch(Match(subtitle, Frieren, "[VCB-Studio] Sousou no Frieren [02][Ma10p_1080p][x265_flac].mkv"), Frieren);

    [Theory]
    [InlineData("[VCB-Studio] Sousou no Frieren [01][Ma10p_1080p][x265_flac].sc.ass")] // 文件名相同
    [InlineData("[VCB-Studio] Sousou no Frieren [01][Ma10p_1080p][x265_flac].SweetSub.zh-Hans.ass")] // 已经改好名
    [InlineData("[SweetSub] Sousou no Frieren - 01 [CHS].ass")]
    [InlineData("[SweetSub] SOUSOU-NO-FRIEREN [01][CHS].ass")]
    public void SeveralShowsAreToldApartByName(string subtitle) => ShouldMatch(Match(subtitle, Bocchi, Frieren), Frieren);

    [Fact]
    public void DifferentTitleIsAmbiguousWhenThereAreSeveralShows()
    {
        var preview = Match("[S] 葬送のフリーレン [01][CHS].ass", Bocchi, Frieren);
        ShouldBeAmbiguous(preview);
        preview.RelativePath.Should().Be("葬送のフリーレン - S01E01.S.zh-Hans.ass", "不能用另一部动画的名称");
    }

    /// <summary>第 2 集只有一个视频，但字幕可能属于缺了第 2 集的另一部动画。</summary>
    [Fact]
    public void MissingEpisodeIsNotTakenFromAnotherShow()
    {
        string[] videos = [Bocchi, Frieren, Frieren.Replace("[01]", "[02]")];
        Match("[S] ぼっち・ざ・ろっく！ [02][CHS].ass", videos).MatchedVideo.Should().BeNull();
        var known = Match("[S] Bocchi the Rock! [02][CHS].ass", videos);
        known.MatchedVideo.Should().BeNull();
        known.VideoAmbiguous.Should().BeFalse("片名对得上，只是没有这一集的视频");
    }

    [Fact]
    public void ShowNameFilledInByTheUserDecides()
    {
        var subtitle = TestFiles.Parsed("[S] 葬送のフリーレン [01][CHS].ass");
        ShouldMatch(Match(subtitle, "Sousou no Frieren", Bocchi, Frieren), Frieren);
        subtitle.Overrides = new MediaTags { ShowName = "sousou no frieren" };
        var preview = Match(subtitle, null, Bocchi, Frieren);
        ShouldMatch(preview, Frieren);
        preview.RelativePath.Should().Be("[VCB-Studio] Sousou no Frieren [01][Ma10p_1080p][x265_flac].S.zh-Hans.ass");
    }

    /// <summary>"全局"的名称对每个视频都一样，不能让不同的动画看起来像同一部。</summary>
    [Fact]
    public void GlobalShowNameDoesNotMergeShows()
        => ShouldBeAmbiguous(Match(TestFiles.Parsed("[S] 葬送のフリーレン [01][CHS].ass"), "别的名称", Bocchi, Frieren));

    [Fact]
    public void MoviesWithoutEpisodesAreToldApart()
    {
        const string name = "[A] Kimi no Na wa [BDRip 1080p].mkv", weather = "[A] Tenki no Ko [BDRip 1080p].mkv";
        ShouldMatch(Match("君の名は。[CHS].ass", name), name);
        ShouldMatch(Match("[B] Tenki no Ko [CHS].ass", name, weather), weather);
        ShouldBeAmbiguous(Match("天気の子 [CHS].ass", name, weather));
    }

    /// <summary>花絮没有集数，片名也常常不同，不能因此把一部动画当成两部。</summary>
    private const string Movie = "planetarian ~Hoshi no Hito~ (2016) - [BDRip-1080p][FLAC 2.0][x265 10bit]-VCB-Studio.mkv";

    /// <summary>电影没有集数，不应该提示"没有识别到集数"。视频名常带年份，字幕不写。</summary>
    [Theory]
    [InlineData("[XKsub] Planetarian ~Hoshi no Hito~.sc_jp.ass")]
    [InlineData("02 - [XKsub] Planetarian ~Hoshi no Hito~.sc_jp.ass")]
    [InlineData("02 - Planetarian ~Hoshi no Hito~.sc_jp.ass")] // 没有字幕组时像是第 2 集
    [InlineData("Planetarian.Hoshi.no.Hito.2016.1080p.BluRay-GRP.chs.ass")]
    public void MoviesMatchByTitle(string subtitle)
    {
        var preview = Match(subtitle, Movie, "Tenki no Ko (2019) [1080p].mkv");
        ShouldMatch(preview, Movie);
        preview.EpisodeAssumed.Should().BeFalse();
    }

    [Fact]
    public void MoviesMatchWithADifferentTitleWhenThereIsOnlyOne() => ShouldMatch(Match("[字幕组] 星之人.chs.ass", Movie), Movie);

    [Theory]
    [InlineData("Ghost in the Shell (2017).chs.ass", "Ghost in the Shell (2017) [1080p].mkv")]
    [InlineData("Ghost.in.the.Shell.1995.1080p.chs.ass", "Ghost in the Shell (1995) [1080p].mkv")]
    [InlineData("Ghost in the Shell (1996).chs.ass", "Ghost in the Shell (1995) [1080p].mkv")] // 各地上映的年份常相差一年
    [InlineData("Ghost in the Shell.chs.ass", null)]
    [InlineData("Ghost in the Shell (2008).chs.ass", null)]
    public void YearsTellRemakesApart(string subtitle, string? video)
    {
        var preview = Match(subtitle, "Ghost in the Shell (1995) [1080p].mkv", "Ghost in the Shell (2017) [1080p].mkv");
        if (video is null) ShouldBeAmbiguous(preview);
        else ShouldMatch(preview, video);
    }

    [Theory]
    [InlineData("1917.chs.ass", "1917 (2019) [1080p].mkv")]
    [InlineData("2012.chs.ass", "2012 (2009) [1080p].mkv")]
    public void YearCanBeTheWholeTitle(string subtitle, string video) => ShouldMatch(Match(subtitle, "1917 (2019) [1080p].mkv", "2012 (2009) [1080p].mkv"), video);

    /// <summary>有好几集的字幕不属于电影，第 1 集也不能配上去。</summary>
    [Fact]
    public void EpisodesDoNotMatchMovies()
    {
        MediaFile[] files = [.. new[] { Movie, "[S] 某动画 [01][CHS].ass", "[S] 某动画 [02][CHS].ass", "[S] 星之人 [CHS].ass" }.Select(TestFiles.Parsed)];
        NameBuilder.Build(files, new NamingOptions(WorkMode.Subtitle, MediaTags.Empty)).Skip(1).Select(preview => preview.MatchedVideo?.Name).Should().Equal(null, null, Movie);
    }

    [Fact]
    public void MovieIsPreferredToItsTrailer()
    {
        string[] videos = ["Movie Title PV [1080p].mkv", "Movie Title [1080p].mkv"];
        ShouldMatch(Match("[S] Movie Title.chs.ass", videos), videos[1]);
        ShouldMatch(Match("[S] Movie Title PV.chs.ass", videos), videos[0]);
    }

    [Fact]
    public void ExtrasAndSpecialsDoNotCountAsAnotherShow()
        => ShouldMatch(Match("葬送のフリーレン [01][CHS].ass", Frieren, "[VCB-Studio] Frieren Mini Anime [NCOP][Ma10p_1080p].mkv", "[VCB-Studio] Frieren Mini Anime [SP01][Ma10p_1080p].mkv"), Frieren);

    /// <summary>片名多了附加词的是同一系列，只有双方都有的那一集判断不了；只多一个编号的是续作。</summary>
    [Fact]
    public void TitleWithExtraWordsIsTheSameSeries()
    {
        const string regular = "[VCB-Studio] Houkago no Pleiades [{0}][Ma10p_720p].mkv";
        string[] videos = [string.Format(regular, "01"), string.Format(regular, "02"), "[VCB-Studio] Houkago no Pleiades YouTube Ver. [01][Ma10p_720p].mkv"];
        ShouldMatch(Match("放課後のプレアデス [02][CHS].ass", videos), videos[1]);
        ShouldBeAmbiguous(Match("放課後のプレアデス [01][CHS].ass", videos));

        string[] sequel = ["[X] Chihayafuru [01][1080p].mkv", "[X] Chihayafuru [02][1080p].mkv", "[X] Chihayafuru II [01][1080p].mkv"];
        Match("ちはやふる [02][CHS].ass", sequel).MatchedVideo.Should().BeNull();
        ShouldMatch(Match("[Y] Chihayafuru [01][CHS].ass", sequel), sequel[0]);
        ShouldMatch(Match("[Y] Chihayafuru II [01][CHS].ass", sequel), sequel[2]);
    }

    /// <summary>短片名不能因为恰好是另一个片名的开头几个字母就算作同一系列。</summary>
    [Fact]
    public void ShortTitleIsNotAPrefixOfAnotherWord()
        => Match("別の作品 [02][CHS].ass", "[X] C [01][1080p].mkv", "[X] Clannad [02][1080p].mkv").MatchedVideo.Should().BeNull();

    // ---------- 字幕有好几季 ----------

    private static string?[] MatchSeasons(string[] videos, params string[] subtitles)
        => [.. NameBuilder.Build([.. subtitles.Concat(videos).Select(TestFiles.Parsed)], new NamingOptions(WorkMode.Subtitle, MediaTags.Empty))
            .Take(subtitles.Length).Select(preview => preview.MatchedVideo?.Name)];

    /// <summary>第 1 季的视频通常不写季。以前每一季的字幕都会配到它，互相重名，全部被跳过。</summary>
    [Theory]
    [InlineData("影之实力者 S1 [01].ass", "影之实力者 S2 [01].ass")]
    [InlineData("影之实力者 [01].ass", "影之实力者 第二季 [01].ass")]
    [InlineData("影之实力者 S01E01.ass", "影之实力者 S02E01.ass")]
    public void OnlyTheFirstSeasonMatchesVideosWithoutASeason(string first, string second)
    {
        const string video = "[VCB-Studio] Kage no Jitsuryokusha [01].mkv", later = "[VCB-Studio] Kage no Jitsuryokusha S2 [01].mkv";
        MatchSeasons([video], first, second).Should().Equal(video, null);
        MatchSeasons([later], first, second).Should().Equal(null, later);
        MatchSeasons([video, later], first, second).Should().Equal(video, later);
    }

    /// <summary>只有一季的字幕时，一方没有写季仍然可以匹配。</summary>
    [Fact]
    public void OneSeasonStillMatchesWithoutBeingNamed()
    {
        const string video = "[VCB-Studio] Kage no Jitsuryokusha [01].mkv";
        MatchSeasons([video], "影之实力者 S2 [01].ass", "影之实力者 S2 [SP01].ass").Should().Equal(video, null);
        // 两个字幕组的写法不同，不能认为没写季的是第 1 季。
        const string later = "[VCB-Studio] Kage no Jitsuryokusha S2 [01].mkv";
        MatchSeasons([later], "[A] 影之实力者 S2 [01].ass", "[B] 影之实力者 [01].ass").Should().Equal(later, later);
    }

    /// <summary>续作的片名常常只多一个标点。以前当成同一个片名，会配到另一季上。</summary>
    [Fact]
    public void PunctuationTellsSequelsApart()
    {
        const string first = "[X] K-ON! [01].mkv", second = "[X] K-ON!! [01].mkv", later = "[X] K-ON!! [20].mkv";
        MatchSeasons([first, second, later], "[S] K-ON! [01].ass", "[S] K-ON!! [01].ass", "[S] K-ON! [20].ass", "[S] けいおん [01].ass").Should().Equal(first, second, null, null);
        // 只有一种写法的视频时，标点不同仍然可以匹配。
        MatchSeasons([first], "[S] K-ON [01].ass", "[S] K ON！ [01].ass").Should().Equal(first, first);
    }

    [Fact]
    public void SequelNumbersCountAsSeasons()
    {
        const string first = "[X] Chihayafuru [01].mkv", second = "[X] Chihayafuru 2 [01].mkv";
        MatchSeasons([first, second], "花牌情缘 S1 [01].ass", "Chihayafuru S2 [01].ass", "Chihayafuru II [01].ass").Should().Equal(null, second, second);
        MatchSeasons([second], "花牌情缘 S1 [01].ass", "花牌情缘 S2 [01].ass").Should().Equal(null, second);
    }

    [Theory]
    [InlineData("Chihayafuru 2", 2)]
    [InlineData("Show III", 3)]
    [InlineData("影之实力者2", 2)]
    [InlineData("Love Live! 2", 2)]
    [InlineData("Chihayafuru", null)]
    [InlineData("Golgo 13", null)]
    [InlineData("Show 05", null)]
    [InlineData("Vol.2", null)]
    [InlineData("Disc 2", null)]
    [InlineData("Show Part 2", null)]
    [InlineData("剧场版2", null)]
    [InlineData("K2", null)]
    [InlineData("2", null)]
    public void SequelNumberIsReadFromTheEndOfTheTitle(string title, int? expected) => FileNameParser.SequelNumber(title).Should().Be(expected);

    [Theory]
    [InlineData("[S] SPY×FAMILY [01][CHS].ass")]
    [InlineData("[S] 间谍过家家 [01][CHS].ass")]
    [InlineData("[S] ＳＰＹ x ＦＡＭＩＬＹ [01][CHS].ass")]
    public void AlternativeTitlesAndSymbolsAreRecognised(string subtitle)
    {
        const string spy = "[B] 间谍过家家 ／ Spy x Family [01][1080p].mkv";
        ShouldMatch(Match(subtitle, Bocchi, spy), spy);
    }
}
