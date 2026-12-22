# SpatialTheater — 控制面板重设计（Apple 风格）+ 混响控制

来源：owner 2026-12-21 要求：保留「距离感」滑块，新增「混响」控制；控制面板按 Apple 设计规范重做。

## 现有状态（必读）
- 工作区源码真源：`/vol1/@apphome/trim.openclaw/data/workspace/projects/spatial-theater/Assets/`
- PC 工程：`D:\Projects\SpatialTheater`；构建命令、PC 操作、`Start-Process -PassThru -Wait` 规则见 `SPEC.md`
- UI 相关文件：`Assets/Scripts/TheaterUI.cs`（面板搭建/交互/快捷键）、`Assets/Scripts/UiKit.cs`（控件库）、`Assets/Scripts/TheaterBootstrap.cs`（搭建/加载/CLI）
- 功能基线（不要破坏）：
  - 混音面板含：主音量 dB、每声道独立 dB 滑块 + MUTE + 延迟微调 + 电平表、低音管理(BASS)开关/分频、**距离感 RANGE 滑块（0.4–1.6x，Z/X）**、**全声道 ALL CH 开关**、文件浏览器、提示行
  - 日志前缀 `[ST]`；自测开关 `-sttest` / `-stdemo` / `-rt=` / `-range=` / `-allch` 保留
- 空间化：每声道 SteamAudioSource（`Assets/Scripts/AudioEngine.cs` BuildVoices 里 `go.AddComponent<SteamAudio.SteamAudioSource>()`，当前 `reflections=true`, `reflectionsMixLevel=0.45`）

## 任务 1：混响（REVERB）滑块
- 新增设置 `reverbMix`（float 0..1，默认 0.45）存 `SettingsData`（`Settings.cs`：字段 + Sanitize clamp + Describe 加 `reverb=`）。
- AudioEngine：
  - Voice 里保存 SteamAudioSource 引用（如 `public SteamAudio.SteamAudioSource sa;`）
  - 新增 `SetReverbMix(float v)`：clamp 0..1，遍历非 LFE 声道设置 `sa.reflectionsMixLevel = v`（v=0 时保持 reflections=true 但 mix 0 即可），写 settings、MarkDirty、日志 `[ST][Reverb] mix=0.45`（含每声道生效值）。
  - BuildVoices 时用 settings 的 reverbMix 初始化。
  - CLI `-reverb=0.8` 可选支持。
- UI：在混音面板加「混响 REVERB」滑块（0–100%，显示百分比），拖动实时生效；持久化。快捷键可选（不必新增）。
- 保留「距离感 RANGE」滑块原功能（0.4–1.6x）。
- 验收：日志有 Reverb 设置行；sttest 或新自测里拖动/设置后值写 settings.json。

## 任务 2：控制面板按 Apple 设计规范重做
目标：暗色玻璃质感、干净、层次清晰——接近 macOS/iOS/visionOS 深色模式 + SwiftUI Controls 的观感（不用真的苹果字体，但观感要对）。

### 设计 Tokens（1000×760 画布坐标下的像素）
- 颜色：
  - 面板底：深色半透明 `rgba(28,28,30,0.88)`（#1C1C1E）
  - 卡片/分组背景：`#2C2C2E`（rgba(44,44,46,0.96)）
  - 分隔线：白 8%
  - 主文字：白 92%；次要文字：rgba(235,235,245,0.60)；禁用/提示：rgba(235,235,245,0.35)
  - 强调蓝：`#0A84FF`；成功绿：`#30D158`；危险红：`#FF453A`；橙 `#FF9F0A`
  - 滑块轨道未填充：rgba(120,120,128,0.32)；已填充：白色或强调蓝；滑块拇指：白色圆形 18–20px，带轻微阴影感（可用深一档外圈模拟）
