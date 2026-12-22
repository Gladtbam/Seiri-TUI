namespace SeiriTUI.Models;

public enum MediaKind
{
    Video,
    Subtitle,
    Audio
}

public enum WorkMode
{
    /// <summary>剧集：剧名 - S01E01 - [标签]-发布组</summary>
    Series,

    /// <summary>电影：不含季和集</summary>
    Movie,

    /// <summary>字幕：只重命名字幕，使其与同一集的视频文件同名</summary>
    Subtitle
}

public enum TransferMode
{
    Move,
    Copy,
    HardLink
}

public enum FileState
{
    Pending,
    Done,
    Skipped,
    Failed
}
