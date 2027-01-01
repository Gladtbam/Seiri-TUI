using SeiriTUI.Models;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SeiriTUI.Services;

/// <param name="MovieTitle">按电影理解时的片名，不会把末尾数字当作集数截掉</param>
/// <param name="IsAlternateVersion">写明是某一集的另一个版本，如 "[23(Non Telop Ver.)]"</param>
/// <param name="IsExtra">写明是 PV、预告、NCOP 等花絮</param>
/// <param name="LeadingNumber">发布组前面的编号，如 "02 - [字幕组] 片名" 里的 2，没有算作集数，见 <see cref="MediaScanner.ResolveLeadingNumbers"/></param>
public sealed record ParsedName(MediaTags Tags, string? MovieTitle, bool IsAlternateVersion = false, bool IsExtra = false, int? LeadingNumber = null);

/// <summary>
/// 从文件名提取命名参数。
/// <para>
/// 先识别分辨率、编码等技术标签并把它们从工作文本中遮盖掉（长度不变，下标仍与原文对应），再查找季集标记。
/// 这样 1080p、H.264、5.1 中的数字不会被误认为集数，技术标签也不会混入标题或发布组。
/// </para>
/// </summary>
public static partial class FileNameParser
{
    private const char Mask = '\u0001';
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Before = "(?<![a-z0-9])";
    private const string After = "(?![a-z0-9])";
    private const string Inside = "(?<=[^a-z0-9])"; // 与 Before 相同，但不能在开头：8-Bit Christmas、Opus 是片名
    private const string Separator = @"[\s._\-]";
    private const string ChineseDigits = "[一二三四五六七八九十百零〇两]{1,5}";
    private const string EastAsian = @"[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}]";

    // ---------- 技术标签 ----------

    // 1080p、1080p60、HD1080P、1920x1080p24、4K、HD1080、[1080 HEVC]。HD、BDRip 这类前缀不算在内，留给来源识别。
    [GeneratedRegex($@"{Before}(?:(?<width>\d{{3,4}})x(?<height>\d{{3,4}})(?:[pi](?:\d{{2,3}})?)?|(?<k>[48]k)){After}|(?<={Before}(?:[fu]?hd|(?:bd|web|dvd|tv)(?:-?rip)?|web-?dl)?)(?<h>4320|[12]\d{{3}}|[3-9]\d{{2}})[pi](?:\d{{2,3}}(?:fps)?)?{After}|(?:(?<={Before}hd)(?<h>1080|720){After}|(?<=[\[(]\s*)(?<h>2160|1080|720|480)(?=\s+(?!end|fin)[a-z]))", Options)]
    private static partial Regex ResolutionRegex();

    // 没写 p 的 "[1080]"、"(BDRip 1080 HEVC)"。只有文件名里没有其他分辨率时才查找，否则 "[1080][1080P]" 的前者是集数。
    [GeneratedRegex(@"(?<=(?:\u0001[\s._\-,]+|[\[(]\s*))(?<h>2160|1080|720|480)(?=[\s._\-,]*[\])\u0001])", Options)]
    private static partial Regex BareResolutionRegex();

    // 括号里的 [WEB]、[Web 1080p] 一定是来源；不在括号里的见 BareWebRegex。
    [GeneratedRegex($@"{Before}(?:(?<bdrip>(?:uhd-?)?b[dr]{Separator}?rip)|(?<bd>blu{Separator}?ray|(?:uhd-?)?bd(?:-?(?:remux|mv|iso|box))?)|(?<webdl>web{Separator}?dl)|(?<webrip>web{Separator}?rip)|(?<hdtv>u?hdtv(?:rip)?)|(?<tvrip>tv-?rip)|(?<dvdrip>dvd-?rip)|(?<dvd>dvd(?:-?(?:remux|iso|box))?)|(?<=[\[(]\s*)(?<webdl>web)(?=\s*[\])]|[\s._]+\u0001)){After}", Options)]
    private static partial Regex QualityRegex();

