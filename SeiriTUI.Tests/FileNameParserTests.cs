using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;

namespace SeiriTUI.Tests;

public class FileNameParserTests
{
    private static MediaTags Parse(string name) => FileNameParser.Parse(name, MediaScanner.GetKind(name)!.Value).Tags;

    [Fact]
    public void ReadsEveryTagFromFansubRelease()
    {
        Parse("[VCB-Studio] Oshi no Ko [01][1080p][HEVC 10bit][AAC 2.0][CHS].mkv").Should().Be(new MediaTags
        {
            ShowName = "Oshi no Ko", Episode = 1, Resolution = "1080p", VideoCodec = "x265", BitDepth = "10bit",
            AudioCodec = "AAC", AudioChannel = "2.0", ReleaseGroup = "VCB-Studio", Language = "zh-Hans"
        });
    }

    [Fact]
    public void ReadsEveryTagFromSceneRelease()
    {
        Parse("Chitose.Is.in.the.Ramune.Bottle.S01E12.With.a.Chance.of.Dreams.1080p.CR.WEB-DL.JPN.AAC2.0.H.264.MSubs-ToonsHub.mkv")
            .Should().BeEquivalentTo(new
            {
                ShowName = "Chitose Is in the Ramune Bottle", Season = 1, Episode = 12, Resolution = "1080p", Quality = "WEBDL",
                AudioCodec = "AAC", AudioChannel = "2.0", VideoCodec = "x264", ReleaseGroup = "ToonsHub"
            });
    }

    [Theory]
    [InlineData("[GroupName] AnimeName - 01 [BDRip 1080p HEVC 10bit FLAC 5.1].mkv", "BDRip", "1080p", "x265", "10bit", "FLAC", "5.1")]
    [InlineData("[Snow-Raws] ハイスクールDxD 第12話 (BD 1920x1080 HEVC-YUV420P10 FLAC).mkv", "BD", "1080p", "x265", "10bit", "FLAC", null)]
    [InlineData("You.and.I.Are.Polar.Opposites.S01E11.Class.Trip.Part.2.1080p.CR.WEB-DL.DUAL.AAC2.0.H.264-VARYG.mkv", "WEBDL", "1080p", "x264", null, "AAC", "2.0")]
    [InlineData("Show.S02E05.2160p.WEB-DL.DDP5.1.H.265-NTb.mkv", "WEBDL", "2160p", "x265", null, "E-AC-3", "5.1")]
    [InlineData("Movie.2009.1080p.BluRay.x264.DTS-HD.MA.7.1.mkv", "BD", "1080p", "x264", null, "DTS", "7.1")]
    [InlineData("Show - 01 [4K AV1 10bit Opus].mkv", null, "2160p", "AV1", "10bit", "OPUS", null)]
    public void ReadsTechnicalTags(string name, string? quality, string resolution, string videoCodec, string? bitDepth, string audioCodec, string? channel)
    {
        Parse(name).Should().BeEquivalentTo(new
        {
            Quality = quality, Resolution = resolution, VideoCodec = videoCodec, BitDepth = bitDepth, AudioCodec = audioCodec, AudioChannel = channel
        });
    }

    [Theory]
    [InlineData("Show - 01 [1080p Ma10p].mkv", "x265")]
    [InlineData("Show - 02 [720p Hi10p].mkv", "x264")]
    [InlineData("Show - 03 [1080p Main10].mkv", "x265")]
    [InlineData("Show - 04 [1080p High10].mkv", "x264")]
    [InlineData("Show - 05 [1080p AVC Ma10p].mkv", "x264")] // 明确写出的编码优先于从色深推断的编码
    public void InfersCodecFromBitDepthProfile(string name, string codec)
    {
        Parse(name).BitDepth.Should().Be("10bit");
        Parse(name).VideoCodec.Should().Be(codec);
    }

