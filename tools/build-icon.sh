#!/usr/bin/env bash
# 由 Assets 里的 SVG 重新生成 App.ico 和通知图标 Toast.png，需要 Chrome、ImageMagick 和 Python 3。
# 32 像素及以下用 App.small.svg：五官和帽饰更大，去掉细节。
set -euo pipefail
assets="$(cd "$(dirname "$0")/../src/HutaoLauncher/Assets" && pwd)"
chrome="${CHROME:-/Applications/Google Chrome.app/Contents/MacOS/Google Chrome}"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

for name in App App.small; do
    printf '<body style="margin:0"><img src="file://%s" width="1024" height="1024" style="display:block">' "$assets/$name.svg" > "$tmp/$name.html"
    "$chrome" --headless --disable-gpu --hide-scrollbars --allow-file-access-from-files \
        --default-background-color=00000000 --force-device-scale-factor=1 --window-size=1024,1024 \
        --screenshot="$tmp/$name.png" "file://$tmp/$name.html" 2>/dev/null
done

images=()
for size in 16 20 24 32 40 48 64 128 256; do
    source=App
    if [ "$size" -le 32 ]; then source=App.small; fi
    magick "$tmp/$source.png" -filter Lanczos -resize "${size}x${size}" -strip -depth 8 "PNG32:$tmp/$size.png"
    images+=("$tmp/$size.png")
done

cp "$tmp/128.png" "$assets/Toast.png"

# ImageMagick 会把各尺寸存成位图，文件大很多，所以自己打包 PNG
python3 - "$assets/App.ico" "${images[@]}" <<'PY'
import struct, sys
images = [open(p, "rb").read() for p in sys.argv[2:]]
header, offset = struct.pack("<3H", 0, 1, len(images)), 6 + 16 * len(images)
for data in images:
    size = struct.unpack(">I", data[16:20])[0] % 256  # 256 在 ICO 里记作 0
    header += struct.pack("<4B2H2I", size, size, 0, 0, 1, 32, len(data), offset)
    offset += len(data)
open(sys.argv[1], "wb").write(header + b"".join(images))
PY
