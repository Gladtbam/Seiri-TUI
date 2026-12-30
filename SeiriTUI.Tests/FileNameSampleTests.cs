using FluentAssertions;
using FluentAssertions.Execution;
using SeiriTUI.Services;
using System.Globalization;

namespace SeiriTUI.Tests;

/// <summary>
/// 用常见发布组的命名逐条核对识别结果。
/// 每行是“文件名 | 字段=期望值;…”，等号后为空表示不应识别出内容，没有写出的字段不检查。
/// S 季，E 集，N 末集，T 剧名，M 电影名，R 分辨率，Q 来源，V 视频编码，B 色深，A 音频编码，C 声道，G 发布组，L 语言，D 双语标签。
/// </summary>
public class FileNameSampleTests
{
    private const string Samples = """
        // 第四批样本：片名和单集标题里的 ja、en、sc 不是语言
        [Nekomoe kissaten&VCB-Studio] Kawaii dake ja Nai Shikimori-san [01][Ma10p_1080p][x265_flac].mkv | L=;E=1
        [X] Kimi ja Nakya Dame Mitai - 01.ass | L=;E=1;T=Kimi ja Nakya Dame Mitai
        [X] Kimi ja Nakya Dame Mitai [01].jp.ass | L=jpn
        Ganbare.Nakamura-kun!!.E09.Festival.Cultural.en.la.Nit.Estrelada!.WEBRip.x264-H3AsO3.mkv | L=;E=9;G=H3AsO3
        [X] SC Freiburg 01 [1080p].mkv | L=
        Show.S01E02.en.1080p.srt | L=eng
        Movie.Name.en.WEBRip.srt | L=eng
        Show S01E02 EN 1080p.mkv | L=eng
        [X] Show [01][JP][1080p].mkv | L=jpn
        [X] Show - 01 (EN) 720p.mkv | L=eng
        // "01 - 12" 是范围
        [Bird] Gensou Suikoden 01 - 12 [1080p].mkv | E=1;N=12;T=Gensou Suikoden
        Mob Psycho 100 - 05 [1080p].mkv | E=5;N=;T=Mob Psycho 100
        [X] Cyborg 009 - 05 [720p].mkv | E=5;N=;T=Cyborg 009
        [Anime Time] The Daily Life Of The Immortal King Season 02 - 01.mkv | S=2;E=1;N=;T=The Daily Life Of The Immortal King
        [VCB-Studio] THE IDOLM@STER [26(SP)][Ma10p_1080p][x265_flac_aac].mkv | S=0;E=26;T=THE IDOLM@STER
        [VCB-Studio] THE IDOLM@STER SHINY FESTA [01 Music in the world][Ma10p_1080p][x265_flac].mkv | S=;E=1;T=THE IDOLM@STER SHINY FESTA
        [Shiniori-Raws] Classroom of the Elite S2 - 02-05 Web Yokoku (BD 1280x720 x265 10bit AAC).mp4 | S=2;E=
        [Shiniori-Raws] Classroom of the Elite S2 - CM Collection 01 (BD 1280x720 x265 10bit AAC).mp4 | S=2;E=
        [VCB-Studio] Sword Art Online -Ordinal Scale- [Ma10p_2160p_DoVi_P8.1][x265_flac].mkv | S=;E=;T=Sword Art Online -Ordinal Scale-;R=2160p;B=10bit
        [HYSUB]ONE PUNCH MAN[Mini SP][01][BDrip][1280X720].mp4 | S=0;E=1;T=ONE PUNCH MAN
        [HYSUB]ONE PUNCH MAN[TV SP][02][BDrip][1280X720].mp4 | S=0;E=2;T=ONE PUNCH MAN
        [EMBER] Shingeki no Kyojin S03P01 - 05 [1080p].mkv | S=3;E=5;T=Shingeki no Kyojin
        [VCB-Studio] Sora no Otoshimono [13_OAV][Hi10p_1080p][x264_flac].mkv | S=0;E=13;T=Sora no Otoshimono
        OP 01 JoJo Sono Chi no Kioku ~end of THE WORLD~.mkv | E=
        ED 02v2 Uragirimono no Requiem.mkv | E=
        ED 01.mkv | E=
        // Scene / P2P 剧集
        Show.Name.S01E05.1080p.AMZN.WEB-DL.DDP5.1.H.264-NTb.mkv | S=1;E=5;T=Show Name;Q=WEBDL;A=E-AC-3;C=5.1;V=x264;G=NTb
        Show.Name.S01E05.1080p.AMZN.WEB-DL.DD5.1.H.264-NTb.mkv | A=AC-3;C=5.1;G=NTb
        Show.Name.S01E05.1080p.WEB-DL.DD2.0.H.264-NTb.mkv | A=AC-3;C=2.0
        Show.Name.S01E05.2160p.DSNP.WEB-DL.DDPA5.1.DV.HDR.H.265-FLUX.mkv | A=E-AC-3;C=5.1;V=x265;G=FLUX
        Show.Name.S01E05.1080p.WEB-DL.DD+5.1.H.264-GRP.mkv | A=E-AC-3;C=5.1
        Show.Name.S01E05.1080p.WEB.H264-GRP[eztv.re].mkv | G=GRP;Q=WEBDL
        Show.Name.S01E05.1080p.WEB-DL.H.264-GRP[rarbg].mkv | G=GRP
        Show.Name.S01E05.720p.HDTV.x264-GRP[TGx].mkv | G=GRP;Q=HDTV
        Show Name S01E05 1080p AMZN WEB DL DDP5 1 H 264 NTb.mkv | Q=WEBDL;A=E-AC-3;C=5.1;V=x264;R=1080p;E=5
        Show Name S01E05 1080p AMZN WEB-DL DDP5 1 H 264-NTb.mkv | Q=WEBDL;A=E-AC-3;C=5.1;V=x264;G=NTb
        Show Name S01E05 1080p BluRay AAC2 0 x265.mkv | A=AAC;C=2.0;V=x265;Q=BD
        Show.S01E05.1080p.10bit.WEBRip.6CH.x265.HEVC-PSA.mkv | C=5.1;V=x265;B=10bit;Q=WEBRip;G=PSA
        Show S01E05 (1080p BluRay x265 10bit AAC 2ch).mkv | C=2.0;A=AAC
        Show.S01E05.1080p.BluRay.TrueHD.8ch.x265-GRP.mkv | C=7.1;A=TrueHD
        Show (2019) - S01E05 - Episode Title (1080p BluRay x265 Silence).mkv | T=Show (2019);S=1;E=5;R=1080p
        Show.S01E05.1080p.BRRip.x264-GRP.mkv | Q=BDRip
        Show.S01E05.1080p.Blu.Ray.x264-GRP.mkv | Q=BD
        Show.S01E05.WEB.DL.1080p.x264-GRP.mkv | Q=WEBDL
        Show.S01E05.1080p.WEB.Rip.x264-GRP.mkv | Q=WEBRip
        Show.S01E05.1080p60.WEB-DL.H264.mkv | R=1080p
        Show.S01E05.1080p60fps.WEB-DL.H264.mkv | R=1080p
        Show.S01E05.2160p.WEB-DL.60fps.H265.10-bit.mkv | R=2160p;B=10bit
        Show.S01E05.1080p.HEVC.10.bit.mkv | B=10bit;V=x265
        Show S01E05 [1080p HEVC 10 bit].mkv | B=10bit
        Show S01E05 [1080p HEVC Main 10].mkv | B=10bit;V=x265;E=5
        Show.S01E05.DVDRip.XviD-GRP.avi | Q=DVDRip;G=GRP
        Show.S01E05.1080p.BluRay.FLAC.1.0.x264-GRP.mkv | A=FLAC;C=1.0
        Show.S01E05.1080p.BluRay.DTS-X.7.1.x265-GRP.mkv | A=DTS;C=7.1
        Show.S01E05.1080p.BluRay.x264.DTS-ES.mkv | A=DTS;G=
        Show.S01E05.1080p.BluRay.x264.DTS-HD.HRA.mkv | A=DTS;G=
        Show.S01E05.1080p.BluRay.x264.DTS-HDMA.5.1.mkv | A=DTS;C=5.1
        Show.S2024E05.1080p.WEB-DL.H264-GRP.mkv | S=2024;E=5;T=Show
        Show.S01E05.E06.1080p.mkv | E=5;N=6
        Show S01E05 & E06 [1080p].mkv | E=5;N=6
        Show.S01E05+E06.1080p.mkv | E=5;N=6
        Show.1x05-06.720p.mkv | S=1;E=5;N=6
        Show.1x05-1x06.720p.mkv | S=1;E=5;N=6
        Show 2x05v2 [720p].mkv | S=2;E=5
        Show Season 2 Episode 5 [1080p].mkv | S=2;E=5;T=Show
        Show.Name.Season.2.E05.mkv | S=2;E=5;T=Show Name
        Show.S01E05.1280x720p.x264.mkv | R=720p
        www.example.com    -    Show.Name.S01E05.1080p.WEB.h264-GRP.mkv | T=Show Name;G=GRP;E=5
        [www.example.com] Show.Name.S01E05.1080p.WEB.h264-GRP.mkv | T=Show Name;G=GRP
        Show.Name.2024.05.12.1080p.WEB.h264-GRP.mkv | E=;S=
        Show.Name.2024-05-12.1080p.WEB.h264-GRP.mkv | E=;S=
        Show.Name.20240512.1080p.WEB.h264-GRP.mkv | E=
        // 字幕组
        [Group]_Show_Name_-_05_[1080p]_[ABCD1234].mkv | T=Show Name;E=5;G=Group
        [Group]_Show_2_-_05_-_Title_12_[1080p].mkv | T=Show 2;E=5
        [Group] Show Name - 05 (1080p) (ABCD1234).mkv | E=5;G=Group
        [Group] Show Name #05 [1080p].mkv | E=5;T=Show Name
        [Group] Show Name #05「副标题」[1080p].mkv | E=5;T=Show Name
        [Group] 某动画 05话 [1080p].mp4 | E=5;T=某动画
        [Group] 某动画 [05话][1080p].mp4 | E=5;T=某动画
        [Group][某动画][05集][1080p].mp4 | E=5;T=某动画
        [Group] 某动画 全12集 [1080p].mp4 | E=;T=某动画 全12集
        [Group][某动画][第05话][1080p][简日双语].mp4 | E=5;T=某动画;D=简日双语
        [Group] アニメ 2期 第5話 [1080p].mkv | S=2;E=5;T=アニメ
        [Group] アニメ 第2期 #05 [1080p].mkv | S=2;E=5;T=アニメ
        [Group] Show [05][BIG5_JP][1080p].mp4 | L=zh-Hant;D=繁日雙語
        [Group] Show [05][GB_JP][1080p].mp4 | L=zh-Hans;D=简日双语
        [Group] Show [05][GB&JP][1080p].mp4 | L=zh-Hans;D=简日双语
        [Group] Show [05][简日内嵌][1080P].mp4 | D=简日双语;R=1080p
        [Group] Show [05][1080p][x264 Hi10][FLAC].mkv | B=10bit;V=x264
        [Group] Show [05][HEVC-10bit 1080p@60FPS].mkv | R=1080p;B=10bit
        [Group] Show [05][BDRip 1080p HEVC-10bit FLACx2].mkv | A=FLAC;Q=BDRip
        [Group] Show [05][1080p][HEVC][END].mkv | E=5
        [Group][Show][05 END][1080p].mkv | E=5
        [Group][Show][05完][1080p].mkv | E=5
        [Group] Show - 05 END [1080p].mkv | E=5
        [Group] Show - 05v2 (WebRip 1080p HEVC AAC).mkv | E=5;Q=WEBRip
        [Group] Show TV [05][1080p].mkv | E=5;T=Show TV
        [Group] Show S2 [05][1080p].mkv | S=2;E=5;T=Show
        [Group] Show S02 05 [1080p].mkv | S=2;E=5
        [Group] One Piece - 1080 [1080p].mkv | E=1080;R=1080p
        [Group] One Piece [1080][1080p].mkv | E=1080;R=1080p
        [Group] Show - 2024 - 05 [1080p].mkv | E=5
        // 国内剧集、综艺
        某剧.第一季.Some.Show.S01E05.2023.1080p.WEB-DL.H264.AAC-HHWEB.mkv | S=1;E=5;T=某剧;G=HHWEB
        某剧.第一季.S01E05.1080p.WEB-DL.H264.AAC-HHWEB.mkv | T=某剧;S=1;E=5
        某剧.E05.2160p.WEB-DL.H265.AAC-GRP.mkv | T=某剧;E=5
        某剧.EP05.HD1080P.X264.AAC.mp4 | R=1080p;E=5;V=x264
        某剧 第05集 1080P.mp4 | T=某剧;E=5
        某剧05.mp4 | T=某剧;E=5
        某剧05集.mp4 | T=某剧;E=5
        某综艺 第5期 1080P.mp4 | E=5;S=;T=某综艺
        某综艺.第二季.第5期.1080P.mp4 | S=2;E=5;T=某综艺
        某综艺.20240512.第5期.1080P.WEB-DL.mp4 | E=5
        某动画 第三期 [05].mp4 | S=3;E=5;T=某动画
        [某某站www.example.com]某剧第05集.mp4 | T=某剧;E=5;G=
        某某站www.example.com.某剧.E05.BD.720p.mkv | T=某剧;E=5;Q=BD
        // 电影
        Movie.Name.2020.AMZN.WEB-DL.1080p.H.264-GRP.mkv | M=Movie Name 2020
        Movie.Name.2020.PROPER.1080p.BluRay.x264-GRP.mkv | M=Movie Name 2020
        Movie.Name.2020.REPACK.2160p.UHD.BluRay.x265-GRP.mkv | M=Movie Name 2020
        Movie.Name.2020.UHD.BluRay.2160p.x265-GRP.mkv | M=Movie Name 2020
        Movie.Name.2020.MULTi.1080p.BluRay.x264-GRP.mkv | M=Movie Name 2020
        Movie.Name.2020.NF.WEB-DL.1080p.mkv | M=Movie Name 2020
        Movie Name (2020) [1080p] [BluRay] [5.1] [YTS.MX].mkv | M=Movie Name (2020);R=1080p;Q=BD;C=5.1;G=YTS.MX
        Movie Name (2020) (1080p BluRay x265 10bit Tigole).mkv | M=Movie Name (2020)
        Movie.Name.2020.Remux.1080p.BluRay.AVC.DTS-HD.MA.5.1-GRP.mkv | M=Movie Name 2020
        Movie.2020.Extended.Cut.1080p.BluRay.x264-GRP.mkv | M=Movie 2020 Extended Cut
        电影名.2019.BD1080P.国语中字.mp4 | M=电影名 2019;R=1080p;Q=BD
        电影名.2019.HD1080P.中英双字.mp4 | M=电影名 2019;R=1080p;L=zh;D=中英双语
        [某某站www.example.com]电影名-2019_BD中英双字.mp4 | M=电影名-2019;Q=BD;D=中英双语;G=
        【首发于某某站www.example.com】电影名.2023.1080p.WEB-DL.H264.AAC-GRP.mkv | M=电影名 2023;G=GRP
        Max.Payne.2008.1080p.BluRay.mkv | M=Max Payne 2008
        The.Max.1080p.WEB-DL.mkv | M=The Max
        It.2017.1080p.BluRay.x264-GRP.mkv | M=It 2017
        // 字幕
        Show.S01E05.chs.eng.srt | L=zh-Hans;D=简英双语
        Show.S01E05.简体&英文.ass | L=zh-Hans;D=简英双语
        Show.S01E05.繁体&英文.ass | L=zh-Hant;D=繁英雙語
        Show.S01E05.zh_CN.srt | L=zh-Hans
        Show.S01E05.cn.srt | L=zh-Hans
        Show.S01E05.zh-Hans-CN.srt | L=zh-Hans
        Show.S01E05.Chinese.srt | L=zh
        Show.S01E05.Simplified.Chinese.srt | L=zh-Hans
        Show.S01E05.zh-Hant.forced.srt | L=zh-Hant
        Show.S01E05.pt-BR.srt | L=por;T=Show
        Show.S01E05.tha.srt | L=tha
        Show.S01E05.vie.srt | L=vie
        Show.S01E05.简体.ass | L=zh-Hans
        Show.S01E05.chs&eng.ass | D=简英双语
        Show.S01E05.1080p.WEB-DL.sc_jp.ass | D=简日双语
        Show 05.jpn.sc.ass | L=zh-Hans;D=简日双语
        Show.S01E05.eng.sdh.srt | L=eng
        Show.S01E05.eng.hi.srt | L=eng
        // 不应误判
        The.English.S01E05.1080p.mkv | T=The English
        Gone.in.60.Seconds.2000.1080p.BluRay.mkv | M=Gone in 60 Seconds 2000
        Dave.S01E05.DD.Story.1080p.mkv | A=
        Show.S01E05.The.Remux.Title.1080p.mkv | E=5
        2 Broke Girls S01E05.mkv | T=2 Broke Girls;S=1;E=5
        9-1-1.S01E05.1080p.WEB.H264-GRP.mkv | T=9-1-1;E=5
        9-1-1.Lone.Star.S02E03.720p.mkv | T=9-1-1 Lone Star
        1883.S01E05.1080p.mkv | T=1883;E=5
        Studio.60.on.the.Sunset.Strip.S01E05.mkv | T=Studio 60 on the Sunset Strip
        The.4400.S01E05.720p.mkv | T=The 4400
        Area.51.S01E05.mkv | T=Area 51
        [Group] 22-7 - 05 [1080p].mkv | T=22-7;E=5
        [Group] Room 305 - 05 [1080p].mkv | T=Room 305;E=5
        [Group] 5-toubun no Hanayome - 05 [1080p].mkv | T=5-toubun no Hanayome;E=5
        [Group] D4DJ - 05 [1080p].mkv | T=D4DJ;E=5
        [Group] Ep Show Name - 05 [1080p].mkv | E=5
        // 来自 nyaa.si 的写法
        [Kaleido-subs] Summer Pockets - 26 (S01E26) - (WEB 1080p HEVC x265 10-bit E-AC3 2.0) [6E7C538A].mkv | T=Summer Pockets;S=1;E=26;Q=WEBDL;A=E-AC-3;C=2.0
        [Diogo4D] [WEB][1080p] Magical Explorer - 13 [86B0D7C3].mkv | T=Magical Explorer;E=13;Q=WEBDL;G=Diogo4D
        [1080P][DBD-Raws][金田一少年事件簿][001][HEVC-10bit][简繁外挂][AC3].mkv | T=金田一少年事件簿;E=1;G=DBD-Raws;R=1080p
        [DBD-Raws][4K_SDR][海底军舰][2160P][UHDBDRip][HEVC-10bit][FLACx3].mkv | Q=BDRip;R=2160p;A=FLAC;T=海底军舰
        [BDMV] Skeleton Knight in Another World Season 2.mkv | S=2;E=;T=Skeleton Knight in Another World;Q=BD
        [261216]アニゲー☆イレブン! 571 (BS11 1920x1080i x264 AAC).mp4 | T=アニゲー☆イレブン!;E=571;R=1080p
        [Dodgy] The Sealer (2022) [Web 720p].mkv | Q=WEBDL;M=The Sealer (2022)
        [Anon] Kamen Rider My-th 15 HD1080 x265.mkv | R=1080p;E=15
        Ultraman Geed [1080 HEVC].mkv | R=1080p;E=
        [ReinForce] 29-sai Dokushin Chuuken Boukensha no Nichijou (BDRip 1920x1080 x264 FLAC).mkv | E=;T=29-sai Dokushin Chuuken Boukensha no Nichijou
        [ReinForce] 29-sai Dokushin Chuuken Boukensha no Nichijou - 05 (BDRip 1920x1080 x264 FLAC).mkv | E=5;T=29-sai Dokushin Chuuken Boukensha no Nichijou
        [Cleo] Kimi no Koto ga Daisuki na 100-nin no Kanojo [Dual Audio 10bit 1080p][HEVC-x265].mkv | E=;T=Kimi no Koto ga Daisuki na 100-nin no Kanojo
        [MTBB] Mob Psycho 100 S2 (BD 1080p).mkv | S=2;E=;T=Mob Psycho 100;Q=BD
        [MTBB] Mob Psycho 100 S2 05 (BD 1080p).mkv | S=2;E=5;T=Mob Psycho 100
        Show S2-05 [1080p].mkv | S=2;E=5
        [Beatrice-Raws] Jujutsu Kaisen 0 [BDRip 1920x804 HEVC FLAC].mkv | E=;T=Jujutsu Kaisen 0;R=1080p
        [Tenrai-Sensei] Kaiju No. 8 (Season 1) [BD][1080p][HEVC 10bit x265].mkv | S=1;E=;T=Kaiju No. 8
        [c.c动漫][10月新番][Lostorage incited WIXOSS][02][简日][720P][MP4].mkv | T=Lostorage incited WIXOSS;E=2;D=简日双语;G=c.c动漫
        【c.c动漫 ccwzz.cc】侦探歌剧少女福尔摩斯TD【第03话】720P.mp4 | T=侦探歌剧少女福尔摩斯TD;E=3;R=720p
        【悠哈璃羽字幕社】[暗芝居 第十七季_Yami Shibai 17][13][x264 1080p][CHT].mkv | T=暗芝居;S=17;E=13
        [豌豆字幕组&LoliHouse] 关于我转生变成史莱姆这档事 第四季 - 11(83) [WebRip 1080p HEVC-10bit AAC].mkv | S=4;E=11;T=关于我转生变成史莱姆这档事
        [Billion Meta Lab] 你的颜色 [1080P][WEBRIP][简日内嵌双语].mkv | D=简日双语
        [MintyRaws] Eiga Shimajirou (2025) (DMM WEB-DL 1080p AVC AAC5.1).mkv | M=Eiga Shimajirou (2025);Q=WEBDL;C=5.1
        TOUGEN ANKI S02E12 The Warm-Up is Over 1080p CR WEB-DL AAC2.0 H.264-VARYG (Multi-Subs).mkv | G=VARYG;S=2;E=12
        [Ohys-Raws] 2.5 Jigen no Ririsa - 01 (AT-X 1280x720 x264 AAC).mp4 | T=2.5 Jigen no Ririsa;E=1
        [Erai-raws] Yozakura-san Chi no Daisakusen 2nd Season Part 2 - 11 [1080p DSNP WEBRip HEVC AAC].mkv | S=2;E=11;T=Yozakura-san Chi no Daisakusen
        8-Bit.Christmas.2021.1080p.WEB-DL.H264-GRP.mkv | M=8-Bit Christmas 2021;B=
        Opus.2025.1080p.WEB-DL.H264-GRP.mkv | M=Opus 2025;A=
        【幻樱字幕组】【剧场版】【Free! -the Final Stroke- 前篇】【BDrip】【BIG5_MP4】【1920X1080】.mkv | T=Free! -the Final Stroke- 前篇;G=幻樱字幕组;Q=BDRip
        我被绑架到贵族女校当庶民样本【c.c动漫】【720P】【合集】.mkv | T=我被绑架到贵族女校当庶民样本;G=
        [ANi]  用【循環利息】強制收回借出的魔力 - 12 [1080P][Baha][WEB-DL][AAC AVC][CHT][MP4].mkv | T=用[循環利息]強制收回借出的魔力;E=12;G=ANi
        某剧[高清]第05集.mkv | T=某剧;E=5
        某剧[高清]第二季[05].mkv | T=某剧;S=2;E=5
        Kamen Rider Zeztz [01 - 50 +SP] Rus.mkv | E=1;N=50;T=Kamen Rider Zeztz
        [DBD-Raws][美妙频道 第二季／Kiratto Pri Chan S2][01-51TV全集][1080P][BDRip].mkv | T=美妙频道;S=2;E=1;N=51
        ハイスクールD×D #01-#12 [Leopard-Raws].ts | E=1;N=12;G=Leopard-Raws
        The Aristocrat's Otherworldly Adventure S01E09 FRENCH 1080p WEB x264 AAC -Tsundere-Raws (CR) (Tensei Kizoku (2023)).mkv | G=Tsundere-Raws;E=9
        Kamen Rider My-Th [1080p] [WEB-DL] [ENG-US].mkv | G=;Q=WEBDL
        // VCB-Studio
        [VCB-Studio] NEW GAME! [07][Ma10p_1080p][x265_flac_aac].mkv | T=NEW GAME!;S=;E=7;R=1080p;V=x265;B=10bit;A=FLAC;G=VCB-Studio
        [Nekomoe kissaten&VCB-Studio] GIRLS BAND CRY [06][Ma444-10p_1080p][x265_flac].JPSC.ass | E=6;V=x265;B=10bit;L=zh-Hans;D=简日双语;G=Nekomoe kissaten&VCB-Studio
        [VCB-Studio] Spice and Wolf II [00][Hi10p_1080p][x264_2flac].mkv | T=Spice and Wolf II;E=0;V=x264;B=10bit;A=FLAC
        [XKsub&VCB-Studio] SSSS.DYNAZENON [02][Ma10p_1080p][x265_flac].cht&jpn.ass | T=SSSS.DYNAZENON;E=2;L=zh-Hant;D=繁日雙語
        [BeanSub&FZSD&VCB-Studio] Jujutsu Kaisen [44][Ma10p_1080p][x265_flac].sc.ass | E=44;L=zh-Hans
        [Nekomoe kissaten&VCB-Studio] Cop Craft [05][720p][x264_aac][tc].mp4 | E=5;R=720p;L=zh-Hant
        [Nekomoe kissaten&VCB-Studio] One Room Second Season [12][Ma10p_1080p][x265_flac].mkv | T=One Room;S=2;E=12
        [UHA-WINGS&VCB-Studio] Kyokou Suiri Season 2 [10][Ma10p_1080p][x265_flac].mkv | T=Kyokou Suiri;S=2;E=10
        [VCB-Studio] To LOVE-Ru Darkness 2nd [03][Ma10p_1080p][x265_flac].mkv | T=To LOVE-Ru Darkness;S=2;E=3
        [VCB-Studio] Hina Logi ~From Luck & Logic~ [04][Ma10p_1080p][x265_flac].mkv | T=Hina Logi ~From Luck & Logic~;E=4
        [VCB-Studio] PERSONA5 the Animation -THE DAY BREAKERS- [OVA][Ma10p_1080p][x265_flac_aac].mkv | T=PERSONA5 the Animation -THE DAY BREAKERS-;S=0;E=
        [VCB-Studio] PERSONA5 the Animation [27(Dark Sun...)][Ma10p_1080p][x265_flac_aac].mkv | E=27
        [VCB-Studio] PERSONA5 the Animation [26.5(Summary)][Ma10p_1080p][x265_flac].mkv | E=;T=PERSONA5 the Animation
        [NEO·QSW&VCB-Studio] Macross Delta [01+][Ma10p_1080p][x265_flac_aac].mkv | E=1
        [VCB-Studio] ReLIFE [14(OVA01)][Ma10p_1080p][x265_flac].mkv | S=0;E=1
        [Nekomoe kissaten&VCB-Studio] Kusuriya no Hitorigoto [24(NCED Ver.)][Ma10p_1080p][x265_flac_aac].mkv | E=24
        [VCB-Studio] OVERLORD III [SP13][Ma10p_1080p][x265_flac].mkv | S=0;E=13;T=OVERLORD III
        [Nekomoe kissaten&VCB-Studio] Kage no Jitsuryokusha ni Naritakute! S2 [SP07][Ma10p_1080p][x265_flac].JPTC.ass | S=0;E=7;T=Kage no Jitsuryokusha ni Naritakute!;D=繁日雙語
        [XKsub&VCB-Studio] Go-Toubun no Hanayome SP1 [02][Ma10p_1080p][x265_flac].mkv | S=0;E=2
        [VCB-Studio] Sakura Taisen Katsudou Shashin [Trailer][Ma10p_784p][x265_flac].mkv | R=720p;E=
        Charlotte 2015 - EP01 [BD 1280x720 AVC-yuv420p8 AAC Chap] - mawen1250&VCB-Studio.mp4 | G=mawen1250&VCB-Studio;E=1;R=720p
        // 花絮里的数字不是集数
        [VCB-Studio] Otonari no Tenshi-sama [NCED04_EP07][Ma10p_1080p][x265_flac].mkv | E=;T=Otonari no Tenshi-sama
        [VCB-Studio] Spice and Wolf [Menu03_2][Ma10p_1080p][x265_flac].mkv | E=
        [VCB-Studio] Otonari no Tenshi-sama [Long Preview 11][Ma10p_1080p][x265_flac].mkv | E=
        [Nekomoe kissaten&VCB-Studio] GIRLS BAND CRY [Character PV 01][Ma444-10p_1080p][x265_flac].mkv | E=;B=10bit
        [Nekomoe kissaten&VCB-Studio] Love Live! Superstar!! [Liella no Uta 01][Ma10p_1080p][x265_flac].SC.ass | E=
        [Nekomoe kissaten&VCB-Studio] Love Live! Superstar!! [Insert Song EP01][Ma10p_1080p][x265_flac].mkv | E=
        [Nekomoe kissaten&VCB-Studio] Ayakashi Triangle [EP01-06 Summary][Ma10p_1080p][x265_flac].mkv | E=
        [VCB-Studio] Kami-tachi ni Hirowareta Otoko 2 [NCOP][Ma10p_1080p][x265_flac].mkv | E=;T=Kami-tachi ni Hirowareta Otoko 2
        [VCB-Studio] Kami-tachi ni Hirowareta Otoko 2 [Web Preview 01-06][Ma10p_1080p][x265_flac].mkv | E=;T=Kami-tachi ni Hirowareta Otoko 2
        [VCB-Studio] Yuru Yuri 2 [Art Design01 Akari][Ma10p_1080p][x265_flac].mkv | E=;T=Yuru Yuri 2
        [XKsub&VCB-Studio] Go-Toubun no Hanayome SP1 [NCOP][Ma10p_1080p][x265_flac].mkv | E=
        // 以下仍是正片
        [Group] Show 05 [1080p][Group7].mkv | E=5
        [DBD-Raws][某动画][25-36TV+特典映像][BOX3][1080P][BDRip].mkv | E=25;N=36
        [Group] Show - 05 [Ver 2][1080p].mkv | E=5
        // 花絮写在方括号外
        [IrizaRaws] Blue Lock - 01 (BDRip 1920x1080 x264 10bit FLAC).mkv | T=Blue Lock;E=1
        [IrizaRaws] Blue Lock NCOP - 01 (BDRip 1920x1080 x264 10bit FLAC).mkv | T=Blue Lock;E=
        [IrizaRaws] Blue Lock Character PV - 01 (BDRip 1920x1080 x264 10bit FLAC).mkv | T=Blue Lock;E=
        [Kirion] AoButa - NCED - 01 (BD 1280x720 x264 QAAC).mp4 | T=AoButa;E=;A=AAC;R=720p
        [Beatrice-Raws] Sousou no Frieren 01 [BDRip 1920x1080 HEVC TrueHD].mkv | T=Sousou no Frieren;E=1
        [Beatrice-Raws] Sousou no Frieren (Creditless ED 01) [BDRip 1920x1080 HEVC TrueHD].mkv | T=Sousou no Frieren;E=
        [Beatrice-Raws] Sousou no Frieren (EP 01 web preview) [BDRip 1920x1080 HEVC TrueHD].mkv | T=Sousou no Frieren;E=
        [Yousei-raws] Nisekoi 2 03 [BDrip 1920x1080 x264 FLAC].mkv | T=Nisekoi 2;E=3
        [Yousei-raws] Nisekoi 2 (Creditless ED 3) [BDrip 1920x1080 x264 FLAC].mkv | T=Nisekoi 2;E=
        [smol] Monogatari - S01E01 (BD 1080p HEVC Opus) [23F0CB6A].mkv | T=Monogatari;S=1;E=1
        [smol] Monogatari - S01 NCED 01 - Kimi no Shiranai Monogatari (BD 1080p HEVC Opus) [6090B25D].mkv | T=Monogatari;S=1;E=
        Link Click - Season 1 Trailer 1.mkv | T=Link Click;S=1;E=
        [Snow-Raws] 22／7 MENU03-01 (BD 1920x1080 HEVC-YUV420P10 FLAC).mkv | T=22／7;E=
        [HYSUB]Shin Ikki Tousen[BDMenu][01][MP4][1280X720].mp4 | T=Shin Ikki Tousen;E=
        [Kaleido-subs] ATRI -My Dear Moments- - NCED1 - (BD 1080p HEVC x265 10-bit Opus 2.0) [D5306A53].mkv | T=ATRI -My Dear Moments-;E=
        [VCB-Studio] White Album [07 Movie Ver.][Hi10p_720p][x264_flac].mkv | T=White Album;E=
        [VCB-Studio] Tensei Shitara Slime Datta Ken 2nd Season [34(Non Telop Ver.)][Ma10p_1080p][x265_flac].mkv | S=2;E=34
        [AI-Raws&ANK-Raws] BanG Dream! It's MyGO!!!!! ノンクレジットED (BD HEVC 1920x1080 FLAC)[3518FE5D].mkv | T=BanG Dream! It's MyGO!!!!!;E=
        [DHR&DMG][TARI TARI][NCED Ver.1.0][BDRip][1080P][AVC_P10_FLAC].mkv | T=TARI TARI;E=;C=
        // 与花絮名称相同的普通单词
        Trailer Park Boys 05 [1080p].mkv | T=Trailer Park Boys;E=5
        The.Menu.2022.1080p.BluRay.x264-GRP.mkv | T=The Menu 2022;E=
        [Group] OP 985 [1080p].mkv | E=985
        [字幕组][某动画][05][1080P][ED2K].mkv | E=5
        [Group][Show][01-12][BDRip][TV+PV+CM].mkv | E=1;N=12
        // 没写 p 的分辨率
        [Mabors Sub]Show by Rock!![GB&BIG5](BDrip_1080_AVC_yuv420p10_FLAC).mkv | T=Show by Rock!!;E=;R=1080p;V=x264;B=10bit
        [Mabors Sub&MGRT] Aoki Hagane no Arpeggio -Ars Nova- Cadenza (BDRip 1080 HEVC-YUV420P10 FLAC) [GB&BIG5].mkv | E=;R=1080p
        [HorribleSubs] Parasyte - the maxim 1-24 [1080] (Unofficial Batch).mkv | T=Parasyte - the maxim;E=1;N=24;R=1080p
        [Group][One Piece][1080][1080P][GB].mkv | T=One Piece;E=1080;R=1080p
        [Group] Detective Conan - 720 [GB].mkv | E=720;R=
        [UQW+NutWorld] Babylon - Ep01 [BDRip1080p AVC-YUV420P10 FLAC].mkv | E=1;R=1080p;Q=BDRip
        Kanon 2006 Bluray Vol.1-5 Fin 1920x1080p24 x264 Hi10P FLAC-mawen1250.mkv | E=;R=1080p
        // 早期发布组的写法
        Toradora! EP01 [BD 1080p 23.976fps AVC-yuv420p10 FLAC] - VCB-Studio & mawen1250.mkv | T=Toradora!;E=1;G=VCB-Studio & mawen1250
        Toradora! CM01 [BD 720p 23.976fps AVC-yuv420p10 FLAC] - VCB-Studio & mawen1250.mkv | T=Toradora!;E=
        [VCB-S&philosophy-raws][Unlimited Fafnir][BDRIP][03][HEVC Main10P FLAC][1920X1080].mkv | T=Unlimited Fafnir;E=3;V=x265;B=10bit;R=1080p
        Whisper_of_the_Heart_(1995)_[1080p,BluRay,flac,dts,x264]_-_THORA.mkv | T=Whisper of the Heart (1995);G=THORA
        【极影字幕社】某动画 第03集 GB_CN HEVC10bit_opus 1080p.mkv | E=3;V=x265;B=10bit;A=OPUS
        【极影字幕社】★7月新番 某动画 第05话 GB 1080P MP4.mkv | T=某动画;E=5
        [neoHEVC] [v2] Slow Loop [Season 1] [BD 1080p x265 HEVC AAC].mkv | T=Slow Loop;S=1;G=neoHEVC
        [GM-Team][国漫][仙逆][Renegade Immortal][2023][172][AVC][GB][1080P].mp4 | T=仙逆;E=172;L=zh-Hans
        [GM-Team][国漫][第一序列 第2季][The First Order 2nd Season][2026][01][AVC][GB][1080P].mp4 | T=第一序列;S=2;E=1
        [Boku dake ga Inai Machi][01][BDRIP][1080P][H264_FLAC_AC3].mkv | T=Boku dake ga Inai Machi;E=1;G=
        [某某字幕组][01][1080P].mkv | T=;E=1;G=某某字幕组
        // 小数集与片名里的数字
        [DMG&LKSUB] Strike the Blood - 12.5 (Recap) [720p][BIG5].mkv | T=Strike the Blood;E=
        [MagicStar] Oretachi no Hakone Ekiden EP07.5 [WEBDL] [1080p] [JPN_SUB].mkv | T=Oretachi no Hakone Ekiden;E=
        [ANK-Raws] Classroom☆Crisis OVA 05.5.mkv | T=Classroom☆Crisis;S=0;E=
        Show.S01E05.5.1CH.1080p.mkv | S=1;E=5
        [BAWS] Detective Conan - 159「屋形船 釣りショック」(Remaster 1080p).mkv | T=Detective Conan;E=159
        [bonkai77] 5 Centimeters Per Second (2007) [DUAL-AUDIO] [x265] [HEVC] [10bit].mkv | T=5 Centimeters Per Second (2007);E=
        [Reaktor] 91 Days [1080p][BD][x265][10-bit][Dual-Audio].mkv | T=91 Days;E=
        [Group] 05 Title [1080p].mkv | E=5
        [IrizaRaws] Level 1 Dakedo Unique Skill de Saikyou Desu (BDRip 1920x1080 x264 10bit FLAC).mkv | T=Level 1 Dakedo Unique Skill de Saikyou Desu;E=
        [Group] Show 5 END [1080p].mkv | T=Show;E=5
        [Group] Show 5 GB [1080p].mkv | T=Show;E=5
        [HorribleSubs] Marginal#4: Kiss kara Tsukuru Big Bang - 05 [1080p].mkv | T=Marginal#4: Kiss kara Tsukuru Big Bang;E=5
        [Coalgirls]_Gochuumon_wa_Usagi_Desu_ka_Second_Season_03_(1280x720_Blu-ray_FLAC).mkv | T=Gochuumon wa Usagi Desu ka;S=2;E=3
        // 语言缩写
        Show.S01E05.pt.srt | L=por;T=Show
        Show.S01E05.por.srt | L=por
        Show.S01E05.pt_BR.forced.srt | L=por
        Show.S01E05.th.srt | L=tha
        Show.S01E05.vi.srt | L=vie
        Show.S01E05.ar.srt | L=ara
        Show.S01E05.id.srt | L=ind
        Show.S01E05.ind.srt | L=ind
        Show.S01E05.ms.srt | L=may
        Show.S01E05.es-419.srt | L=spa
        Show.S01E05.es-ES.srt | L=spa
        Show.S01E05.fr-CA.srt | L=fre
        Show.S01E05.de.srt | L=ger
        Show.S01E05.it.srt | L=ita
        Show.S01E05.en-US.srt | L=eng;D=
        Show.S01E05.en-GB.srt | L=eng;D=
        Show.S01E05.en_gb.srt | L=eng;D=
        Show.S01E05.ja-JP.srt | L=jpn;D=
        Show.S01E05.ko-KR.srt | L=kor;D=
        Show.S01E05.zh-Hant-TW.srt | L=zh-Hant;D=
        Show.S01E05.zh-HK.srt | L=zh-Hant;D=
        Show.S01E05.zh_TW.srt | L=zh-Hant;D=
        Show.S01E05.cmn-Hans.srt | L=zh-Hans
        Show.S01E05.tw.srt | L=zh-Hant
        Show.S01E05.Traditional.Chinese.srt | L=zh-Hant
        Show.S01E05.Chinese (Simplified).srt | L=zh-Hans
        Show.S01E05[Chinese (Traditional)].srt | L=zh-Hant
        Show.S01E05.Korean.srt | L=kor
        Show.S01E05.Vietnamese.srt | L=vie
        Show.S01E05.英文字幕.srt | L=eng
        Show.S01E05.日语.srt | L=jpn
        Show [05][韩语字幕].srt | L=kor
        Show [05][中文字幕].srt | L=zh
        Show.S01E05.en.hi.srt | L=eng;T=Show
        Show.S01E05.zh-CN.hi.srt | L=zh-Hans
        Show.S01E05.hin.srt | L=hin
        Show.S01E05.tr.srt | L=tur
        Show.S01E05.pl.srt | L=pol
        Show.S01E05.nl.srt | L=dut
        Show.S01E05.sv.srt | L=swe
        Show.S01E05.uk.srt | L=ukr
        Show.S01E05.zh.en.srt | L=zh;D=中英双语
        Show.S01E05.zh-CN.en.srt | L=zh-Hans;D=简英双语
        Show.S01E05.zh-Hant&en.srt | L=zh-Hant;D=繁英雙語
        Show.S01E05.chi_eng.srt | L=zh;D=中英双语
        Show.S01E05.eng.chs.srt | L=zh-Hans;D=简英双语
        Show.S01E05.chs-jpn.ass | L=zh-Hans;D=简日双语
        Show.S01E05.简体中文&日语.ass | L=zh-Hans;D=简日双语
        Show.S01E05.中文&英文.ass | L=zh;D=中英双语
        Show.S01E05.1080p.WEB-DL.x264-GRP.id.srt | L=ind;G=GRP
        Show.12.Fin.srt | L=;E=12
        Say.It.S01E05.mkv | T=Say It
        Dr.No.1962.srt | L=;M=Dr No 1962
        The.Office.UK.S01E05.srt | L=;T=The Office UK
        Finding.Id.S01E05.1080p.srt | L=;T=Finding Id
        中日战争.S01E05.mkv | L=;T=中日战争
        英文老师.S01E05.mkv | L=;T=英文老师
        天下无贼中英双字.srt | L=
        Show - 01.简繁.ass | L=zh;D=
        Show - 01.chs&cht.ass | L=zh;D=
        Show - 01 [简繁日内封字幕].ass | L=zh;D=中日双语
        Show - 01.eng-us.srt | L=eng
        Show - 01.scjp.ass | L=zh-Hans;D=简日双语

        // 集数后面直接跟分号或括号
        You're Under Arrest. TV S1 (1996) 05; DVD_480P.mp4 | S=1;E=5;R=480p;Q=DVD
        Hayate no Gotoku ! (TV S1 2007). 01; BD_720P.mp4 | S=1;E=1;T=Hayate no Gotoku !;Q=BD
        YuYu Hakusho. TV (1992) 001; BD_720P_h264_aac.mp4 | E=1;T=YuYu Hakusho. TV (1992);A=AAC
        OVA 2014-06-18 Ani-san - 1; BD_720P.mp4 | S=0;E=1
        Film 1999-04-24. CM 01; BD_480P.mp4 | E=
        Film 2015-11-21. IV 01; 1080P_h264_aac.mp4 | E=
        Show. TV (2012) 05.5; 1080P_h265_flac.mkv | E=
        [Grp] Steins;Gate 0 - 05 [1080p].mkv | E=5;G=Grp
        [Grp] CHAOS;HEAD 03 [720p].mkv | E=3
        【10月】与暗黑召唤师秘密恋爱中 12（完结）【TV版】.mp4 | E=12;T=与暗黑召唤师秘密恋爱中;G=
        【10月新番】某动画 12【1080P】.mp4 | E=12;T=某动画;R=1080p;G=
        Menu 01(Vol.1).mkv | E=
        Yuru Yuri 2 [Art Design01][1080p].mkv | E=;T=Yuru Yuri 2

        // 开头的分类说明与联合发布的发布组
        [jibaketa合成&音頻壓制][TVB粵語]藍色管弦樂 ／ Ao no Orchestra - 12 [粵語+無字幕][WEB 1920x1080 x264 AAC YUE].mkv | E=12;T=藍色管弦樂 ／ Ao no Orchestra;G=jibaketa合成&音頻壓制
        [Movie]白蛇2／Green Snake[WEB-MP4／4.42G][4K][国语中字].mkv | T=白蛇2／Green Snake;G=;L=zh;R=2160p
        [YMDR][国漫大电影][风语咒][The Wind Guardians][2018][Web-4K&1080p][HEVC][CHS-ENG].mkv | T=风语咒;G=YMDR;L=zh-Hans;D=简英双语
        [国语] 龙珠改 (Dragon Ball Kai) [1080p][HEVC][簡字][CHS][MKV][國語][国语][中文配音][中配版] (龍珠改).mkv | G=;L=zh-Hans
        【未央阁】【爱の夏字幕组】【高斯奥特曼】【22】【特克推进号出动（后篇）】.mkv | T=高斯奥特曼;E=22;G=未央阁
        [Athbul-Khayal][LowPower-Raws] Fruits Basket - Prelude [arabic][BD 1080P x265 Ma10p FLAC][4A28A2A6].mkv | T=Fruits Basket - Prelude;G=Athbul-Khayal
        [六一快乐][DBD制作组][喜羊羊与灰太狼／Pleasant Goat and Big Big Wolf][001-530TV全集][1080P][WEB-DL][H264].mkv | T=喜羊羊与灰太狼／Pleasant Goat and Big Big Wolf;E=1;N=530
        [动漫国字幕组x轻之国度字幕组]★OVA[噬血狂袭／Strike The Blood][OVA02][720P][简体][MP4].mkv | S=0;E=2;T=噬血狂袭／Strike The Blood

        // 合集、特别篇与第几部电影
        [CoolFansSub][冷番补完字幕组][我与我 两个绿蒂][わたしとわたし ふたりのロッテ][1991][TV 01-29Fin][720p][内封简繁中字].mkv | T=我与我 两个绿蒂;E=1;N=29;L=zh;D=
        [philosophy-raws][Samurai 7][BDRIP][1080p 10bit(HEVC)][TV 01-26+SP][Beta].mkv | T=Samurai 7;E=1;N=26
        [诸神字幕组][重返17岁][ReLIFE][BDRip][01-13全][简繁日文字幕][1080P][HEVC MKV].mkv | E=1;N=13;D=中日双语
        【动漫国&KNA&轻之国度字幕组】★07月新番[Re:从零开始的异世界生活][26-38+SP26-38(前半全集)][1080P][简体][MP4].mkv | E=26;N=38
        【极影字幕+轻之国度】笨蛋测验召唤兽2 OVA+第01-13集 GB_CN AV1_opus 1080p 翻新版.mkv | S=;E=1;N=13;T=笨蛋测验召唤兽2
        [UHA-WINGS][Asagao to Kase-san][OVA&MV][BDRip 1920x1080 AAC MKV].mkv | S=0;E=;T=Asagao to Kase-san
        [jibaketa]KimiSen 2 - SP (AT-X 1440x1080i AVC AAC).mkv | S=0;E=;T=KimiSen 2
        [Asenshi] Heya Camp - SP [BD 1080p AAC] [BD14E08E].mkv | S=0;E=;T=Heya Camp
        [LowPower-Raws] 劇場版 生徒会役員共 2 (BD 720P x265 Ma10p AAC).mkv | E=;T=劇場版 生徒会役員共 2
        [银色子弹字幕组][名侦探柯南][剧场版29 高速公路的堕天使][简日双语MP4][BDRIP][1080P].mkv | E=;T=名侦探柯南;L=zh-Hans;D=简日双语

        // 片名、别名与编号里的数字
        [7³ACG & ktnbytes] Hataraku Maou-sama!! はたらく魔王さま!! S2 [BDRip 1080p AV1 OPUS]  (The Devil is a Part-Timer! 2).mkv | S=2;E=
        [XKsub&VCB-Studio] SSSS.DYNAZENON [DTS Headphone X Sound Check 2][Ma10p_1080p][x265_flac].mkv | E=;T=SSSS.DYNAZENON
        SECL-2611.mkv | E=
        [FLE] Boku no Hero Academia S01v2 (BD 1080p HEVC x265 Opus) [Dual Audio].mkv | S=1;E=;T=Boku no Hero Academia
        [华盟字幕社&千夏字幕组][狼与香辛料_Spice and Wolf: Merchant Meets the Wise Wolf][第25v2话][1080p_AVC][简体].mkv | E=25

        [Skymoon-Raws] Shingeki no Kyojin - The Final Season - 15 [ViuTV][WEB-DL][1080p][AVC AAC].mp4 | S=;E=15;T=Shingeki no Kyojin - The Final Season
        Show.Season-2.E05.mkv | S=2;E=5

        // 正片的另一个版本和单独成括号的特典
        [VCB-Studio] Macross Frontier [01 (Deculture Ver.)][Ma10p_1080p][x265_flac].mkv | E=1;T=Macross Frontier
        [VCB-S&philosophy-raws][Date A Live][BDRIP][10(BDBOX Ver.)][Hi10P FLAC][1920X1080].mkv | E=10;T=Date A Live
        [VCB-Studio] PERSONA5 the Animation [27(Dark Sun...)][Ma10p_1080p][x265_flac_aac].mkv | E=27
        [DBD-Raws][Ultraman Omega][Special Recap][01][1080P][BDRip][HEVC-10bit][FLAC].mkv | E=;T=Ultraman Omega
        [DBD-Raws][Ultraman Omega][Interview][01][1080P][BDRip][HEVC-10bit][FLAC].mkv | E=;T=Ultraman Omega
        [1080P][DBD制作组&离谱Sub][龙珠GT][特典映像][01][Remux][AC3].mkv | E=;T=龙珠GT
        [1080P][DBD制作组&离谱Sub][龙珠GT][特别篇][悟空外传! 勇气的证明四星珠!][HEVC-10bit][简体内嵌][AC3].mkv | S=0;E=;T=龙珠GT

        // 语言
        [Kisssub&LPSub]Karakai Jouzu no Takagi-san S3[02][HEVC AAC][1080p][JPCH].mkv | S=3;E=2;L=zh;D=中日双语
        [TV版] 某动画 - 12 END [简／繁] (1080p H.264 AAC).mkv | E=12;L=zh;D=;T=某动画
        [华盟字幕社][热诚传说X／Tales of Zestiria the X][17-20][简][720P][MP4].mkv | E=17;N=20;L=zh-Hans
        [酷漫404][堀与宫村][01-13][1080P][BDrip][简日对白字幕+特效注解字幕(内嵌+外挂)][HEVC-10bit FLAC][MKV].mkv | L=zh-Hans;D=简日双语
        [DBD-Raws][Pigsy Eats Watermelon][1080P][BDRip][HEVC-10bit][CH&EN][FLAC].mkv | L=zh;D=中英双语
        [Haruhana&MingYSub] Watashi wo Tabetai, Hitodenashi - 10 [WebRip][HEVC-10bit 1080p][CHI_JPN].mkv | E=10;L=zh;D=中日双语
        """;

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (string line in Samples.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("//")) continue;
            int separator = line.LastIndexOf(" | ", StringComparison.Ordinal);
            data.Add(line[..separator], line[(separator + 3)..]);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ReadsSample(string name, string expected)
    {
        var parsed = FileNameParser.Parse(name, MediaScanner.GetKind(name)!.Value);
        var tags = parsed.Tags;
        using var scope = new AssertionScope();
        foreach (string item in expected.Split(';'))
        {
            string[] pair = item.Split('=', 2);
            string? actual = pair[0] switch
            {
                "S" => tags.Season?.ToString(CultureInfo.InvariantCulture),
                "E" => tags.Episode?.ToString(CultureInfo.InvariantCulture),
                "N" => tags.EpisodeEnd?.ToString(CultureInfo.InvariantCulture),
                "T" => tags.ShowName,
                "M" => parsed.MovieTitle,
                "R" => tags.Resolution,
                "Q" => tags.Quality,
                "V" => tags.VideoCodec,
                "B" => tags.BitDepth,
                "A" => tags.AudioCodec,
                "C" => tags.AudioChannel,
                "G" => tags.ReleaseGroup,
                "L" => tags.Language,
                "D" => tags.BilingualLabel,
                var key => throw new InvalidOperationException($"未知字段 {key}")
            };
            (actual ?? "").Should().Be(pair[1], "字段 {0}", pair[0]);
        }
    }
}