    [Theory]
    [InlineData("[Group] Show [13].mkv", null, 13)]
    [InlineData("Show - 08v2 [1080p].mkv", null, 8)]
    [InlineData("Anime S02E01.mkv", 2, 1)]
    [InlineData("Show EP05 [720p].mkv", null, 5)]
    [InlineData("Show 01.mkv", null, 1)]
    [InlineData("Show.01.CHS.srt", null, 1)]
    [InlineData("Show 1x07 [720p].mkv", 1, 7)]
    [InlineData("[Group] Show - 12 END [1080p].mkv", null, 12)]
    [InlineData("[VCB-Studio] Getsuyoubi no Tawawa 2 [13][Ma10p_1080p][x265_flac].mkv", null, 13)]
    [InlineData("[SubsPlease] Dr. Stone S4 - 05 (1080p) [ABCD1234].mkv", 4, 5)]
    [InlineData("[Group] Show 2nd Season - 03 [1080p].mkv", 2, 3)]
    [InlineData("[Group] 某动画 第二季 第3集 [1080p].mp4", 2, 3)]
    [InlineData("[Group] 某动画 第十二季 [04].mp4", 12, 4)]
    [InlineData("[Beatrice-Raws] Show Titles - 05 [BDRip].mkv", null, 5)] // 单词末尾的 s 不是季
    public void FindsSeasonAndEpisode(string name, int? season, int episode)
    {
        Parse(name).Season.Should().Be(season);
        Parse(name).Episode.Should().Be(episode);
        Parse(name).EpisodeEnd.Should().BeNull();
    }

    [Theory]
    [InlineData("[Group] Show S01E01-E03 [1080p].mkv", 1, 3)]
    [InlineData("[Group] Show EP01-EP03 [1080p].mkv", 1, 3)]
    [InlineData("[Group] Show - 01-03 [1080p].mkv", 1, 3)]
    [InlineData("[Group] Show [01-12][1080p].mkv", 1, 12)]
    [InlineData("[Group] Show 第1-3話.mkv", 1, 3)]
    [InlineData("ShowName S01E01-E13 [BDRip].mkv", 1, 13)]
    [InlineData("[VCB-Studio] Show E05-E08 [1080p].mkv", 5, 8)]
    [InlineData("Show 第10~12集 [720p].mkv", 10, 12)]
    [InlineData("Show.S01E01E02.1080p.mkv", 1, 2)]
    public void FindsEpisodeRange(string name, int first, int last)
    {
        Parse(name).Episode.Should().Be(first);
        Parse(name).EpisodeEnd.Should().Be(last);
    }

    [Theory]
    [InlineData("[LoliHouse] OAD 01.mkv", 1)]
    [InlineData("Super Anime [OVA 3] 1080p.mp4", 3)]
    [InlineData("Special - 02.mkv", 2)]
    [InlineData("[Group] Show [OVA][01].mkv", 1)]
    [InlineData("[Group] Show OVA [1080p].mkv", null)]
    public void PutsSpecialsInSeasonZero(string name, int? episode)
    {
        Parse(name).Season.Should().Be(0);
        Parse(name).Episode.Should().Be(episode);
    }

    [Theory]
    [InlineData("Movie_720p_en_forced.srt")]
    [InlineData("The.Matrix.1999.1080p.BluRay.x264-GRP.mkv")]
    [InlineData("[Group] Show [12.5][1080p].mkv")]
    [InlineData("[VCB-Studio] Summer Pockets [NCOP][Ma10p_1080p][x265_flac].mkv")]
    public void DoesNotMistakeOtherNumbersForEpisodes(string name) => Parse(name).Episode.Should().BeNull();

    [Fact]
    public void SpecialAsPartOfTitleIsNotASpecialEpisode()
    {
        Parse("Special A - 05 [1080p].mkv").Should().BeEquivalentTo(new { ShowName = "Special A", Season = (int?)null, Episode = 5 });
    }

