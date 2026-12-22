# Seiri-TUI (整理 · 现代化终端刮削辅助工具)

本程序是一个专为 BT/PT 玩家打造的本地番剧整理工具。它在终端中扫描指定目录下的视频、字幕和外挂音轨，解析原文件名并读取真实的媒体信息，生成符合 Emby/Jellyfin 推荐格式的名称（如 `Season 01/ShowName - S01E01 - [BDRip-1080p][FLAC 2.0][x265 10bit]-Group.mkv`）。

为了配合 PT 保种需求，程序支持三种操作：移动（重命名）、复制，以及创建硬链接。

## 📸 界面预览

<p align="center">
  <img src="screenshots/screenshot.png" alt="Seiri-TUI Interface Preview" width="800">
</p>
<p align="center">
  <img src="screenshots/screenshot-subtitle.png" alt="Seiri-TUI Subtitle Interface Preview" width="800">
</p>

## ✨ 核心特性

* **三种工作模式**：
  * **剧集**：`名称 - S01E01 - [来源-分辨率][音频][视频]-发布组`，可选按季放入 `Season 01` 文件夹。
  * **电影**：不含季和集，片名中的数字会保留（如 `Toy Story 3`）。
  * **字幕**：按季和集把字幕匹配到视频，并改成与视频一致的名称。只处理字幕，不改动视频。
* **文件名识别**：提取名称、季、集、分辨率、编码、发布组等信息，支持多集（`E01-E03`、`E01E02`）、OVA/SP（归入第 0 季）和中文季集（`第二季 第十二话`）；`NCOP`、`Menu`、`PV` 等花絮不会被当成正片集数；字幕语言标签会转为标准代码（如 `CHS` → `zh-Hans`、`pt-BR` → `por`），支持中、英、日、韩、法、德、西、葡、俄、泰、越等三十种左右语言的常见缩写，并识别简日、繁日、简英、中英等双语字幕。
* **读取真实媒体信息（可选）**：系统中安装了 `ffprobe` 或 `mkvmerge` 时自动启用，见下文。
* **参数优先级**：此文件的参数 > 全局参数 > 媒体信息 > 文件名识别。
* **不会丢失文件**：
  * 从不覆盖已有文件。目标已存在、多个文件重名、互换名称等情况都会在执行前找出并跳过，同时说明原因。没有识别到集数的文件（如总集篇 `12.5`）不会挤掉真正的第 1 集。
  * 跨盘移动和复制先写入临时文件，完整后才改成最终名称；移动时确认目标完整后才删除源文件。
  * 硬链接跨盘时直接报错，绝不改为复制或移动，不影响做种。
  * 单个文件失败不会中断其余文件，随时可以按 `Esc` 停止。

## 🚀 编译与运行

### 1. 环境要求
请确保已安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

### 2. 本地构建与运行
```bash
# 克隆仓库
git clone https://github.com/Gladtbam/Seiri-TUI.git
cd Seiri-TUI

# 直接运行
dotnet run --project SeiriTUI/SeiriTUI.csproj

# 构建与测试（使用 Microsoft.Testing.Platform）
dotnet build SeiriTUI.slnx
dotnet test --solution SeiriTUI.slnx
```

### 3. 安装 deb 包

GitHub Actions 会自动构建并发布 deb 包，在 Release 页面下载安装后，在终端执行 `seiri-tui` 即可运行。

### 4. 读取媒体信息（可选）

程序启动时会在 `PATH` 中查找以下工具，找到后用它读取视频真实的分辨率、视频编码、色深、音频编码和声道数，比文件名识别更准确。都没有安装时只按文件名识别，其他功能不受影响。

| 工具 | 来自 | 说明 |
| --- | --- | --- |
| `ffprobe` | ffmpeg | 优先使用，支持所有视频格式 |
| `mkvmerge` | mkvtoolnix | 没有 `ffprobe` 时使用 |

```bash
sudo apt install ffmpeg   # Debian / Ubuntu
brew install ffmpeg       # macOS
```

## 📖 使用指南

```bash
seiri-tui                    # 打开后填写源目录
seiri-tui ~/Downloads/Show   # 打开并直接扫描该目录
```

1. **扫描**：填写源目录后按回车或 `F5`。输出目录默认与源目录相同，可以单独修改。只扫描该目录本身，不包含子目录。
2. **检查预览**：左栏是原文件名，右栏是新名称。有问题的文件会带有标记，选中后可在“说明”中查看原因：
   * `[冲突]`：与其他文件的新名称相同，执行时会跳过；
   * `[集数?]`：没有识别到集数，暂按第 1 集命名；
   * `[无需改名]`：已经在目标位置。
3. **修正参数**：下方表格的“全局”一行对所有文件生效，“此文件”一行只对选中的文件生效，“识别到”一行是自动得到的结果。
   * “季”留空时使用识别到的季，识别不到则为第 1 季。
   * 全局的“集”是起始集：填写后，文件按顺序从该集开始编号。
   * 此文件的“集”可以填写范围，如 `1-3`。
4. **执行**：取消勾选不需要处理的文件，按 `F6`、`F7` 或 `F8`，核对数量和目录后确认。

| 按键 | 功能 |
| --- | --- |
| `F1` | 帮助 |
| `F5` | 扫描 |
| `F6` / `F7` / `F8` | 移动 / 复制 / 硬链接 |
| `Tab` | 切换焦点 |
| `↑` `↓` `PgUp` `PgDn` `Home` `End` | 选择文件 |
| `←` `→` | 横向滚动长文件名 |
| `空格` / `Ctrl+A` / `Ctrl+U` | 勾选 / 全选 / 全不选 |
| `回车` 或滚轮 | 切换选项框的值 |
| `Esc` | 停止当前操作 |
| `Ctrl+Q` | 退出 |

## 🙏 致谢

本项目的发展离不开以下优秀的开源项目与工具：

* **[Terminal.Gui (gui.cs)](https://github.com/gui-cs/Terminal.Gui)**：为本项目提供了强大且跨平台的终端 UI 渲染引擎。
* **[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)**：提供了简洁高效的 MVVM 架构基础支持。
* **[.NET](https://dotnet.microsoft.com/)**：微软提供的卓越跨平台开发框架与 Native AOT 编译支持。

此外，特别感谢 Google Gemini 在本项目的代码编写、重构、Bug 修复以及说明文档撰写过程中提供的智能辅助与技术支持。

## 📄 许可证

本项目采用 [**GNU General Public License v3.0 (GPL-3.0)**](LICENSE) 进行授权。  
每个人都有权复制、分发和修改该程序，但必须在相同协议下开源其衍生作品，且严禁将其并入专有软件。
