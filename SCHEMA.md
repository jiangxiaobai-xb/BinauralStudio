# SCHEMA.md — 空间影院 manifest 契约（v1）

日期：2026-12-21　适用：Unity 应用运行时（自带 ffmpeg/ffprobe）解析音频后**在内存中生成**的通道清单；
NAS 离线拆轨脚本也输出同一结构，便于交叉验证。

- 文件格式：UTF-8 JSON，无 BOM。
- 顶层对象为**单个 manifest**（不做数组包装；批量场景由应用自行维护列表）。
- 所有时间单位为秒（浮点），所有坐标已归一化到单位球（听者位于原点）。

---

## 1. 顶层字段

| 字段 | 类型 | 必填 | 说明 |
|---|---|---|---|
| `version` | int | 是 | 契约版本，当前恒为 `1` |
| `source` | string | 是 | 源文件标识：应用运行时为输入文件绝对路径（或仅 basename，由实现决定，但同一 session 内一致）。**不保证可移植**，仅用于显示/日志。 |
| `sampleRate` | int | 是 | 采样率 Hz（如 48000）。所有拆出的通道必须一致。 |
| `channels` | array | 是 | 通道数组，长度 = ffprobe 的 `channels`；下标即流内通道索引（0-based） |
| `duration` | number | 是 | 时长（秒，浮点，取自 ffprobe `format.duration` 或流 `duration`） |
| `layout` | string | 是 | 规范化布局键（见 §3）。是 ffprobe `channel_layout` 的**规范名**（去括号/别名归一），如 `5.1`、`7.1`、`5.1.2`、`ambix1` |
| `mode` | string | 是 | `"discrete"`（按通道摆音箱）或 `"ambisonic"`（整条送 AmbiX 解码器，不拆） |

### channels[] 元素

| 字段 | 类型 | 必填 | 说明 |
|---|---|---|---|
| `index` | int | 是 | 流内通道索引，0-based，与 `channels` 数组下标一致 |
| `name` | string | 是 | 标准声道名（见 §2）。ambisonic 模式为 ACN 名：`W`,`Y`,`Z`,`X`,`R`,`S`,`T`,`U`,`V`,`W2`… 或统称 `ACN0`…；推荐用 ACN 字母名 |
| `x` | number | 是 | Unity 坐标 X（右为正），单位球 |
| `y` | number | 是 | Unity 坐标 Y（上为正） |
| `z` | number | 是 | Unity 坐标 Z（前为正） |
| `gain` | number | 是 | 线性增益系数，默认 `1.0`；应用再乘每通道 UI 音量。LFE 建议 `0.5` 或按内容设定（实现可再叠加低通） |

- **坐标约定**：Unity 左手系，听者头部为原点，X=右，Y=上，Z=前（-Z 后）。方位角 `az` 从前方向右为正：
  `x = sin(az)·cos(el)`，`y = sin(el)`，`z = cos(az)·cos(el)`（半径 1）。
  应用按房间尺寸（`speakerRadius`）整体缩放即可，manifest 不存绝对米数。
- **LFE 例外**：`name="LFE"` 的通道 `x=y=z=0` 表示**非定位**，应用走 2D 低通分支（不摆音箱、不参与 HRTF 方位）。
- 允许附加字段（前向兼容）：如 `role:"center"`、`label`、`isLfe`。读取方应忽略未知字段。
- 读者必须校验：`channels.length` 与 `index` 连续；`mode=="discrete"` 时所有 `name` 在 §3 的表内。

---

## 2. Unity 坐标速查（单位球，radius=1）

| 声道 | az(°) | el(°) | x | y | z |
|---|---|---|---|---|---|
| FL | -30 | 0 | -0.500 | 0.000 | 0.866 |
| FR | +30 | 0 | +0.500 | 0.000 | 0.866 |
| FC | 0 | 0 | 0.000 | 0.000 | 1.000 |
| LFE | — | — | 0 | 0 | 0（非定位） |
| BL | -135 | 0 | -0.707 | 0.000 | -0.707 |
| BR | +135 | 0 | +0.707 | 0.000 | -0.707 |
| BC | 180 | 0 | 0.000 | 0.000 | -1.000 |
| SL | -90 | 0 | -1.000 | 0.000 | 0.000 |
| SR | +90 | 0 | +1.000 | 0.000 | 0.000 |
| TFL | -30 | +45 | -0.354 | 0.707 | 0.612 |
| TFR | +30 | +45 | +0.354 | 0.707 | 0.612 |
| TBL | -135 | +45 | -0.500 | 0.707 | -0.500 |
| TBR | +135 | +45 | +0.500 | 0.707 | -0.500 |
| TSL | -90 | +45 | -0.707 | 0.707 | 0.000 |
| TSR | +90 | +45 | +0.707 | 0.707 | 0.000 |
| TBC | 180 | +45 | 0.000 | 0.707 | -0.707 |
| TFC | 0 | +45 | 0.000 | 0.707 | 0.707 |