    // 单独的 WEB（Scene 命名里指 WEB-DL）也可能是标题里的单词，如 Charlotte's Web，所以只在标题之后查找，
    // 并且要求全大写，或紧跟在其他技术标签后面。
    [GeneratedRegex(@"(?<![a-zA-Z0-9])(?<webdl>WEB|(?<=\u0001[\s._\-](?:[a-zA-Z0-9]{2,5}[\s._\-])?)[wW]eb)(?![a-zA-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex BareWebRegex();

    // 索引站改名时常把点换成空格，所以也接受 "H 264"。"HEVC10bit"、"HEVC10" 的色深留给下一步。Hi444PP 是 x264 的一种规格。
    [GeneratedRegex($@"{Inside}(?:(?<x265>[xh][\s._]?265|hevc)|(?<x264>[xh][\s._]?264|avc|hi444pp?)|(?<av1>av1)|(?<vp9>vp-?9))(?:{After}|(?=10(?:-?bits?)?{After}))", Options)]
    private static partial Regex VideoCodecRegex();

    // "10 bit" 中间是空格或点时，前面必须也是技术标签（HEVC 10 bit），否则可能是标题。
    [GeneratedRegex($@"{Inside}(?:(?<bits>8|10|12)-?bits?|(?<=\u0001[\s._\-\[(]*)(?<bits>8|10|12)[\s._]bits?|(?:yuv)?4[024]{{2}}p(?<bits>8|10|12)|(?<x265>ma(?:444-)?10p|main[\s._\-]?10p?)|(?<x264>hi10p?|high[\s._\-]?10)|p(?<bits>8|10)|(?<=\u0001)(?<bits>10)){After}", Options)]
    private static partial Regex BitDepthRegex();

    // 音频编码后常直接跟声道数，如 AAC2.0、DDP5.1，所以末尾只排除字母。
    // VCB-Studio 用 "x265_2flac" 表示两条音轨。
    // DD 只有后面跟着声道数时才是 Dolby Digital；DDP、DDPA（带 Atmos）是 Dolby Digital Plus。
    [GeneratedRegex($@"{Inside}\d?(?:(?<eac3>e-?ac-?3|ddpa?|dd\+)|(?<ac3>ac-?3|dd(?=[\s.]?[1-7][\s.][01](?!\d)))|(?<truehd>true-?hd)|(?<dts>dts(?:-?hd)?(?:[\s.\-]?(?:(?:ma|hra?|es)(?![a-z])|x(?![a-z0-9])))?)|(?<flac>flac)|(?<aac>q?aac)|(?<opus>opus)|(?<mp3>mp3)|(?<vorbis>vorbis)|(?<pcm>l?pcm))(?:x\d+)?(?![a-z])", Options)]
    private static partial Regex AudioCodecRegex();

    // 5.1、6ch，以及紧跟在音频编码后的 "5 1"（点被换成了空格）
    [GeneratedRegex($@"(?<!\d|\d\.|ver\.\s?)(?:7\.1|6\.1|5\.1|2\.1|2\.0|1\.0)(?!\d|\.\d)|{Before}(?<count>[1268])ch{After}|(?<=\u0001[\s.]?)(?<main>[1-7])\s(?<sub>[01])(?!\d)", Options)]
    private static partial Regex AudioChannelRegex();

    // 没有对应命名参数、但同样不属于标题的内容：CRC 校验码、内封字幕数量、帧率、色彩标准（"DoVi_P8.1" 是杜比视界的规格）、容器名，以及日期（其中的数字不是集数）。
    [GeneratedRegex($@"[\[(](?:[0-9a-f]{{8}}|\d{{6}})[\])]|{Before}(?:srt|ass|pgs|sub)x\d+{After}|{Before}\d{{2,3}}(?:\.\d+)?\s?fps{After}|{Before}bt\.?(?:601|709|2020){After}|{Before}(?:dovi|dv|dolby[\s._]?vision)[\s._]*p(?:rofile)?[\s._]?\d(?:\.\d)?{After}|\[(?:mp4|mkv|ass|srt|v\d|fin|end)\]|(?<!\d)(?:19|20)\d\d(?<sep>[.\-_])(?:0[1-9]|1[0-2])\k<sep>(?:0[1-9]|[12]\d|3[01])(?!\d)", Options)]
    private static partial Regex NoiseRegex();

    // ---------- 季集标记 ----------

    // 多集的后半部分：E01-E03、E01E02、E01 & E02、E01.E02。只用空格或点隔开时要求至少两位数，避免把 "S01E01 E3 Special" 当成多集。
    private const string NextEpisode =
        @"(?:(?:\s*[-~&+]\s*(?:s\d{1,4})?ep?(?<end>\d{1,4})|(?:s\d{1,4})?ep?(?<end>\d{1,4})|[\s._]+(?:s\d{1,4})?ep?(?<end>\d{2,4}))(?!\d))+";

    // 12.5 这样的插播集不是第 12 集；"E05.5.1CH" 里的 5.1 是声道。
    private const string NotHalf = @"(?!\.\d(?![\d.]))";

    // S01E02、S01E01-E03、S01E01E02E03、S01E01-03、S2024E05。连写多集时 end 取最后一个。
    [GeneratedRegex($@"{Before}s(?<s>\d{{1,4}}){Separator}*ep?{Separator}*(?<e>\d{{1,4}})(?!\d){NotHalf}(?:v\d+)?(?:{NextEpisode}|[-~&+](?<end>\d{{1,4}}){After})?", Options)]
    private static partial Regex SeasonEpisodeRegex();

    // 1x05、1x05-06、1x05-1x06
    [GeneratedRegex($@"{Before}(?<s>\d{{1,2}})x(?<e>\d{{2,3}})(?:v\d+)?(?:[-~](?:\d{{1,2}}x)?(?<end>\d{{2,3}}))?{After}", Options)]
    private static partial Regex CrossRegex();

    // E05、EP05、Episode 05，可带范围或连写多集（E01-E03、E01E02）
    [GeneratedRegex($@"{Before}(?:e|(?:episodes?|eps?){Separator}*)(?<e>\d{{1,4}})(?!\d){NotHalf}(?:v\d+)?(?:{NextEpisode}|\s*[-~]\s*(?:episode|ep?)?[\s._]*(?<end>\d{{1,4}}){After})?", Options)]
    private static partial Regex EpisodeRegex();

    // 第5集、第1-3話、第十二话、第一至三集、05话。排除"第一集团""第一回忆"等普通词语，以及表示总数的"全12集""更新至12集"。
    private const string EpisodeUnit = "(?:[话話](?![剧劇])|集(?![团團合结結]))";
    [GeneratedRegex($@"第\s*(?<e>\d{{1,4}}|{ChineseDigits})(?:v\d)?\s*(?:[-~至到]\s*第?\s*(?<end>\d{{1,4}}|{ChineseDigits})\s*)?(?:{EpisodeUnit}|回(?![忆憶合归歸]))|(?<!\d|\dv|\d[.\-~]|[全共至到]\s*)(?<e>\d{{1,4}})(?:[-~](?<end>\d{{1,4}}))?\s*{EpisodeUnit}", Options)]
    private static partial Regex CjkEpisodeRegex();

    // OVA 3、SP01、Special - 02。"S1 + OVA2" 是合集说明，不算。
    [GeneratedRegex($@"{Before}(?<![+,]\s*)(?:ova|oad|oav|sp|specials?){Separator}*(?<e>\d{{1,3}})(?:v\d+)?{After}{NotHalf}", Options)]
    private static partial Regex SpecialEpisodeRegex();

    // 不带集号的特别篇。sp/special 可能是普通单词，只有单独在括号里或 " - SP" 这样单独成段时才算。
    // mixed："OVA+第01-13集" 是合集，不归入特别篇。
    // "[S1-S2 + OAD/OVA]" 同样是合集。"[26(SP)]" 与 "[14(OVA)]" 一样是特别篇。
    [GeneratedRegex($@"{Before}(?<![+,]\s*(?:(?:ova|oad|oav|sp)\s*[/／_&、]\s*)?)(?:ova|oad|oav){After}(?<mixed>\s*\+\s*(?:第|\d))?|(?<=\[\s*\d{{1,4}}\s?\()sp(?=\)\s*\])|\[\s*(?:(?:mini|tv)[\s_]+)?(?:sp|specials?|特别篇|特別篇)\s*\]|(?<=\s-\s+)(?:sp|specials?)(?=\s*(?:$|[\[(\u0001]))", Options)]
    private static partial Regex SpecialMarkerRegex();

    // " - 05"、" - 01-03"、"_-_05"。"[01 - 50]"、"Show 01 - 12" 是范围，见 BracketedNumberRegex 和 BareNumberRegex。
    [GeneratedRegex(@"(?<=[\s_])(?<!\[\s*\d{1,4}\s|(?<!season|part|vol|volume|cour|disc|box)[\s_]01\s)-[\s_]*(?<e>\d{1,4})(?:v\d+)?(?:[-~](?<end>\d{1,4})(?:v\d+)?)?(?=$|[\s\[\](_「『;\u0001]|\.(?!\d))", Options)]
    private static partial Regex DashedNumberRegex();

    // [05]、[01-12]、[13 END]、[01+]、[27(副标题)]、[01-12TV全集+SP]、[TV 01-29Fin]
    [GeneratedRegex(@"\[\s*(?:tv\s*(?=\d+\s*[-~]))?(?<e>\d{1,4})(?:v\d+)?(?:\s*[-~]\s*(?<end>\d{1,4})(?:v\d+)?)?(?:[\s_\-+&]*(?:end|fin|完结|完|tv|全集?|合集|sp|ova|oad|oav|特典映像)|\+(?:sp|ova|oad|oav)\d{1,3}(?:[-~]\d{1,3})?)*\+?\s*(?:\([^()\[\]]*\)\s*)?\]", Options)]
    private static partial Regex BracketedNumberRegex();

    // #05、#01-#12。"Marginal#4" 是片名。
    [GeneratedRegex(@"(?:(?<![a-z0-9])#\s?|#(?=\d{2})|(?<=ova|oad|oav)#)(?<e>\d{1,4})(?!\d|\.\d)(?:[-~]#?(?<end>\d{1,4})(?!\d))?", Options)]
    private static partial Regex HashNumberRegex();

    // 前后有分隔符的独立数字，两三位数字也可以直接跟在汉字或假名后面（某剧05）。
    // 排除 12.5 这样的小数、Part 2、Vol.1、No. 8、片名末尾单独的 0，以及 100-nin、29-sai 这样的词和 SECL-2611 这样的编号。
    // 单个数字后面紧跟文字括号或英文单词时是片名的一部分（Yuru Yuri 2 [Art Design01]、Level 1 Dakedo）；集数通常写成 02。
    // 两位以上的数字可以直接跟着括号（某剧 05[1080P]），一位数只有写明完结时才可以。
    // "Show 01 - 12 [Batch]" 是范围；"Mob Psycho 100 - 05" 不是，"Season 02 - 01"、"Cyborg 009 - 05" 也不是，所以只认从 01 开始的。
    [GeneratedRegex($@"(?:(?<![^\s._\-\[(~])|(?<={EastAsian})(?=\d{{2,3}}(?!\d)))(?<!\d\.|{Before}(?:part|vol|volume|cour|movies?|discs?|seasons){Separator}*(?:\d{{1,3}}[\s_]*[-~&+_][\s_]*)?|{Before}season{Separator}*\d{{1,2}}[\s_]*[&+][\s_]*|{Before}no\.\s?)(?!0(?!\d)|(?<=[a-z]-)\d{{4}}|(?-i:[1-9]\d*-[a-z])|\d\s*\[[^\[\]\u0001]*\p{{L}}[^\[\]\u0001]*\]|[1-9][\s_]+(?!(?:end|fin|raw|final|uncensored|uncut|web|chs|cht|gb|big5|sc|tc|jpn?|eng?|multi|sub|dub|v\d){After})[a-z])(?<e>\d{{1,4}})(?:v\d+)?(?:[-~](?<end>\d{{1,4}})(?:v\d+)?|(?<=[\s_]01)\s-\s(?<end>\d{{2,4}})(?=\s*(?:$|[\[(\u0001])))?(?=$|[\s._\-\])~;\u0001]|(?<=\d\d|v\d)[\[(]|\((?:完结|完|end|fin)\))(?!\.\d)", Options)]
    private static partial Regex BareNumberRegex();

    // [12.5]、" - 12.5"、"EP12.5"：总集篇等插播内容，没有对应的整数集号。后面直接是标签或结尾时，片名到这里为止。
    [GeneratedRegex($@"(?:(?<=\[\s*|[\s_]-[\s_]*)|{Before}(?:s\d{{1,2}})?(?:ep?|ova|oad|oav|sp)[\s_]*)\d{{1,4}}\.\d{{1,2}}(?!\d)(?<last>(?:v\d+)?[\s_]*(?:$|[\[(\u0001]))?", Options)]
    private static partial Regex DecimalNumberRegex();

    // 片名之后的括号里是花絮，其中的数字不是集数：[NCOP01]、[NCED04_EP07]、[Menu01_2]、[Character PV 01]、[EP01-06 Summary]。
    // [07 Movie Ver.] 是片段的不同版本，算；[24(NCED Ver.)] 是正片的另一个版本，不算，见 AlternateVersionRegex。
    [GeneratedRegex($@"^(?!\s*\d).*{Before}(?:(?:(?:nc)?(?:op|ed)|pv|cm|iv|mv|previews?|trailers?|teasers?|spots?|interviews?|collections?|creditless|eyecatch(?:es)?|making|karaoke|songs?|mini|events?|stage|drama|radio|digest|summary)(?![a-z])|menu|comment)|^\s*\d{{1,4}}\s+\p{{L}}[^()]*{Before}ver(?:\.|sion)?\s*$", Options)]
    private static partial Regex ExtraRegex();

    // 正片的另一个版本：[23(Non Telop Ver.)]、[01 (Deculture Ver.)]。集数照常识别（有的发布整季都写成 [01(BDBOX Ver.)]），
    // 只有与 [23] 重名时才让出名称。
    [GeneratedRegex($@"\[\s*\d{{1,4}}(?:v\d+)?\s*\([^()\[\]]*{Before}ver(?:\.|sion)?\s*\)\s*\]", Options)]
    private static partial Regex AlternateVersionRegex();

    // 单独成段的花絮名称，不要求在方括号里："Show NCOP - 01"、"Show (Creditless ED 01)"、"Show - S01 NCED 01 - 歌名"、"[Menu][01]"。
    // interview、特典映像等只有单独在括号里才算（[Interview][01]）。
    // 后面必须是编号、标签或结尾，避免误伤片名（Trailer Park Boys）；"TV+PV+CM" 是合集说明，不算。
    [GeneratedRegex($@"{Inside}(?<![+,&|／]\s*|\[\s*\d+\s?\()(?:(?:character|web|special|bd)[\s_]+)?(?:nc[\s_\-]?(?:op|ed)|(?:creditless|uncredited|textless|ノンクレジット|ノンテロップ)(?:[\s_]*(?:op|ed|opening|ending))?|non[\s\-]?telop[\s_]+ver\.?|(?:bd|dvd)?menu|(?-i:PV|CM)[\s_]+collection|(?-i:PV|CM|MV|OP|ED(?!2K)|(?<=\.\s)IV(?=\s\d))|trailer|teaser|preview|yokoku|[予预預]告[編编篇片]|logo|(?<=\[\s*)(?:interview|tokuten|(?:special[\s_]+)?recap|特典(?:映像)?|映像特典)(?=\s*\]))集?(?:{Separator}*\d{{1,3}}(?:[-_]\d{{1,2}})?(?:v\d|[a-z])?{After})?(?=[\s_.]*(?:$|[\[\]();\u0001])|[\s_]+-[\s_])", Options)]
    private static partial Regex ExtraLabelRegex();

    // 放在单独文件夹里的花絮常常没有片名："OP 01 歌名.mkv"、"NCED2.mkv"。三位数的更可能是片名缩写（OP 985）。
    [GeneratedRegex(@"\A(?:(?:NC)?(?:OP|ED)|PV|CM)[\s_]?\d{1,2}[ab]?(?:v\d)?(?=$|[\s_])", RegexOptions.CultureInvariant)]
    private static partial Regex LoneExtraRegex();

    // 整个文件名就是花絮名称加编号，没有片名："Menu 01(Vol.1)"、"NCOP1"、"PV 02 [1080p]"。"OP 985" 可能是片名缩写，不算。
    [GeneratedRegex(@"^\s*(?:nc[\s_\-]?(?:op|ed)|creditless|(?:bd|dvd)?menu|(?-i:PV|CM|MV|IV)|trailer|teaser|preview|logo)[\s._\-]*\d{1,2}(?=$|[\s._\-\[\]();\u0001])", Options)]
    private static partial Regex OnlyExtraRegex();

    // 其他"名称 + 编号"也是花絮（[Liella no Uta 01]、[Art Design01]），除非名称本身表示季集或版本（[EP05]、[S2 05]、[TV 05]、[BOX1]）。
    [GeneratedRegex($@"^\s*(?!(?:s|season|ep?|eps?|episodes?|tv|ova|oad|oav|sp|specials?|part|vol|volume|box|disc|ver|version){Separator}*\d|第)(?:\p{{L}}|\u0001+\s+\p{{L}}).*\d{{1,3}}(?:[-~]\d{{1,3}})?\s*(?:\([^()]*\)\s*)?$", Options)]
    private static partial Regex NumberedExtraRegex();

    // 综艺的"第5期"是集数，动画的"第二期"是季。没有其他集数写法、用阿拉伯数字且不是花絮时才当作集数。
    [GeneratedRegex($@"第\s*(?<e>\d{{1,4}})\s*期(?!.*{Before}(?:nc(?:op|ed)|op|ed|pv|cm|menu)(?![a-z]))", Options)]
    private static partial Regex IssueRegex();

    // "The Final Season - 15" 里的 15 是集数，所以 season 与数字之间不能是 " - "。
    // S2、S03P01（第 3 季第 1 部分）、Season 2、2nd Season、Second Season、"Darkness 2nd [01]"、第2季、第二期、2期，以及合集的 S1-S3
    [GeneratedRegex($@"{Before}(?:s|season[\s._]*-?)(?<s>\d{{1,3}})(?:v\d|p\d{{1,2}}|[-+~](?:s\d{{1,2}}|[1-9](?!\d)))?{After}|{Before}(?<s>\d{{1,2}}(?=st|nd|rd|th)|first|second|third|fourth|fifth)(?:st|nd|rd|th)?[\s._\-]+season{After}|{Before}(?<s>[2-9])(?:nd|rd|th)(?=\s*(?:\[|-\s))|第\s*(?<s>\d{{1,3}}|{ChineseDigits})\s*[季期]|(?<![\d全共第])(?<s>[2-9])期", Options)]
    private static partial Regex SeasonRegex();

    // ---------- 标题与发布组 ----------

    // 下载站加在最前面的网址，如 "www.example.com - "、"[某某网www.example.com]"，既不是标题也不是发布组。
    [GeneratedRegex($@"^\s*(?:\[(?:[^\[\]]*www\.[^\[\]]*|\s*[\w\-]+\.(?:com|net|org|cc|vip|xyz)\s*)\]|[^\s\[\]._\-]*(?<![a-z0-9])www\.[\w\-]+\.[a-z]{{2,6}}){Separator}*(?=.)", Options)]
    private static partial Regex SitePrefixRegex();

    // 年份与技术标签之间的版本、平台说明（The Matrix 1999 PROPER 1080p），不属于片名。
    // 前面必须有年份，因此可以放心使用 MAX、NF 这样的短标识。
    [GeneratedRegex($@"(?<=(?:19|20)\d\d[\s._\-)\]]+)(?:(?:amzn|nf|dsnp|hmax|max|atvp|hulu|pcok|pmtp|cr|it|stan|baha|b-global|uhd|[fu]?hd|hq|hdr(?:10)?(?:\+|p|plus)?|dv|dovi|sdr|hlg|remux|proper|repack\d?|rerip|internal|limited|multi|dual(?:[\s._\-]audio)?|国语|國語|粤语|粵語|国粤双语){After}[\s._\-(\[]*)+$", Options)]
    private static partial Regex ReleaseFlagsRegex();

    // 开头的发布组。前面可能还有只含技术标签或日期的括号，如 "[1080P][DBD-Raws]"、"[Group][WEB][1080p] Show"，一并跳过。
    [GeneratedRegex(@"^(?:\s*(?:\[[\s_\u0001]+\]|\u0001+))*(?:\s*(?<group>\[([^\[\]]+)\])\s*(?:★[^★]*★|★?\d{1,2}月新番[\s★]+)?(?:\s*(?:\[[\s_\u0001]+\]|\u0001+))*)?")]
    private static partial Regex LeadingBracketRegex();

    // 开头连续的括号里，既不是发布组也不是片名的分类说明，如 "[10月新番]"、"[字幕组][国漫]"、"[字幕组][粤语]"、"[Movie]"。
    [GeneratedRegex(@"(?<=^(?:\s*\[[^\[\]]*\])*\s*\[)\s*(?:\d{1,2}月(?:新?番)?|[国國]漫(?:大?[电電]影)?|[日美]漫|[动動]漫|movies?|[简簡繁][体體]中文[^\[\]]*|[动動][画畫]|tv版|(?:tvb)?(?:[国國粤粵日][语語]|[国國粤粵中]配)(?:配音|版)?)\s*(?=\])", Options)]
    private static partial Regex LeadingCategoryRegex();

    // "02 - [字幕组] 片名"、"03. [字幕组][片名]"：合集里用来排列顺序的编号，写在发布组前面。
    [GeneratedRegex(@"^\s*(?<n>\d{1,3})(?:\s*[-.、_]\s*|\s+)(?=\[(?<group>[^\[\]]+)\](?<rest>.+))")]
    private static partial Regex LeadingNumberRegex();

    // "02 - 片名"、"03. 片名"：同上，但没有发布组，单独看无法与 "集数 - 单集标题" 区分。
    [GeneratedRegex(@"^\s*\d{1,3}(?:\s+[-–—]\s+|\s*[.．、]\s*|_)(?=[^\s\d])")]
    private static partial Regex OrderPrefixRegex();

    /// <summary>去掉片名或文件夹名称开头的排列编号（"02 - 片名"），没有编号时返回 null。</summary>
    public static string? WithoutOrderPrefix(string title) => OrderPrefixRegex().Match(title) is { Success: true } prefix ? title[prefix.Length..] : null;

    private static string MaskLeadingCategories(string text) => text.TrimStart().StartsWith('[') ? MaskAll(text, LeadingCategoryRegex(), out _) : text;

    // 联合发布时排在后面的其他发布组："[未央阁][爱の夏字幕组][片名]"、"[Athbul-Khayal][LowPower-Raws] 片名"。
    [GeneratedRegex(@"\G\s*\[[^\[\]\u0001]*(?:字幕[组組社]|[制製]作[组組]|[汉漢]化[组組]|[压壓][制製][组組部]|[发發][布佈][组組]|工作室|-raws?|-subs?|fansubs?)\s*\]", Options)]
    private static partial Regex AnotherGroupRegex();

    // 明显是发布组而不是片名的名称
    [GeneratedRegex(@"[&＆@]|字幕|汉化|漢化|压制|搬运|sub|raws?(?![a-z])|studio|fans", Options)]
    private static partial Regex GroupNameRegex();

    [GeneratedRegex(@"\s-(?![\s\-])(?:(?!\s-).)*[^\s\-]-$")]
    private static partial Regex DashedSubtitleRegex();

    // 连续两个以上的技术标签
    [GeneratedRegex(@"\u0001+[\s._\-]+\u0001+")]
    private static partial Regex TagRunRegex();

    [GeneratedRegex(@"\[([^\[\]]+)\]")]
    private static partial Regex BracketRegex();

    [GeneratedRegex(@"\[([^\[\]]+)\]$")]
    private static partial Regex TrailingBracketRegex();

    // "-VARYG"、"-VARYG (别名, Multi-Subs)"。横线后有空格时可能是单集标题，
    // 所以要求紧跟在标签的括号后面，并且只有一个词："[1080p]_-_THORA"、"[BD 720p] - VCB-Studio & mawen1250"。
    [GeneratedRegex(@"(?<=[\])\u0001][\s_]*)-[\s_]+(?<group>[\p{L}\p{N}][^\s&]*(?:\s?&\s?[^\s&]+)*)$|-(?<group>[\p{L}\p{N}][\p{L}\p{N}&＆@_+ \-]*)(?:\s\(.*\))?$")]
    private static partial Regex TrailingDashGroupRegex();

    [GeneratedRegex(@"(?<!\d)\.|\.(?!\d)")]
    private static partial Regex SeparatorDotRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static ParsedName Parse(string fileName, MediaKind kind)
    {
        string original = Path.GetFileNameWithoutExtension(fileName);
        string name = SitePrefixRegex().Replace(NormalizeSymbols(original), "");
        string text = name;

        text = MaskAll(text, NoiseRegex(), out var noise);
        text = MaskAll(text, ResolutionRegex(), out var resolutions);
        text = MaskAll(text, QualityRegex(), out var qualities);
        text = MaskAll(text, VideoCodecRegex(), out var videoCodecs);
        text = MaskAll(text, AudioCodecRegex(), out var audioCodecs);
        text = MaskAll(text, BitDepthRegex(), out var bitDepths);
        text = MaskAll(text, AudioChannelRegex(), out var audioChannels);
        if (resolutions.Count == 0) text = MaskAll(text, BareResolutionRegex(), out resolutions);
        text = MaskAll(text, SubtitleLanguage.Bracketed(), out var languages);
        int contentEnd = text.Length;
        if (kind == MediaKind.Subtitle)
        {
            contentEnd = SubtitleLanguage.TrimSuffixes(text).Length;
            text = text[..contentEnd].PadRight(text.Length, Mask);
        }

        int? leadingNumber = null;
        if (LeadingNumberRegex().Match(text) is { Success: true } order && IsPlainText(order.Groups["group"].Value) && HasLetter(order.Groups["rest"].Value))
        {
            leadingNumber = Number(order.Groups["n"]);
            text = text[order.Length..].PadLeft(text.Length);
        }

        // 开头的方括号是发布组，除非里面只有数字、技术标签或分类说明。
        text = MaskLeadingCategories(text);
        int start = 0;
        string? releaseGroup = null;
        var leading = LeadingBracketRegex().Match(text);
        if (HasLetter(leading.Groups[1].Value))
        {
            releaseGroup = Slice(name, leading.Groups[1]).Trim();
            start = leading.Length;
            while (AnotherGroupRegex().Match(text, start) is { Success: true } another) start += another.Length;
        }
        else start = leading.Groups["group"].Success ? leading.Groups["group"].Index : leading.Length;

        noise.RemoveAll(m => name[m.Index] is not ('[' or '(')); // 日期等可能是片名的一部分，带括号的校验码不是
        languages.RemoveAll(m => name[m.Index] != '['); // "Show[GB&BIG5](BDRip…)"：圆括号里的 (it) 之类可能是片名
        int techStart = FirstIndex(start, contentEnd, noise, resolutions, qualities, videoCodecs, bitDepths, audioCodecs, languages);
        if (ReleaseFlagsRegex().Match(text[..techStart]) is { Success: true } flags && flags.Index > start) techStart = flags.Index;
        var seasons = SeasonRegex().Matches(text, start).ToList();
        var extraLabel = LoneExtraRegex().Match(text);
        bool hasExtraLabel = extraLabel.Success;
        if (!hasExtraLabel)
        {
            // 前面没有片名时，OP 之类更可能就是片名本身（OP 985）。
            extraLabel = ExtraLabelRegex().Match(text, start);
            hasExtraLabel = extraLabel.Success && CleanTitle(name, start, extraLabel.Index) is not null;
        }
        var marker = FindEpisode(text, start, techStart, seasons, hasExtraLabel, out bool isExtra);
        bool special = marker is { Kind: MarkerKind.Special };
        // 特别篇统一归入第 0 季，否则 "S2 [SP01]" 会与第 2 季第 1 集重名。
        int? season = special ? 0 : marker?.Season;
        int titleLimit = text.Length;
        // "10-bit 1080p HEVC BDRip [S1-S3 + OVA]"：季集写在一串技术标签之后，片名到标签为止。
        if (TagRunRegex().Match(text, start) is { Success: true } run) titleLimit = run.Index;
        int bracket = FirstBracket(text, start, Math.Min(marker?.Index ?? techStart, seasons.FirstOrDefault()?.Index ?? text.Length));
        int titleEnd = Math.Min(Math.Min(marker?.Index ?? techStart, titleLimit), bracket);
        // 没有集数时，片名到花絮名称（Show NCOP 01）或小数集（Show - 12.5）为止。
        if (marker is null)
        {
            if (hasExtraLabel) titleEnd = Math.Min(titleEnd, extraLabel.Index);
            if (DecimalNumberRegex().Match(text, start) is { Success: true } half && half.Groups["last"].Success) titleEnd = Math.Min(titleEnd, half.Index);
        }
        // "Show - 26 (S01E26)"：同一集写了两次，片名到第一次为止。
        if (DashedNumberRegex().Match(text, start) is { Success: true } dashed && Number(dashed.Groups["e"]) == marker?.Episode)
            titleEnd = Math.Min(titleEnd, dashed.Index);
        // "第5期"已经当作集数时，不再当作季。
        if (seasons.FirstOrDefault() is { } seasonMatch && seasonMatch.Index != marker?.Index && Number(seasonMatch.Groups["s"]) is { } separateSeason)
        {
            // "某剧.第一季.S01E05"：以集数标记里的季为准，但片名同样到"第一季"为止。
            if (season is null || CleanTitle(name, start, seasonMatch.Index) is not null) titleEnd = Math.Min(titleEnd, seasonMatch.Index);
            season ??= separateSeason;
        }
        if (marker?.Season is null && SpecialMarkerRegex().Match(text, start) is { Success: true } specialMarker)
        {
            if (!specialMarker.Groups["mixed"].Success) season = 0;
            titleEnd = Math.Min(titleEnd, specialMarker.Index);
        }

        string? title = CleanTitle(name, start, titleEnd);
        // "★剧场版[片名]"：括号前只有分类说明时，片名在括号里。
        if (title?.Trim('★', ' ') is null or "" || LabelRegex().IsMatch(title.Trim('★', ' '))) title = FindBracketedTitle(name, text, start) ?? title;
        // "[片名][01][1080p]"：没有发布组，第一个括号就是片名。
        if (title is null && releaseGroup is not null && !GroupNameRegex().IsMatch(releaseGroup)) (title, releaseGroup) = (releaseGroup.Replace('_', ' '), null);
        string? movieTitle = CleanTitle(name, start, Math.Min(techStart, bracket)) ?? title;

        if (qualities.Count == 0 && BareWebRegex().Match(text, titleEnd) is { Success: true } web)
        {
            qualities.Add(web);
            text = MaskMatches(text, qualities);
        }

        releaseGroup ??= FindTrailingGroup(name, text, titleEnd,
            LastEnd(resolutions, qualities, videoCodecs, bitDepths, audioCodecs, audioChannels));

        var bitDepth = Choose(bitDepths, titleEnd);
        var (language, bilingualLabel) = SubtitleLanguage.Detect(name, titleEnd);
        var tags = new MediaTags
        {
            ShowName = title,
            Season = season,
            Episode = marker?.Episode,
            EpisodeEnd = marker?.EpisodeEnd,
            Resolution = ReadResolution(Choose(resolutions, titleEnd)),
            Quality = ReadGroupName(Choose(qualities, titleEnd), QualityNames),
            VideoCodec = ReadGroupName(Choose(videoCodecs, titleEnd), VideoCodecNames) ?? ReadGroupName(bitDepth, VideoCodecNames),
            BitDepth = bitDepth is null ? null : bitDepth.Groups["bits"].Success ? $"{bitDepth.Groups["bits"].Value}bit" : "10bit",
            // 音频标签也可能是标题的一部分（Magnum Opus、Evangelion 2.0），标题里的不算。
            AudioCodec = ReadGroupName(audioCodecs.FirstOrDefault(m => m.Index >= titleEnd), AudioCodecNames),
            AudioChannel = ReadChannel(audioChannels.LastOrDefault(m => m.Index >= titleEnd)),
            ReleaseGroup = releaseGroup,
            Language = language,
            BilingualLabel = bilingualLabel
        };
        return new ParsedName(tags, movieTitle, marker is not null && AlternateVersionRegex().IsMatch(text, start), marker is null && (hasExtraLabel || isExtra), leadingNumber);
    }

    private static readonly (string Group, string Name)[] QualityNames =
        [("bdrip", "BDRip"), ("bd", "BD"), ("webdl", "WEBDL"), ("webrip", "WEBRip"), ("hdtv", "HDTV"), ("tvrip", "TVRip"), ("dvdrip", "DVDRip"), ("dvd", "DVD")];

    private static readonly (string Group, string Name)[] VideoCodecNames =
        [("x265", "x265"), ("x264", "x264"), ("av1", "AV1"), ("vp9", "VP9")];

    private static readonly (string Group, string Name)[] AudioCodecNames =
    [
        ("eac3", "E-AC-3"), ("ac3", "AC-3"), ("truehd", "TrueHD"), ("dts", "DTS"),
        ("flac", "FLAC"), ("aac", "AAC"), ("opus", "OPUS"), ("mp3", "MP3"), ("vorbis", "Vorbis"), ("pcm", "PCM")
    ];

    private enum MarkerKind { Regular, Special }

    // "Chihayafuru 2"、"Show III"、"影之实力者2"。Vol 2、Disc 2、剧场版2 等不是续作。
    [GeneratedRegex(@"(?<!(?:^|[^a-z])(?i:vol|volume|dis[ck]|cd|dvd|bd|box|part|cour|ep|episode|ver|no|movie|film|ova|oad|oav|sp|pv|cm|menu|剧场版|劇場版|电影|映画|[卷巻部集话話第]))(?:(?<=[\p{L}\p{N}!?！？~～])[\s._]+|(?<=[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}！？]))(?<n>[2-9]|I{2,3}|IV|VI{1,3}|IX)\s*\z")]
    private static partial Regex SequelRegex();

    /// <summary>片名末尾的续作编号（2 到 9），没有时返回 null。单独看文件名时它可能是集数，只有已经知道是片名时才能使用。</summary>
    public static int? SequelNumber(string title) => SequelRegex().Match(title) is not { Success: true } match ? null : match.Groups["n"].Value switch
    {
        "II" => 2, "III" => 3, "IV" => 4, "VI" => 6, "VII" => 7, "VIII" => 8, "IX" => 9, var digit => digit[0] - '0'
    };

    private sealed record Marker(int Index, int Episode, int? EpisodeEnd, int? Season = null, MarkerKind Kind = MarkerKind.Regular);

    /// <summary>按可靠程度依次尝试各种集数写法，越明确的写法越优先。</summary>
    private static Marker? FindEpisode(string text, int start, int techStart, List<Match> seasons, bool hasExtraLabel, out bool isExtra)
    {
        text = MaskExtras(text, start, out isExtra);
        if (First(SeasonEpisodeRegex()) is { } seasonEpisode) return seasonEpisode;
        if (First(CrossRegex()) is { } cross) return cross;
        if (First(CjkEpisodeRegex()) is { } cjk) return cjk;
        if (hasExtraLabel || OnlyExtraRegex().IsMatch(text)) return null; // "NCOP 01"、"PV - 02" 的数字是花絮的编号
        if (First(SpecialEpisodeRegex()) is { } special)
        {
            // "SP1 [02]"：SP1 是这一组特别篇的名称，集数在后面的括号里。
            var inner = First(BracketedNumberRegex(), rejectYears: true);
            if (inner is null && isExtra) return null; // "SP1 [NCOP]"
            if (inner?.Index > special.Index) special = special with { Episode = inner.Episode, EpisodeEnd = inner.EpisodeEnd };
            return special with { Kind = MarkerKind.Special };
        }
        if (First(EpisodeRegex()) is { } episode) return episode;
        if (First(DashedNumberRegex(), rejectYears: true) is { } dashed) return dashed;
        if (First(BracketedNumberRegex(), rejectYears: true) is { } bracketed) return bracketed;
        if (First(HashNumberRegex()) is { } hash) return hash;

        // 没有编号的特别篇（KimiSen 2 - SP）、花絮和 12.5 这样的插播集没有集数，剩下的数字只会是片名的一部分（Otoko 2 [NCOP]）。
        if (isExtra || DecimalNumberRegex().IsMatch(text, start) || (SpecialMarkerRegex().Match(text, start) is { Success: true } sp && text[sp.Index] is 's' or 'S')) return null;

        // 只剩独立数字时取最靠右的一个（标题里也可能有数字），并优先看技术标签之前的部分。
        // 季标记里的数字，以及它前面的数字（Mob Psycho 100 S2）都不是集数。
        var bare = BareNumberRegex().Matches(text, start)
            .Where(m => seasons.Count == 0 || (m.Index > seasons[0].Index && !seasons.Exists(s => m.Index >= s.Index && m.Index < s.Index + s.Length)))
            .Where(m => !IsTitleStart(m) && !IsMovieNumber(m) && !IsInAlternativeTitle(m))
            .Select(m => ToMarker(m, rejectYears: true)).OfType<Marker>().ToList();
        return bare.LastOrDefault(m => m.Index < techStart) ?? bare.LastOrDefault() ?? First(IssueRegex());

        // "[Group] 91 Days"、"5 Centimeters Per Second 1080p"：片名以数字开头。补了零的（05 Title）仍是集数。
        bool IsTitleStart(Match m)
        {
            int next = m.Index + m.Length;
            return text[m.Index] != '0' && (start > 0 || techStart < text.Length) && string.IsNullOrWhiteSpace(text[start..m.Index])
                && next + 1 < text.Length && text[next] is ' ' or '_' && char.IsAsciiLetter(text[next + 1]);
        }

        // "剧场版29 高速公路的堕天使"、"劇場版 生徒会役員共 2"：第几部电影，不是集数。
        bool IsMovieNumber(Match m) => text[m.Index] != '0' && MovieLabelRegex().IsMatch(text[start..m.Index]);

        // "Show S2 [BDRip 1080p] (Another Title 2)"：技术标签之后的括号里是别名。
        bool IsInAlternativeTitle(Match m)
        {
            if (m.Index < techStart) return false;
            int open = text.LastIndexOf('(', m.Index);
            return open >= start && text.IndexOf(')', open, m.Index - open) < 0 && HasLetter(text[open..m.Index]);
        }

        Marker? First(Regex regex, bool rejectYears = false)
            => regex.Matches(text, start).Select(m => ToMarker(m, rejectYears)).OfType<Marker>().FirstOrDefault();
    }

    [GeneratedRegex("[剧劇][场場]版|[电電]影版")]
    private static partial Regex MovieLabelRegex();

    /// <summary>遮盖片名之后写着花絮名称的括号，见 <see cref="ExtraRegex"/>。</summary>
    private static string MaskExtras(string text, int start, out bool found)
    {
        found = false;
        int first = text.IndexOf('[', start);
        if (first < 0) return text;
        // 片名可能在括号外，也可能是第一个括号（[字幕组][剧名][01]）。
        // 技术标签之后的括号多半是发布组或备注，不再按"名称 + 编号"判断。
        bool techSeen = false;
        bool titleSeen = text.AsSpan(start, first - start).ContainsAnyExcept(' ', '★', Mask);
        var extras = new List<Match>();
        foreach (Match match in BracketRegex().Matches(text, first))
        {
            string content = match.Groups[1].Value;
            if (!titleSeen) titleSeen = IsPlainText(content);
            else if (ExtraRegex().IsMatch(content) || (!techSeen && NumberedExtraRegex().IsMatch(content))) extras.Add(match);
            techSeen |= titleSeen && content.Contains(Mask);
        }
        found = extras.Count > 0;
        return MaskMatches(text, extras);
    }

    private static Marker? ToMarker(Match match, bool rejectYears)
    {
        // 1999、2024 更可能是年份；"08-05" 这样的倒序数字不是范围。
        if (Number(match.Groups["e"]) is not { } episode || (rejectYears && episode is >= 1900 and < 2100)) return null;
        int? end = Number(match.Groups["end"]);
        if (end is >= 1900 and < 2100 && episode < 1900) end = null;
        return new Marker(match.Index, episode, end > episode ? end : null, Number(match.Groups["s"]));
    }

    /// <summary>读取阿拉伯数字、中文数字或英文序数；没有匹配到或写法不成立时返回 null。</summary>
    private static int? Number(Group group)
    {
        if (!group.Success) return null;
        return int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            ? number
            : EnglishOrdinal(group.Value) ?? ChineseNumber(group.ValueSpan);
    }

    private static int? EnglishOrdinal(string value) => value.ToLowerInvariant() switch
    {
        "first" => 1, "second" => 2, "third" => 3, "fourth" => 4, "fifth" => 5, _ => null
    };

    /// <summary>一到九百九十九，例如 二、十、二十三、一百零五。写法不成立（如"三一"）时返回 null。</summary>
    private static int? ChineseNumber(ReadOnlySpan<char> value)
    {
        int total = 0, digit = 0, lastUnit = 1000;
        bool zero = false;
        foreach (char c in value)
        {
            int unit = c switch { '百' => 100, '十' => 10, _ => 0 };
            if (unit > 0)
            {
                // 单位必须从大到小；"十"前面可以省略"一"，"百"不可以。
                if (unit >= lastUnit || (digit == 0 && unit == 100)) return null;
                total += Math.Max(1, digit) * unit;
                lastUnit = unit;
                digit = 0;
            }
            else if (digit > 0) return null;
            else if (c is '零' or '〇')
            {
                if (lastUnit != 100 || zero) return null;
                zero = true;
            }
            else digit = c == '两' ? 2 : "一二三四五六七八九".IndexOf(c) + 1;
        }
        // "一百五"可能指 150，也可能是漏写了"零"的 105，不猜。
        if (lastUnit == 100 && digit > 0 && !zero) return null;
        total += digit;
        return total > 0 ? total : null;
    }

    private static string? ReadResolution(Match? match)
    {
        if (match is null) return null;
        if (match.Groups["width"].Success) return MediaProbe.ResolutionName(Number(match.Groups["width"]), Number(match.Groups["height"]));
        if (match.Groups["k"].Success) return match.Groups["k"].Value[0] == '4' ? "2160p" : "4320p";
        // 裁掉黑边后的高度（734p、816p）归到对应的档位。
        string height = match.Groups["h"].Value;
        return height is "4320" or "2160" or "1440" or "1080" or "720" or "576" or "540" or "480" or "360"
            ? $"{height}p"
            : MediaProbe.ResolutionName(1, int.Parse(height, CultureInfo.InvariantCulture));
    }

    private static string? ReadChannel(Match? match)
    {
        if (match is null) return null;
        if (match.Groups["main"].Success) return $"{match.Groups["main"].Value}.{match.Groups["sub"].Value}";
        return match.Groups["count"].Success ? match.Groups["count"].Value switch { "1" => "1.0", "2" => "2.0", "6" => "5.1", _ => "7.1" } : match.Value;
    }

    private static string? ReadGroupName(Match? match, (string Group, string Name)[] names)
    {
        if (match is null) return null;
        foreach (var (group, name) in names)
            if (match.Groups[group].Success) return name;
        return null;
    }

    /// <summary>优先取标题之后的标签；只有标题里出现时才退而用第一个。</summary>
    private static Match? Choose(List<Match> matches, int titleEnd)
        => matches.FirstOrDefault(m => m.Index >= titleEnd) ?? matches.FirstOrDefault();

    private static string? CleanTitle(string name, int start, int end)
    {
        if (end <= start) return null;
        string title = name[start..end];
        // 技术标签前没有闭合的括号，如 "Show (DMM WEB-DL 1080p)"。
        if (title.LastIndexOf('(') is > 0 and var open && title.IndexOf(')', open) < 0) title = title[..open];
        // 点号在 Scene 命名里代替空格；标题本身含空格时，点号是正文（Dr. Stone）。
        // 后面跟着空格也说明点号是正文（SSSS.DYNAZENON [01]）。
        if (!title.TrimStart().Contains(' ')) title = SeparatorDotRegex().Replace(title, " ");
        title = WhitespaceRegex().Replace(title.Replace('_', ' '), " ");
        title = title.TrimStart(' ', '-', '.', ']', ')', '★').TrimEnd(' ', '[', '(', '{', '#', ';');
        while (title.EndsWith(" -", StringComparison.Ordinal)) title = title[..^2].TrimEnd(' ', '[', '(', '{', '#');
        // "Fate strange Fake -Whispers of Dawn-"：首尾成对的 - 是副标题的一部分。
        if (!DashedSubtitleRegex().IsMatch(title)) title = title.TrimEnd(' ', '-', '[', '(', '{', '#');
        // 成对的 ~ 是副标题（Hina Logi ~From Luck & Logic~），落单的是多余符号。
        if (title.Count(c => c == '~') % 2 == 1) title = title.TrimEnd(' ', '-', '~');
        return title.Length == 0 ? null : title;
    }

    /// <summary>处理 "[字幕组][剧名][01]" 这种所有内容都在括号里的命名。</summary>
    private static string? FindBracketedTitle(string name, string text, int start)
    {
        foreach (Match match in BracketRegex().Matches(text, start))
        {
            var content = match.Groups[1];
            if (!IsPlainText(content.Value)) continue;
            int end = content.Index + content.Length;
            if (ExtraLabelRegex().Match(text, content.Index) is { Success: true } extra && extra.Index < end) continue;
            // "[某动画 第二季][05]" 同样到季标记为止。
            var season = SeasonRegex().Match(text, content.Index);
            return (season.Success && season.Index < end ? CleanTitle(name, content.Index, season.Index) : null) ?? CleanTitle(name, content.Index, end);
        }
        return null;
    }

    private static string? FindTrailingGroup(string name, string text, int titleEnd, int techEnd)
    {
        string trimmed = text.TrimEnd(Mask, '.', ' ', '_');
        if (TrailingBracketRegex().Match(trimmed) is { Success: true } bracket && bracket.Index >= titleEnd
            && IsPlainText(bracket.Groups[1].Value))
            // "-GRP[eztv.re]"：真正的发布组在前面，括号里是转载站点。
            return FindDashGroup(trimmed[..bracket.Index]) ?? Slice(name, bracket.Groups[1]).Trim();
        return FindDashGroup(trimmed);

        // "-NTb" 只有出现在技术标签之后才是发布组，否则可能是标题的一部分（Spider-Man）。
        string? FindDashGroup(string value)
        {
            if (techEnd == 0 || techEnd >= value.Length) return null;
            var dash = TrailingDashGroupRegex().Match(value, techEnd);
            return dash.Success && HasLetter(dash.Groups["group"].Value) ? Slice(name, dash.Groups["group"]).Trim() : null;
        }
    }

    private static bool IsPlainText(string value)
        => !value.Contains(Mask) && HasLetter(value) && !LabelRegex().IsMatch(value);

    // 整个括号只有集数或分类说明，既不是片名也不是发布组。
    [GeneratedRegex(@"^\s*(?:(?:s\d{1,3})?ep?\d{1,4}(?:\s*[-~]\s*e?p?\d{1,4}|ep?\d{1,4})*|(?:ova|oad|oav|sp)\s*\d*|(?:第\s*[\d一二三四五六七八九十百零〇两]+[^第]{0,4}?[话話集回季期](?:全集|完结|完|\s)*)+|\d{1,4}[话話集]|\d{1,2}月新番|(?:tvb)?(?:[国國粤粵日][语語]|[国國粤粵中]配|中文配音)(?:配音|版|中字)?|合集|全集|完结|国漫|國漫|日漫|动漫|動漫|动画|動畫|vol(?:ume)?[\s._]*\d+(?:\s*[-~]\s*\d+)?|dual[\s._\-]?audio|剧场版|劇場版|电影版|電影版|movies?|tv版?|(?:完全)?[无無]修(?:正)?版|[规規]制解除版)\s*$", Options)]
    private static partial Regex LabelRegex();

    private static bool HasLetter(string value) => value.Any(char.IsLetter);

    /// <summary>
    /// 片名之后第一个方括号的位置；没有时返回文本长度。
    /// 夹在片名中间的括号（用【循环利息】强制收回…）属于片名，要跳过；limit 是季集标记或技术标签的位置，片名不会超过它。
    /// </summary>
    private static int FirstBracket(string text, int start, int limit)
    {
        for (int open = text.IndexOf('[', start); open >= 0; open = text.IndexOf('[', open + 1))
        {
            int next = text.IndexOf(']', open) + 1;
            bool insideTitle = open > start && next > 0 && next < limit
                && char.IsLetter(text[open - 1]) && char.IsLetter(text[next]) && IsPlainText(text[(open + 1)..(next - 1)]);
            if (!insideTitle) return open;
        }
        return text.Length;
    }

    /// <summary>start 之后最靠前的标签位置；没有时返回 fallback。</summary>
    private static int FirstIndex(int start, int fallback, params ReadOnlySpan<List<Match>> groups)
    {
        int result = fallback;
        foreach (var matches in groups)
            if (matches.Find(m => m.Index >= start) is { } first) result = Math.Min(result, first.Index);
        return Math.Max(result, start);
    }

    private static int LastEnd(params ReadOnlySpan<List<Match>> groups)
    {
        int result = 0;
        foreach (var matches in groups)
            if (matches.Count > 0) result = Math.Max(result, matches[^1].Index + matches[^1].Length);
        return result;
    }

    private static string MaskAll(string text, Regex regex, out List<Match> matches)
    {
        matches = regex.Matches(text).ToList();
        return MaskMatches(text, matches);
    }

    private static string MaskMatches(string text, List<Match> matches)
    {
        if (matches.Count == 0) return text;
        var buffer = text.ToCharArray();
        foreach (var match in matches) buffer.AsSpan(match.Index, match.Length).Fill(Mask);
        return new string(buffer);
    }

    private static string Slice(string name, Group group) => name.Substring(group.Index, group.Length);

    /// <summary>统一全角括号等符号，逐字符替换以保持下标不变。</summary>
    private static string NormalizeSymbols(string value) => string.Create(value.Length, value, static (span, source) =>
    {
        for (int i = 0; i < span.Length; i++)
            span[i] = source[i] switch
            {
                '【' or '［' => '[',
                '】' or '］' => ']',
                '（' => '(',
                '）' => ')',
                '～' or '〜' => '~',
                '×' => 'x',
                '＃' or '♯' => '#',
                '　' => ' ',
                var c => c
            };
    });
}
