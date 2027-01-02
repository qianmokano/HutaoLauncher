#!/usr/bin/env bash
# Run the README screenshot workflow on kano without changing its checkout.
set -euo pipefail
cd "$(dirname "$0")/.."

repo=/d/qianm/Desktop/HutaoLauncher
work=$(ssh kano "cd $repo && mkdir -p artifacts && mktemp -d artifacts/screenshots.XXXXXXXX")
[[ $work =~ ^artifacts/screenshots\.[a-zA-Z0-9]{8}$ ]] || exit 1
local_dir=$(mktemp -d)
cleanup() {
    rm -rf "$local_dir"
    ssh kano "cd $repo && rm -rf -- '$work'"
}
trap cleanup EXIT

# Include work in progress, excluding ignored build products and macOS metadata.
tar_flags=()
if [[ $OSTYPE == darwin* ]]; then tar_flags=(--no-xattrs --no-mac-metadata); fi
git ls-files -co --exclude-standard -z -- src tools/screenshots tools/screenshots.ps1 \
    Directory.Build.props global.json tools/build.ps1 external licenses LICENSE THIRD-PARTY-NOTICES.md |
    COPYFILE_DISABLE=1 tar "${tar_flags[@]}" -cf - --null -T - |
    ssh kano "cd $repo/$work && tar -xf -"
ssh kano "cd $repo/$work && powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/screenshots.ps1"
files=(home.png play-time.png achievements.png)
ssh kano "cd $repo/$work/docs/screenshots && tar -cf - ${files[*]}" | tar -xf - -C "$local_dir"
for file in "${files[@]}"; do
    [[ -s "$local_dir/$file" ]] || { echo "Missing screenshot: $file" >&2; exit 1; }
done
mkdir -p docs/screenshots
for file in "${files[@]}"; do
    cp "$local_dir/$file" "docs/screenshots/$file"
done
