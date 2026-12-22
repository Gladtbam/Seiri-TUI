using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;
using System.Text.Json;

namespace SeiriTUI.Tests;

public class MediaProbeTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public void ReadsFfprobeOutput()
    {
        MediaProbe.ReadFfprobe(Json("""
            { "streams": [
              { "codec_name": "mjpeg", "codec_type": "video", "width": 600, "height": 900, "pix_fmt": "yuvj420p", "disposition": { "default": 0, "attached_pic": 1 } },
              { "codec_name": "hevc", "codec_type": "video", "width": 1920, "height": 800, "pix_fmt": "yuv420p10le", "disposition": { "default": 1, "attached_pic": 0 } },
              { "codec_name": "aac", "codec_type": "audio", "channels": 2, "disposition": { "default": 0, "attached_pic": 0 } },
              { "codec_name": "truehd", "codec_type": "audio", "channels": 8, "disposition": { "default": 1, "attached_pic": 0 } }
            ] }
            """)).Should().Be(new MediaTags { Resolution = "1080p", VideoCodec = "x265", BitDepth = "10bit", AudioCodec = "TrueHD", AudioChannel = "7.1" },
            "应跳过封面图片，并选择默认音轨");
    }

    // 以下 mkvmerge 输出按其 JSON 格式手工构造；codec_private_data 的前几个字节取自真实文件。
    [Theory]
    [InlineData("V_MPEGH/ISO/HEVC", "0102200000009000000000005df000fcfdfafa00000f03", "x265", "10bit")]
    [InlineData("V_MPEGH/ISO/HEVC", "0101600000009000000000005df000fcfdf8f800000f03", "x265", "8bit")]
    [InlineData("V_MPEG4/ISO/AVC", "0164002affe1", "x264", "8bit")]
    [InlineData("V_MPEG4/ISO/AVC", "016e0028ffe1", "x264", "10bit")]
    [InlineData("V_AV1", "81084c00", "AV1", "10bit")]
    [InlineData("V_AV1", "81080c00", "AV1", "8bit")]
    [InlineData("V_VP9", null, "VP9", null)]
    [InlineData("V_MPEGH/ISO/HEVC", "不是十六进制", "x265", null)]
    public void ReadsMkvmergeVideo(string codecId, string? codecPrivate, string codec, string? depth)
    {
        string json = JsonSerializer.Serialize(new
        {
            tracks = new object[] { new { type = "video", properties = new { codec_id = codecId, codec_private_data = codecPrivate, pixel_dimensions = "1440x1080" } } }
        });
        MediaProbe.ReadMkvmerge(Json(json)).Should().Be(new MediaTags { Resolution = "1080p", VideoCodec = codec, BitDepth = depth });
    }

    [Fact]
    public void ReadsMkvmergeDefaultAudioTrack()
    {
        MediaProbe.ReadMkvmerge(Json("""
            { "tracks": [
              { "type": "audio", "properties": { "codec_id": "A_AAC", "audio_channels": 2, "default_track": false } },
              { "type": "audio", "properties": { "codec_id": "A_EAC3", "audio_channels": 6, "default_track": true } }
            ] }
            """)).Should().Be(new MediaTags { AudioCodec = "E-AC-3", AudioChannel = "5.1" });
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{ "streams": [], "tracks": [] }""")]
    [InlineData("""{ "streams": [{ "codec_type": "video" }], "tracks": [{ "type": "video" }] }""")]
    [InlineData("""{ "streams": "x", "tracks": [{ "type": "video", "properties": { "pixel_dimensions": "?" } }] }""")]
    public void IncompleteOutputGivesNoTags(string json)
    {
        MediaProbe.ReadFfprobe(Json(json)).Should().Be(MediaTags.Empty);
        MediaProbe.ReadMkvmerge(Json(json)).Should().Be(MediaTags.Empty);
    }

    [Theory]
    [InlineData(3840, 1600, "2160p")]
    [InlineData(2560, 1440, "1440p")]
    [InlineData(1920, 1080, "1080p")]
    [InlineData(1920, 800, "1080p")]  // 裁掉黑边的宽银幕
    [InlineData(1440, 1080, "1080p")] // 4:3
    [InlineData(1280, 720, "720p")]
    [InlineData(1024, 576, "576p")]
    [InlineData(720, 480, "480p")]
    [InlineData(0, 0, null)]
    public void NamesResolution(int width, int height, string? expected) => MediaProbe.ResolutionName(width, height).Should().Be(expected);

    [Fact]
    public void PrefersFfprobeAndReturnsNullWhenNothingIsInstalled()
    {
        using var directory = new TemporaryDirectory();
        string extension = OperatingSystem.IsWindows() ? ".exe" : "";

        MediaProbe.Detect([directory.FullName]).Should().BeNull();
        directory.Write("mkvmerge" + extension);
        MediaProbe.Detect([directory.FullName])!.ToolName.Should().Be("mkvmerge");
        directory.Write("ffprobe" + extension);
        MediaProbe.Detect([directory.FullName])!.ToolName.Should().Be("ffprobe");
    }

    [Fact]
    public async Task ToolThatCannotRunGivesNull()
    {
        using var directory = new TemporaryDirectory();
        directory.Write(OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe", "不是可执行文件");

        (await MediaProbe.Detect([directory.FullName])!.ReadAsync("a.mkv", TestContext.Current.CancellationToken)).Should().BeNull();
    }
}
