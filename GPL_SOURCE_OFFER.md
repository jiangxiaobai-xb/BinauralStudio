# GPLv3 Source Code Offer / GPLv3 源码获取说明

SpatialTheater 的发行包内包含以下独立的 GPLv3 可执行程序（均通过外部进程调用，与主程序属于聚合关系）：

1. **FFmpeg / ffprobe** — `n8.1.4-43-gfc652537fd-20261220`
   - 上游源码 commit：`fc652537fd46691a7f29c9dcd2de4aaca45cec6f`
   - 对应源码归档：`ffmpeg-n8.1.4-43-gfc652537fd-source.tar.gz`（与本发行包放在同一个 GitHub Release 的 Assets 中）
   - 上游：<https://github.com/FFmpeg/FFmpeg>
   - 二进制来源：gyan.dev 的 Windows 构建（`--enable-gpl --enable-version3 --enable-libx264 --enable-libx265`，未修改）
2. **oadec** — v0.18.0
   - 对应源码归档：`oadec-v0.18.0-source.tar.gz`（与本发行包放在同一个 GitHub Release 的 Assets 中）
   - 上游：<https://github.com/blast1see/oadec>
3. **harletty (harletty-bridge)** — v0.10.0
   - 对应源码归档：`harletty-bridge-v0.10.0-source.tar.gz`（与本发行包放在同一个 GitHub Release 的 Assets 中）
   - 上游：<https://github.com/harletty/harletty-bridge>（tag `v0.10.0`）
   - 说明：二进制整体按 GPL-3.0-or-later 发布；其中 `damf` / `truehd` 等部分为 Apache-2.0，静态链接的 `dca` crate 为 LGPL-2.1-or-later。相关许可证全文见包内 `LICENSES/GPLv3.txt`、`LICENSES/LGPL-2.1.txt`、`LICENSES/Apache-2.0.txt`、`LICENSES/harletty-LICENSES.txt`、`LICENSES/NOTICE.dca`。

根据 GNU GPLv3 第 6 条，除随发行包一并提供的上述源码归档外，我们还提供**书面要约**：自本版本发布之日起至少三年内，任何获得本发行包的人都可以通过项目 Issue 页面 <https://github.com/jiangxiaobai-xb/SpatialTheater/issues> 联系我们，获取对应版本的完整源码（可提供相同内容的下载链接或实体介质，仅收取成本费）。

使用说明见包内 `MANUAL_zh.md` / `MANUAL_zh.txt`。许可证全文见包内 `LICENSES/`；其他第三方组件见 `THIRD_PARTY_NOTICES.md`。
