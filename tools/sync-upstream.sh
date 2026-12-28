#!/usr/bin/env bash
# 从 34736384/genshin-fps-unlock 同步 UnlockerStub（原样替换，不做本地修改）。
# 用法: tools/sync-upstream.sh <适配的游戏版本，如 7.4> [分支/标签，默认 netcore]
set -euo pipefail
game_version="${1:?用法: tools/sync-upstream.sh <游戏版本> [ref]}"
ref="${2:-netcore}"
root="$(cd "$(dirname "$0")/.." && pwd)"
dest="$root/external/genshin-fps-unlock"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

git clone --quiet --depth 1 --branch "$ref" https://github.com/34736384/genshin-fps-unlock "$tmp/src"
commit="$(git -C "$tmp/src" rev-parse HEAD)"
date="$(git -C "$tmp/src" log -1 --format=%cs)"

# 先确认新目录完整，再替换旧目录
test -f "$tmp/src/UnlockerStub/dllmain.cpp"
test -f "$tmp/src/LICENSE"
mkdir -p "$dest"
rm -rf "$dest/UnlockerStub"
cp -R "$tmp/src/UnlockerStub" "$dest/UnlockerStub"
cp "$tmp/src/LICENSE" "$dest/LICENSE"
printf 'commit=%s\ndate=%s\ngame_version=%s\n' "$commit" "$date" "$game_version" > "$dest/UPSTREAM"
echo "已同步到 $commit ($date)。接着运行 tools/build.ps1 -Test，IPC 契约测试会检查协议是否变化。"