> 传统 5.1/7.1 的 `BL/BR` 是 ITU 定义的 ±135° 后置；`SL/SR` 是 ±90° 侧置。7.1 同时用两者。
> 5.1.4 中 ffmpeg 的 `5.1.4` = SL+SR 侧环绕 + 4 个顶置（TFL/TFR/TBL/TBR），按本表即可。

---

## 3. 布局表（ffprobe `channel_layout` → 规范 `layout` → 通道顺序）

`channels[]` 的数组下标 = ffprobe 流内通道顺序，**必须与下表顺序逐位对应**（这是 ffmpeg 的 native 顺序，`channelsplit` 输出也按此顺序）。

| ffprobe channel_layout | 规范 `layout` | ch | 通道顺序（index 0..n-1） |
|---|---|---|---|
| `mono` | `mono` | 1 | FC |
| `stereo` | `stereo` | 2 | FL, FR |
| `2.1` | `2.1` | 3 | FL, FR, LFE |
| `3.0` | `3.0` | 3 | FL, FR, FC |
| `3.0(back)` | `3.0(back)` | 3 | FL, FR, BC |
| `3.1` | `3.1` | 4 | FL, FR, FC, LFE |
| `4.0` | `4.0` | 4 | FL, FR, FC, BC |
| `quad` | `quad` | 4 | FL, FR, BL, BR |
| `quad(side)` | `quad(side)` | 4 | FL, FR, SL, SR |
| `4.1` | `4.1` | 5 | FL, FR, FC, LFE, BC |
| `5.0` | `5.0` | 5 | FL, FR, FC, BL, BR |
| `5.0(side)` | `5.0(side)` | 5 | FL, FR, FC, SL, SR |
| `5.1` | `5.1` | 6 | FL, FR, FC, LFE, BL, BR |
| `5.1(side)` | `5.1(side)` | 6 | FL, FR, FC, LFE, SL, SR |
| `6.0` | `6.0` | 6 | FL, FR, FC, BC, SL, SR |
| `6.1` | `6.1` | 7 | FL, FR, FC, LFE, BC, SL, SR |
| `6.1(back)` | `6.1(back)` | 7 | FL, FR, FC, LFE, BL, BR, BC |
| `7.0` | `7.0` | 7 | FL, FR, FC, BL, BR, SL, SR |
| `7.1` | `7.1` | 8 | FL, FR, FC, LFE, BL, BR, SL, SR |
| `7.1(wide)` | `7.1(wide)` | 8 | FL, FR, FC, LFE, BL, BR, FLC, FRC |
| `5.1.2` | `5.1.2` | 8 | FL, FR, FC, LFE, SL, SR, TFL, TFR |
| `5.1.2(back)` | `5.1.2(back)` | 8 | FL, FR, FC, LFE, BL, BR, TFL, TFR |
| `5.1.4` | `5.1.4` | 10 | FL, FR, FC, LFE, SL, SR, TFL, TFR, TBL, TBR |
| `7.1.2` | `7.1.2` | 10 | FL, FR, FC, LFE, BL, BR, SL, SR, TFL, TFR |
| `7.1.4` | `7.1.4` | 12 | FL, FR, FC, LFE, BL, BR, SL, SR, TFL, TFR, TBL, TBR |
| `9.1.4` | `9.1.4` | 14 | FL, FR, FC, LFE, BL, BR, FLC, FRC, SL, SR, TFL, TFR, TBL, TBR |
| `9.1.6` | `9.1.6` | 16 | 同 9.1.4 + TSL, TSR |

补充映射规则（应用侧 `ProbeLayout()`）：
1. **首选** `ffprobe -v error -select_streams a:0 -show_entries stream=channels,channel_layout,sample_rate,codec_name -of json <file>` 的 `channel_layout`。
2. 若 `channel_layout` 为空/`unknown`：按 `channels` 回退：1→`mono`，2→`stereo`，6→`5.1`，8→`7.1`；其他自定义布局则按"前 n 声道顺序映射"或降级为 stereo 并在 UI 提示。
3. `channel_layout` 若为 `5.1(side)`（很多 AC3/FLAC 文件如此）**不要**强转 `5.1`：保留 `5.1(side)`，用 SL/SR 坐标（±90°）。
4. 非常见布局（`hexagonal`/`octagonal`/`cube`/`22.2` 等）可返回 `layout:"unsupported"`，由应用提示。

### 3.1 Ambisonics（mode = `"ambisonic"`）

| 声道数 | 阶数 | 规范 `layout` | channel name（index 0..n-1，ACN 顺序） |
|---|---|---|---|
| 4 | FOA (1st) | `ambix1` | W, Y, Z, X |
| 9 | SOA (2nd) | `ambix2` | W, Y, Z, X, V, T, R, S, U |
| 16 | TOA (3rd) | `ambix3` | W, Y, Z, X, V, T, R, S, U, Q, O, M, K, L, N, P |

