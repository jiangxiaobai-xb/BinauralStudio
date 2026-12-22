# SpatialTheater v2 路线图（owner 已批准「都做」）

基线：v1 已完成（见 logs/BUILD_REPORT.md），exe 448MB，Steam Audio HRTF，5.1/7.1 可播，视频屏 4K RenderTexture。
工作区：`/vol1/@apphome/trim.openclaw/data/workspace/projects/spatial-theater/`
PC 操作方式、构建命令、验收方式：见 `SPEC.md`（务必遵守，尤其 Unity 必须 `Start-Process -PassThru -Wait`；任意时刻只跑一个 Unity；源文件真源在工作区 `Assets/` 再同步 PC）。
执行原则：分批由子代理顺序执行（同一时间只一个子代理碰 PC/Unity）；每批结束必须编译通过、构建 exe、自测、把源码+Build+日志同步回工作区并更新 `logs/PROGRESS.md` 和 `logs/BUILD_REPORT.md`（追加章节）。

---

## 批次 A — 音频核心升级（本批做 item 1、5、6、7、9）
### 1. 长片流式解码（最高优先级）
- 目标：2 小时 7.1/5.1 电影内存占用 < 500MB（现在整片载入 2GB+）。
- 方案（可自选更优）：ffmpeg channelsplit 解码为每声道 raw PCM（s16le，48k mono，落到 `%TEMP%\SpatialTheater\<hash>\chN.pcm`，带缓存与版本号），播放时每通道用 `AudioClip.Create(..., stream=true)` + `PCMReaderCallback` 从磁盘文件流式读（seek 直接改文件读取位置），不再整片进内存。
- 解码显示进度（%，按 ffmpeg -progress 或输出文件大小估算）；解码中可取消/换文件。
- 保持 PlayScheduled 多轨同步、seek（±5s/进度条）、pause/resume、restart 全部正常；seek 响应 < 1s。
- 验收：生成/取一个 ≥20 分钟的多声道文件（可用 ffmpeg 拼接 test_5.1 循环成 30 分钟），运行并记录峰值内存（PowerShell Get-Process 采样 WorkingSet）+ Player.log 播放/seek 正常。

### 5. 低音管理（Bass Management，像真 AV 功放）
- 开关（默认关或开都行，UI 上有 toggle）：80Hz 分频（可调 60/80/100/120Hz 更好）。
- 开启时：非 LFE 声道的低频（2 阶低通）汇总到 LFE 通道输出（LFE 通道自身的信号保留）；关闭时各声道原样。
- 用 `OnAudioFilterRead` + biquad 实现，跨通道共享缓冲要有 1 帧量级的对齐，别爆音/爆内存。
- 验收：测试音（含低频分量）开启前后 LFE 声道 RMS 电平明显变化（日志打印）。

### 6. 每声道距离/延迟校准
- 以参考听位（默认 (0,1.6,0)，即房间中心听位）计算每个非 LFE 声道到听位的距离差 → 延迟 ms = (maxDist - dist)/343 * 1000，用延迟调度或采样偏移实现；UI 上每通道可 ± 微调 ms（-100~+100ms）。
- 声像定位不能因此乱掉（延迟很小，ms 级）。
- 验收：日志打印每通道距离与延迟；微调值可改变。

### 7. 每声道 dB 增益 + 动态电平表
- 每通道音量语义改为 dB：范围 -12 ~ +6 dB，默认 0 dB，线性换算 gain=10^(dB/20)；MUTE 照旧；主音量改为 dB（-40~0 dB，默认 -6 dB 或 0 dB）；快捷键 -/= 按 1dB 步进。
- UI：每通道行显示 dB 数值；加一条实时 RMS 电平条（每通道，~20Hz 刷新，-60~0 dBFS 归一化）。
- 验收：日志打印 dB→gain 换算值、电平值在播放时非零、静音时归零。

### 9. 设置持久化
- 保存/读取 `%USERPROFILE%\AppData\LocalLow\SpatialTheater\SpatialTheater\settings.json`：每通道 dB/mute、主音量、低音管理开关与分频、每通道延迟微调、RenderTexture 分辨率、屏幕尺寸/亮度、上次打开文件、窗口模式、VR/桌面模式。
- 启动自动恢复；UI 上改动即存（或退出时存）。
- 验收：改设置→重启 exe→日志显示已恢复。

---

## 批次 B — 视频插件升级（item 2）
- 目标：mkv / ts / m2ts 能出画面，HEVC 8K 硬解。首选 **LibVLC Unity 官方插件**（videolan，LGPL，http://code.videolan.org/videolan/vlc-unity，取最新 release 的 .unitypackage + 对应 win64 libvlc 插件），备选：在 PC 上再找 UMP/其它开源方案；实在都不行就保留 Unity VideoPlayer 并在报告说明。
- 必须继续满足：视频静音、RenderTexture 输出（支持 3840×2160/4096×2048/7680×4320）、音画同步（音频 dspTime 主时钟，阈值 0.15s）、VideoSurface 接口不变。
- 验收：用 ffmpeg 造一个 10s HEVC 的 mkv（5.1 音频），exe 打开能出画面 + 日志；再跑一遍 v1 的 mp4 回归。

## 批次 C — VR 交互 + Ambisonics + 音箱摆位（item 3、4、8）
### 3. VR 内射线交互 UI
- VR 模式下：右手柄发一条射线，射线指向世界空间 UI（混音面板/文件浏览器）时可用扳机点击 Slider 和按钮（不需要 XR Interaction Toolkit，自己写：Physics raycast 或 GraphicRaycaster + 自定义 ray，扳机 Trigger 按下用 InputDevices 读）。
- 没头显时不能在编辑器/桌面模式报错（无手柄时自动跳过）。
### 4. Ambisonics 解码
- 识别 AmbiX 1~3 阶（4/9/16 声道，channel_layout 含 ambisonic）→ 走 Steam Audio Ambisonic 解码（SteamAudioAmbisonicSource / Decoder，读插件脚本 API），随头显/相机旋转声场；不经过 channelsplit。
- 验收：test_ambix1.wav 能播、日志显示 ambisonic 模式、转头声场变化（日志或截图）。
### 8. 音箱摆位可调
- 室内加简单“摆位模式”：按 B 进入，屏幕上显示房间平面缩略图或直接用世界空间拖动音箱小球（鼠标拖拽 / VR 射线拖），松手后 AudioSource 位置和距离延迟实时更新；位置存 settings.json。

## 批次 D — 体验完善（item 10、11、12）+ 最终打包
### 10. 播放列表 / 剧集
- 文件浏览器可多选加入队列（或打开同目录自动列出相邻剧集）；N/下一集、上一集；记住每个文件的播放进度（继续播）。
### 11. 字幕 + 屏幕调节
- 外挂 SRT/ASS 简单渲染（SRT 优先，挂到屏幕下方 UI 文本）；屏幕亮度、尺寸 UI 可调（存 settings）。
### 12. 成品化打包
- 图标（生成一个）、版本号 1.0.0、ZIP 绿色包（`SpatialTheater_v1.0.0_win64.zip`）放工作区；可选 Inno Setup 安装脚本（如果 PC 上有/易下载）。
- 最终回归：v1 验收项 + 批次 A/B/C 项全跑一遍，更新 BUILD_REPORT.md，输出最终 exe/zip 路径与操作说明。