    [Theory]
    [InlineData("The.Last.Of.Us.S01E03.1080p.WEB-DL.x265.mkv", "The Last Of Us")]
    [InlineData("[LoliHouse] Show Name - 05 [WebRip 1080p HEVC-10bit AAC SRTx2].mkv", "Show Name")]
    [InlineData("[SubsPlease] Dr. Stone S4 - 05 (1080p) [ABCD1234].mkv", "Dr. Stone")]
    [InlineData("[Group] Mob Psycho 100 III - 07 [1080p].mkv", "Mob Psycho 100 III")]
    [InlineData("[Group] 86 - Eighty Six [01][1080p].mkv", "86 - Eighty Six")]
    [InlineData("[Snow-Raws] ハイスクールDxD 第12話 (BD 1920x1080 HEVC-YUV420P10 FLAC).mkv", "ハイスクールDxD")]
    [InlineData("[Nekomoe kissaten][Sousou no Frieren][05][1080p][JPSC].mp4", "Sousou no Frieren")]
    [InlineData("【喵萌奶茶】★10月新番★[Show Name][02][1080p][简日双语].mp4", "Show Name")]
    [InlineData("Magnum Opus - 01 [FLAC].mkv", "Magnum Opus")]
    [InlineData("title.JPSC.ass", "title")]
    [InlineData("01.mkv", null)]
    public void FindsShowName(string name, string? expected) => Parse(name).ShowName.Should().Be(expected);

    [Fact]
    public void CodecNameInsideTitleIsIgnored() => Parse("Magnum Opus - 01 [FLAC].mkv").AudioCodec.Should().Be("FLAC");

    [Theory]
    [InlineData("Toy Story 3 1080p.mkv", "Toy Story 3")]
    [InlineData("The.Matrix.1999.1080p.BluRay.x264-GRP.mkv", "The Matrix 1999")]
    [InlineData("Evangelion.2.0.You.Can.Not.Advance.2009.1080p.BluRay.mkv", "Evangelion 2.0 You Can Not Advance 2009")]
    [InlineData("Spider-Man.mkv", "Spider-Man")]
    public void MovieTitleKeepsTrailingNumbers(string name, string expected)
        => FileNameParser.Parse(name, MediaKind.Video).MovieTitle.Should().Be(expected);

    [Theory]
    [InlineData("ShowName.S01E01.1080p.WebRip-SceneGroup.mkv", "SceneGroup")]
    [InlineData("Anime - 02 -[SubsPlease].mkv", "SubsPlease")]
    [InlineData("Some_Movie_4K[Release_Group].mp4", "Release_Group")]
    [InlineData("[VCB-Studio] Anime - 01.mkv", "VCB-Studio")]
    [InlineData("[Beatrice-Raws] Show Title - 05 [BDRip 1920x1080 HEVC].mkv", "Beatrice-Raws")]
    [InlineData("[Snow-Raws] Test 第12話 (BD).mkv", "Snow-Raws")]
    [InlineData("[Nekomoe kissaten] Kusuriya no Hitorigoto [01].mkv", "Nekomoe kissaten")]
    [InlineData("Show.S02E05.1080p.WEB-DL.H.264-NTb.zh-Hans.ass", "NTb")]
    [InlineData("Show - S01E01 - [1080p]-Nekomoe kissaten.mkv", "Nekomoe kissaten")]
    [InlineData("Show - 08 [1080p].mkv", null)]
    [InlineData("Show.S01E01.WEB-DL.mkv", null)]
    [InlineData("Show [01][CHS].ass", null)]
    [InlineData("Spider-Man.mkv", null)]
    public void FindsReleaseGroup(string name, string? expected) => Parse(name).ReleaseGroup.Should().Be(expected);