- 归一化：AmbiX = **SN3D**（1 阶 = 0.5~1 阶高斯归一化的变体；ffmpeg 的 `pan` 手写编码需自行用 √2/1 因子）。
- 流内顺序：**ACN**（0=W,1=Y,2=Z,3=X）。AmbiX 约定即 ACN/SN3D，不是 FuMa。
- `channels[]` 的 `x,y,z` 在 ambisonic 模式**无空间含义**，一律 `0,0,0`；`gain` 为整体增益（默认 1.0）。
- 判定：WAV/FLAC 的 `channel_layout` 无法表达 ambisonics，ffprobe 会报 `4.0`/`9.0`/`16 channels`。因此：
  - 应用仅在**用户显式指定**或文件按命名约定（basename 含 `ambix`/`ambi`/`foa`/`soa`/`toa`）时，才把 4/9/16 声道判为 `ambisonic`；
  - 否则 4 声道按 `4.0` 离散处理。
  - 拆分脚本/生成器已知源为 AmbiX 时，直接写 `mode:"ambisonic"` + `layout:"ambixN"`。

---

## 4. 示例

### 4.1 5.1 离散（`testaudio/test_5.1.flac` 对应）

```json
{
  "version": 1,
  "source": "/vol1/.../testaudio/test_5.1.flac",
  "sampleRate": 48000,
  "channels": [
    { "index": 0, "name": "FL",  "x": -0.500, "y": 0.0, "z": 0.866, "gain": 1.0 },
    { "index": 1, "name": "FR",  "x":  0.500, "y": 0.0, "z": 0.866, "gain": 1.0 },
    { "index": 2, "name": "FC",  "x":  0.000, "y": 0.0, "z": 1.000, "gain": 1.0 },
    { "index": 3, "name": "LFE", "x":  0.000, "y": 0.0, "z": 0.000, "gain": 0.5 },
    { "index": 4, "name": "BL",  "x": -0.707, "y": 0.0, "z": -0.707, "gain": 1.0 },
    { "index": 5, "name": "BR",  "x":  0.707, "y": 0.0, "z": -0.707, "gain": 1.0 }
  ],
  "duration": 29.994667,
  "layout": "5.1",
  "mode": "discrete"
}
```

### 4.2 AmbiX 一阶（`testaudio/test_ambix1.wav` 对应）

```json
{
  "version": 1,
  "source": "test_ambix1.wav",
  "sampleRate": 48000,
  "channels": [
    { "index": 0, "name": "W", "x": 0, "y": 0, "z": 0, "gain": 1.0 },
    { "index": 1, "name": "Y", "x": 0, "y": 0, "z": 0, "gain": 1.0 },
    { "index": 2, "name": "Z", "x": 0, "y": 0, "z": 0, "gain": 1.0 },
    { "index": 3, "name": "X", "x": 0, "y": 0, "z": 0, "gain": 1.0 }
  ],
  "duration": 30.0,
  "layout": "ambix1",
  "mode": "ambisonic"
}
```

---

## 5. 从 ffprobe 到 manifest 的字段映射

| manifest 字段 | ffprobe 来源 | 备注 |
|---|---|---|
| `sampleRate` | `streams[0].sample_rate` (或 `stream.sample_rate`) | int |
| `duration` | `format.duration` 优先；缺失用 `stream.duration` | 浮点秒 |
| `layout` | `stream.channel_layout` → §3 表规范化；ambisonic 特判 | 见 §3.1 |
| `channels.length` | `stream.channels` | 必须相等 |
| `channels[i].name` | 由 `layout` 查表 + 下标 i | 不用 ffprobe 的逐通道名（它不给） |
| `channels[i].x/y/z` | 由 `name` 查 §2 坐标表 | LFE → 0,0,0 |
| `channels[i].gain` | 默认 1.0；LFE 默认 0.5（可配置） | |
| `mode` | `ambisonic` 判定见 §3.1，否则 `discrete` | |
| `version` | 常量 1 | |

### 参考命令（NAS 侧验证/离线拆轨）

```bash
# 探测
ffprobe -v error -select_streams a:0 \
  -show_entries stream=codec_name,sample_rate,channels,channel_layout,duration \
  -show_entries format=duration -of json input.mkv

# 按 layout 拆成单声道（输出顺序 = 表中通道顺序，channelsplit 不重排）
ffmpeg -i input.mkv -filter_complex \
  "[0:a]channelsplit=channel_layout=5.1[FL][FR][FC][LFE][BL][BR]" \
  -map "[FL]" FL.flac -map "[FR]" FR.flac -map "[FC]" FC.flac \
  -map "[LFE]" LFE.flac -map "[BL]" BL.flac -map "[BR]" BR.flac
```
