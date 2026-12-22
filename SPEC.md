# SpatialTheater — 构建规格（给构建子代理看）

## 现状（已就绪）
- PC：192.168.31.90，Windows，user `nas_ddns`，pw `114514`；已登录会话有 z1817。
- Unity：`D:\Unity\2022.3.22f1\Editor\Unity.exe`（2022.3.22f1c1，license OK）
- 工程：`D:\Projects\SpatialTheater`（已创建，Built-in RP 默认）
- 已装包：com.unity.xr.management 4.5.0、com.unity.xr.openxr 1.8.2、com.unity.ugui 1.0.0、inputsytem（自动带入）
- Steam Audio v4.8.1 已导入：`Assets/Plugins/SteamAudio/`（含 Scripts/*.cs 源码，可直接读 API；Binaries 里有 windows x64 dll）
- 测试素材与 Windows ffmpeg 二进制由另一子代理准备在 NAS：`/vol1/@apphome/trim.openclaw/data/workspace/projects/spatial-theater/vendor/win64/`（ffmpeg.exe, ffprobe.exe）与 `.../testaudio/`（可能稍后到位；没有就先用 NAS ffmpeg 自己生成一个 5.1 wav/flac 测试）
- 本目录源文件（工作区）：`/vol1/@apphome/trim.openclaw/data/workspace/projects/spatial-theater/`

## PC 操作方式（必须照做）
1. 跑 PowerShell：`cd /vol1/@apphome/trim.openclaw/data/workspace && bash data/pc/psrun.sh '<PS 命令>'`
   - 中文输出：PS 开头加 `[Console]::OutputEncoding=[Text.Encoding]::UTF8;`
   - 输出有 `<# CLIXML`/`<Objs>` 噪声，用 `grep -v -E "CLIXML|Objs|Progress|RefId"` 过滤
2. 传文件到 PC：`sshpass -p 114514 scp -o StrictHostKeyChecking=no <local> 'nas_ddns@192.168.31.90:C:/path/file'`
   - 路径用正斜杠；批量传用 tar 打包更稳
   - PC→NAS 的 scp 必须加 `-O`
3. **启动 Unity 必须用 `Start-Process -PassThru -Wait`**（GUI 子系统，直接 `& Unity.exe` 不等待且无日志）：
   ```powershell
   $p = Start-Process -FilePath "D:\Unity\2022.3.22f1\Editor\Unity.exe" -ArgumentList @("-batchmode","-quit","-projectPath","D:\Projects\SpatialTheater","-executeMethod","SpatialTheater.EditorTools.BuildScript.BuildWindows","-logFile","D:\Projects\build.log") -PassThru -Wait
   "Exit=" + $p.ExitCode
   ```
   - 编译/构建耗时 1-5 分钟，用 exec 的 timeout=900, yieldMs=120000 后 poll
   - 同一时间只允许一个 Unity 进程；构建前先 `"running=" + ((Get-Process Unity -ErrorAction SilentlyContinue)|Measure-Object).Count`
   - 日志里查错：`Select-String -Path D:\Projects\build.log -Pattern "error CS|Exception|failed" `
4. 截图看桌面：`bash data/pc/oc.sh shot` → `tmp/pc.png`（锁屏/黑屏则跳过）
5. 不要动 VRChat 工程（`C:\Users\z1817\AppData\Local\VRChatProjects`），不要动 Unity 安装目录。

## 源文件管理
- 真源放工作区 `projects/spatial-theater/Assets/...`（C# 源码、Editor 脚本），改完同步到 PC 的 `D:\Projects\SpatialTheater\Assets\`（scp 单文件或 tar）。
- 日志、截图、构建产物索引记到 `projects/spatial-theater/logs/`。

## 产品需求
**一个独立 Windows 应用（SpatialTheater.exe）**：3D 家庭影院房间，第一人称自由移动/转向，真实多声道空间音频，每个声道独立音量控制。

### 功能清单（v1 必做）
1. **内置解析（完全独立）**
   - 用户可从应用内文件浏览器选任意音频/视频文件（扫描 exe 同级 `Audio/` 目录、`%USERPROFILE%\Music`、`%USERPROFILE%\Videos`；扩展名 wav/flac/mp3/m4a/aac/ogg/opus/ac3/dts/mka/mp4/mkv/mov/webm/ts/m2ts）。
   - 也支持启动参数传文件路径（`SpatialTheater.exe "path"`）。
   - 用随包内置的 `StreamingAssets/ffmpeg/ffmpeg.exe` + `ffprobe.exe`（从 NAS `vendor/win64/` scp 过去）：
     - ffprobe：`-v error -select_streams a:0 -show_entries stream=channels,channel_layout,sample_rate,duration,codec_name -of json <file>` → 得到声道数、布局、采样率、时长。
     - 若 `channel_layout` 为空但 channels=1/2 → 按 mono/stereo 处理。
     - 解码到缓存目录 `%TEMP%\SpatialTheater\<文件哈希>\`：一次 ffmpeg 调用用 `-filter_complex "channelsplit=channel_layout=<L>[c0][c1]..."` 每声道输出一个 48k mono `pcm_s16le` WAV（`ch0.wav`...）。解码时显示进度/状态（"解码中 3/6"）。缓存命中则跳过。
   - 声道布局 → 标准声道名与 Unity 房间坐标（见下）。
2. **播放引擎**
   - 每个声道一个 GameObject（位于该声道音箱位置）+ AudioSource：`spatialBlend=1`、`dopplerLevel=0`、`rolloffMode=Linear`、minDistance=0.5、maxDistance=40（听感上基本不衰减，定位靠 HRTF）。
   - **同步**：所有 AudioSource 用 `PlayScheduled(AudioSettings.dspTime + 0.2)` 统一开播；seek 用 `timeSamples`；暂停/继续/停止统一控制。
   - **空间化**：优先 Unity 内置 `MS HRTF Spatializer`（在 ProjectSettings AudioManager 里设置 `m_SpatializerPlugin`，AudioSource `spatialize=true`）；同时可尝试 Steam Audio（读 `Assets/Plugins/SteamAudio/Scripts/*.cs` 找 `SteamAudioSource`/`SteamAudioListener` API），如果 30 分钟内搞不定就用内置 HRTF 收工，不要卡死。LFE 通道不用空间化（2D，`spatialBlend=0`）。
   - 基本播放控制：空格 播放/暂停，R 重播，←/→ 快退快进 5s；屏幕下方显示当前文件名/时间/进度。
3. **声道独立音量（像真实功放）**
   - 每个声道：独立音量 0~1.5（0~150%，线性） + 独立静音；总音量 0~1（主音量乘到每个通道上）。改动实时生效，不中断播放。
   - UI：房间内前方世界空间 Canvas（屏幕下方/侧面），每个声道一行：名称（如 FL/FR/FC/LFE/BL/BR）、Slider、Mute 按钮；点/拖可用（桌面鼠标 + EventSystem/GraphicRaycaster）。
   - 快捷键：数字键 1-8 切换对应声道静音；`[`/`]` 选通道；`-`/`=` 调该通道音量；`M` 主静音。
   - 默认音量：全部 1.0、不静音、总音量 0.8。
4. **房间**
   - 8m(W)×5m(D)×3.2m(H) 盒子房间（内外双面或法线朝内材质），地面木色/墙深灰，前方墙有屏幕（发光材质，可后续贴全景图）。
   - 音箱用可见小盒子 + 世界空间文字标签（声道名），方便看到每个"播放口"。
   - 桌面模式：WASD 移动 + 鼠标转视角（CharacterController 或简单 Transform），Shift 加速，ESC 释放/锁定鼠标。
   - 可选：灯光（一盏方向光/几盏点光），天空盒纯色。
5. **VR（v1 代码就绪，本机无头显不强测）**
   - OpenXR + XR Plug-in Management 配置（Windows Standalone 勾 OpenXR）。
   - XR Origin（Camera Offset + Main Camera + TrackedPoseDriver），左手/右手手柄（不含 XR Interaction Toolkit，尽量用 `UnityEngine.XR.InputDevices` 直接读摇杆/按键，减少包依赖）。
   - 摇杆移动/转向，Listener 跟着相机；按手柄菜单键或键盘 V 在 DesktopRig ↔ XRRig 间切换（HMD 没连时切 VR 只切相机、不崩）。
   - 所有脚本不能因为没 HMD 报错。
6. **构建**
   - 编辑器脚本 `Assets/Editor/BuildScript.cs`：`public static void BuildWindows()` → 配好 PlayerSettings（公司/产品名 SpatialTheater、单实例非必需、窗口 1280x720 可调、.NET Standard 2.1），`BuildPipeline.BuildPlayer` 输出 `D:\Projects\SpatialTheater\Build\SpatialTheater.exe`。
   - StreamingAssets/ffmpeg 下必须有 ffmpeg.exe + ffprobe.exe；StreamingAssets/Audio 里放测试素材（test_5.1.flac 等）。
   - 场景生成用 Editor 脚本 `Assets/Editor/SceneBuilder.cs`（`-executeMethod SpatialTheater.EditorTools.SceneBuilder.BuildScene`），不要手点编辑器：代码建场景 + 保存 `Assets/Scenes/Theater.unity` + 加入 Build Settings（EditorBuildSettings.scenes）。

### 声道布局坐标（听者原点 (0,1.6,0)，屏幕在 +Z，X 右 Y 上）
| 名称 | 5.1/7.1 位置 | 说明 |
|---|---|---|
| FL | (-1.8, 1.0, 2.6) | 左前 |
| FR | (1.8, 1.0, 2.6) | 右前 |
| FC | (0, 1.0, 2.9) | 中置 |
| LFE | (0, 0.4, 2.6) | 低音炮，2D |
| BL / BR | (-1.6, 1.2, -1.2) / (1.6, 1.2, -1.2) | 后环绕（5.1 的 SL/SR 等同这里） |
| SL / SR | (-2.6, 1.2, 0) / (2.6, 1.2, 0) | 侧环绕（7.1） |
| TFL/TFR/TRL/TRR | (±1.5, 2.8, ±1.5) | 天空声道 |
ffprobe 的 `channel_layout` 字符串与声道顺序（FFmpeg 标准）：
- mono: FC；stereo: FL FR；5.1: FL FR FC LFE BL BR；5.1(side): FL FR FC LFE SL SR；7.1: FL FR FC LFE BL BR SL SR；5.1.2: FL FR FC LFE BL BR TFL TFR；7.1.4: FL FR FC LFE BL BR SL SR TFL TFR TRL TRR
- 顺序以 ffmpeg 的 `channelsplit` 实际输出顺序为准：用 ffprobe 的 `channel_layout` 名查 FFmpeg 标准通道顺序表，不要凭感觉。

### 验收（必须做到）
- `BuildWindows` 成功，exe 存在；日志无 `error CS`。
- 启 exe 带参数 `"<exe同级Audio>/test_5.1.flac"`，跑 8 秒后用 oc.sh 截图，能看到房间、屏幕、6 个音箱、混音面板（可让子代理用 image 工具看图确认）。
- `Player.log`（`%LOCALAPPDATA%\..\LocalLow\<Company>\SpatialTheater\Player.log`）里能看到 probe 结果、6 声道解码成功、PlayScheduled 播放记录。
- 桌面 WASD + 鼠标可动（截两张不同位置图确认）。
- 单通道静音/调音量有日志或画面数值变化确认（例如 UI 数值 + AudioSource.volume）。
- 把 Build 目录打包（exe + Data + StreamingAssets）和源码同步回工作区 `projects/spatial-theater/`，并在 `logs/BUILD_REPORT.md` 写清楚：怎么启动、怎么测、已知问题。

## 工作时限与风格
- 一次做完，别中途停；每完成一个里程碑在 `projects/spatial-theater/logs/PROGRESS.md` 记一行。
- 先编译通过再追求打磨；出错先看 Unity 日志再改。
- 不要安装系统级软件、不要改 PC 安全设置、不要动与任务无关的文件。

## 追加需求（2026-12-21，owner 已确认）
### 前墙视频屏幕（播放器）
- 房间正前方的屏幕要能播放**视频**（不只静态屏幕），贴图（RenderTexture）分辨率默认 **3840×2160**，可配置 4096×2048 / 7680×4320。
- 视频音频**静音**，不要用视频播放器出声；声音仍走 ffmpeg 分声道 → HRTF 链路。
- 音画同步：以音频播放时钟（AudioSettings.dspTime 推算的播放位置）为主时钟，每 1~2 秒对比 video.time，偏差 > 0.1s 时 seek 视频对齐。
- 播放器实现：先用 Unity 内置 `VideoPlayer`（支持 mp4/mov/webm 等），封装成一个独立组件/接口（如 `VideoSurface.cs`，含 `Open(path)`, `Play()`, `Pause()`, `Seek(t)`, `Time`, `IsPlaying`），以后可换插件。
- 文件浏览器扩展名加入视频文件（mp4/mkv/mov/webm/ts/m2ts/m4v）；纯音频文件时屏幕显示静态占位（房间名/频谱可选）。
- 屏幕材质 Unlit，不受灯光影响；屏幕尺寸可调（默认约 5.6m×3.15m，位于 z≈2.85，中心高度 1.7m）。
- 验收：用一段短 mp4 测试（可临时用 ffmpeg 生成 10s 测试视频，或手机录一个小的），exe 启动后截图屏幕显示画面，日志有视频开始播放 + 同步记录。
- UMP（第三方插件）待定：先按上面 VideoPlayer 方案做，保留接口，后续再评估替换。
