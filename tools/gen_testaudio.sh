#!/usr/bin/env bash
# 生成空间影院测试素材（NAS 本地 ffmpeg）
# 用法：bash tools/gen_testaudio.sh [outdir]
set -euo pipefail
HERE="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${1:-$HERE/testaudio}"
mkdir -p "$OUT"
FF="ffmpeg -hide_banner -loglevel error -y"

# 每声道闪烁窗：k 通道在 mod(t - k*0.5, period) < 0.6 时发声（0.6s 窗，0.5s 错开，轻微重叠）
win() { # $1=offset_seconds $2=period  $3=channel_layout_label
  echo "aformat=channel_layouts=${3},volume=volume='if(lt(mod(t-${1}\,${2})\,0.6)\,1\,0)':eval=frame"
}

# ---------- 5.1 : FL FR FC LFE BL BR ----------
# 频率 440 / 550 / 660 / 80(LFE) / 770 / 880，period 3.0s
$FF \
  -f lavfi -i "sine=frequency=440:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=550:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=660:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=80:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=770:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=880:sample_rate=48000:duration=30" \
  -filter_complex "\
[0:a]$(win 0.0 3.0 FL)[a0];\
[1:a]$(win 0.5 3.0 FR)[a1];\
[2:a]$(win 1.0 3.0 FC)[a2];\
[3:a]lowpass=f=120,$(win 1.5 3.0 LFE)[a3];\
[4:a]$(win 2.0 3.0 BL)[a4];\
[5:a]$(win 2.5 3.0 BR)[a5];\
[a0][a1][a2][a3][a4][a5]join=inputs=6:channel_layout=5.1[a]" \
  -map "[a]" -c:a flac -sample_fmt s16 -ar 48000 "$OUT/test_5.1.flac"

# ---------- 7.1 : FL FR FC LFE BL BR SL SR ----------
# 频率 440 / 550 / 660 / 80(LFE) / 770 / 880 / 990 / 1100，period 4.0s
$FF \
  -f lavfi -i "sine=frequency=440:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=550:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=660:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=80:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=770:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=880:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=990:sample_rate=48000:duration=30" \
  -f lavfi -i "sine=frequency=1100:sample_rate=48000:duration=30" \
  -filter_complex "\
[0:a]$(win 0.0 4.0 FL)[a0];\
[1:a]$(win 0.5 4.0 FR)[a1];\
[2:a]$(win 1.0 4.0 FC)[a2];\
[3:a]lowpass=f=120,$(win 1.5 4.0 LFE)[a3];\
[4:a]$(win 2.0 4.0 BL)[a4];\
[5:a]$(win 2.5 4.0 BR)[a5];\
[6:a]$(win 3.0 4.0 SL)[a6];\
[7:a]$(win 3.5 4.0 SR)[a7];\
[a0][a1][a2][a3][a4][a5][a6][a7]join=inputs=8:channel_layout=7.1[a]" \
  -map "[a]" -c:a flac -sample_fmt s16 -ar 48000 "$OUT/test_7.1.flac"

# ---------- AmbiX FOA : 4ch W Y Z X(ACN: W Y Z X) ----------
# 单声道 660Hz → SN3D 编码，声源方向 +X（前）：W=0.707, Y=0, Z=0, X=0.707（近似，用于解码链路测试）
# AmbiX 约定：ACN 顺序 0=W 1=Y 2=Z 3=X；SN3D 归一化。
$FF \
  -f lavfi -i "sine=frequency=660:sample_rate=48000:duration=30" \
  -af "pan=4c|c0=0.7071*c0|c1=0.6124*c0|c2=0.5*c0|c3=0.6124*c0" \
  -c:a pcm_s24le -ar 48000 -channel_layout 4.0 "$OUT/test_ambix1.wav"

echo "done -> $OUT"
ls -lh "$OUT"