- 圆角：卡片 18px、按钮 10px、开关/滑块轨道圆角（胶囊 6–8px 高）、进度条 4px 高胶囊
- 字体：Unity 内置字体（LegacyRuntime/Arial）也可，字号层级：标题 22 Bold、分组小标题 12–13 半粗大写+字距感、正文 16、数值 15–16 右侧对齐；不要用描边/重阴影
- 间距：8pt 网格；卡片内边距 16；分组之间 14–18；行高 40–44
- 控件形态（用程序生成 9-slice 圆角 Sprite：Texture2D 64×64 + Sprite.Create border，即可做圆角矩形）：
  - **开关（Toggle）**：Apple 风格胶囊开关 51×31，OFF 灰底(rgba(120,120,128,0.32))，ON 绿底(#30D158)，白色圆点；替掉现在低音管理/全声道的方形按钮（或保留点击区）
  - **滑块（Slider）**：细轨道 + 白色圆形拇指（可拖），轨道命中区要够大（高 ≥ 32px 可点）；替代现有 UiBar 的粗条
  - **按钮**：胶囊/圆角 10 的浅灰玻璃（rgba(255,255,255,0.10)）白字；按下略亮；危险/激活态用强调色
  - **MUTE**：小胶囊按钮，静音时红底(#FF453A)白字
  - **电平表**：4–6px 细条，绿色正常、>-3dB 转橙红
- 布局建议（可微调，但保证不挡屏幕中心、和现在一样位于视线右下、世界空间 Canvas 3D 位置不变或相近）：
  1. 顶部：文件名（粗体）+ 右侧时间/状态；下方细进度条
  2. 主音量行（滑块 + dB 数值 + MUTE 小按钮）；旁边「打开文件」胶囊按钮
  3. 分组标题「声道 CHANNELS」下每声道卡片行：声道名（粗体，如 FL）+ MUTE 小胶囊 + dB 滑块 + dB 数值 + 电平细条 + 延迟 −/+ 微调（字号小、次要色）
  4. 分组标题「空间 SPATIAL」：距离感 RANGE 滑块 + 数值；混响 REVERB 滑块 + 数值；全声道 ALL CH 开关
  5. 分组标题「低音 BASS」：低音管理开关 + 分频胶囊按钮 + 说明小字
  6. 底部提示行（次要色 12–13 号）：快捷键提示 + 模式（桌面/VR）
- 浏览器面板也统一风格（同样的背景/圆角/按钮/文字层级），功能与行数不变。
- 保留所有现有交互与回调（滑块 onChanged、按钮、快捷键、行点击选中、刷新逻辑等），只换视觉与控件实现；字段名/方法名尽量少动，避免破坏 bootstrap 调用（`RefreshAll`, `RebuildRows`, `Select`, `ToggleMute`, `AdjustSelected`, `ShowBrowser`, `ToggleBrowser`, `BrowserOpen` 等）。
- 同步给 VR 射线点击时命中区要够大（阈值同现在）。

## 验收
1. Unity batchmode 编译 0 error；`BuildWindows` 成功。
2. 启动 exe 截图（用 `tools/st_capture.ps1` 或现有截图方式）确认新 UI 正常显示、无重叠/溢出/文字截断；给出截图文件路径。
3. 日志确认：`[ST][Reverb] ...`、`[ST][Range] ...`、`[ST][AllCh] ...`、settings.json 含 `reverbMix`/`rangeScale`/`forceAllChannels`。
4. 把源码/Build/日志同步回工作区；更新 `logs/PROGRESS.md` 并追加写 `logs/BUILD_REPORT.md` 章节「UI 重设计 + 混响」。

## 追加（2026-12-21 13:28 owner）：面板可移动 + Tab 召唤 + 音箱可视化开关
1. **面板可移动（世界空间拖拽）**：混音面板加一个可拖拽「把手/标题区」（面板顶部，视觉上有拖动暗示）。桌面模式在鼠标未锁定（ESC 解锁）时按住把手拖动 → 面板在相机前方沿视角平面移动（保持与相机距离不变），松手停住；位置存 settings（如 `panelPos` x,y,z，默认现值 (1.46,0.86,1.85)），下次启动恢复。文件浏览器面板跟随同一固定位置/朝向（或同步移动）。
2. **Tab 快速召唤**：按 Tab（以及 VR 手柄 Menu/左摇杆按下可选）把面板瞬移/平滑飞到「摄像机正前方悬浮」：放在相机前 ~1.6–1.8m、略低于视线中心（不挡屏幕中心），面朝相机并稍微后仰（约 10–18°），同时播放/解锁不需要；再次按 Tab 可回到上一位置（或每次召唤都到相机前）。日志 `[ST][UI] panel summon` / `panel moved`。
3. **可视化音响开关**：面板「空间」分组加开关「音箱显示 SPK VIS」：开=显示所有音箱小方块+标签，关=隐藏（只隐藏视觉，不影响发声/摆位）。状态存 settings（`speakerVisible` 默认 true）。快捷键可选（如 `C`）。
4. 以上都要持久化和日志，加入 `-sttest` 或新自测覆盖；Apple 风格开关/按钮统一。