    [Theory]
    [InlineData("[VCB-Studio] Anime S01E01 [CHS].ass", "zh-Hans")]
    [InlineData("ShowName.S02E05.CHT.ass", "zh-Hant")]
    [InlineData("Movie_720p_en_forced.srt", "eng")]
    [InlineData("Something - 01 - jp.srt", "jpn")]
    [InlineData("Show.01.GB.srt", "zh-Hans")]
    [InlineData("Show.01.BIG5.srt", "zh-Hant")]
    [InlineData("Show.01.SC.srt", "zh-Hans")]
    [InlineData("Show.01.TC.srt", "zh-Hant")]
    [InlineData("Show.01.zh-CN.srt", "zh-Hans")]
    [InlineData("Show.01.zh-TW.srt", "zh-Hant")]
    [InlineData("Show.01.zh.srt", "zh")]
    [InlineData("Show.01.kor.srt", "kor")]
    [InlineData("Show 01 [简体内嵌].ass", "zh-Hans")]
    [InlineData("title.en.srt", "eng")]
    [InlineData("title.jp.srt", "jpn")]
    public void DetectsSingleLanguage(string name, string expected)
    {
        Parse(name).Language.Should().Be(expected);
        Parse(name).BilingualLabel.Should().BeNull();
    }

    [Theory]
    [InlineData("title.JPSC.ass", "zh-Hans", "简日双语")]
    [InlineData("title.jpsc.ass", "zh-Hans", "简日双语")]
    [InlineData("title.JPTC.ass", "zh-Hant", "繁日雙語")]
    [InlineData("[Group] title.chs&jpn.ass", "zh-Hans", "简日双语")]
    [InlineData("[Group] title.cht&jpn.ass", "zh-Hant", "繁日雙語")]
    [InlineData("title.chs&jap.ass", "zh-Hans", "简日双语")]
    [InlineData("title.cht&jap.ass", "zh-Hant", "繁日雙語")]
    [InlineData("title.简日.ass", "zh-Hans", "简日双语")]
    [InlineData("title.繁日.ass", "zh-Hant", "繁日雙語")]
    [InlineData("title.jp&sc.ass", "zh-Hans", "简日双语")]
    [InlineData("title.jp&tc.ass", "zh-Hant", "繁日雙語")]
    [InlineData("Dual [jp_sc].ass", "zh-Hans", "简日双语")]
    [InlineData("Anime - 02 (chs&jp).ass", "zh-Hans", "简日双语")]
    [InlineData("Show [02][简日双语].ass", "zh-Hans", "简日双语")]
    [InlineData("Show - S01E01.zh-Hans.简日双语.ass", "zh-Hans", "简日双语")] // 本程序自己的输出
    [InlineData("Show - S01E01.zh-Hant.繁日雙語(Group).ass", "zh-Hant", "繁日雙語")]
    public void DetectsBilingualSubtitles(string name, string language, string label)
    {
        Parse(name).Language.Should().Be(language);
        Parse(name).BilingualLabel.Should().Be(label);
    }

    [Theory]
    [InlineData("[Nekomoe kissaten] Kusuriya no Hitorigoto 2nd Season [25].ass")]
    [InlineData("Tencent Video.mp4")]
    [InlineData("Escape Room.mkv")]
    [InlineData("The Great Pretender.mkv")]
    public void IgnoresLanguageCodesInsideWords(string name) => Parse(name).Language.Should().BeNull();

    /// <summary>对已经整理过的文件再次处理，结果不应改变。</summary>
    [Theory]
    [InlineData("Show - S01E01 - [BDRip-1080p][AAC 2.0][x265 10bit]-VCB-Studio.mkv")]
    [InlineData("Show - S02E01-E03 - [WEBDL-1080p][E-AC-3 5.1][x264 8bit]-NTb.mkv")]
    [InlineData("Show - S00E03 - [BD-1080p][FLAC 2.0][x265 10bit]-CASO&DMG&SumiSora&VCB-Studio.zh-Hans.ass")]
    [InlineData("Show - S01E01.zh-Hans.简日双语.ass")]
    [InlineData("Show - S01E01.mkv")]
    public void NamingIsStableWhenRepeated(string name) => TestFiles.NameOf(TestFiles.Parsed(name)).Should().Be(name);
}
