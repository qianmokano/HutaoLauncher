#!/usr/bin/env bash
# 给 CI 创建的草稿 Release 签名并公开。
# 用法: tools/sign-release.sh v0.2.0 [--yes]
# --yes 跳过确认，供 .github/workflows/upstream.yml 使用。它的私钥存放在 GitHub 的 release 环境里，备用私钥不要上传。
# 私钥默认为 ~/.config/hutao-launcher/signing-key.pem，可用 HUTAO_SIGNING_KEY 指定。需要 gh、jq 和 openssl。
set -euo pipefail
tag="${1:?用法: tools/sign-release.sh <标签，如 v0.2.0>}"
yes=
case "${2:-}" in
  '') ;;
  --yes) yes=1 ;;
  *) echo "未知参数 $2" >&2; exit 1 ;;
esac
version="${tag#v}"
root="$(cd "$(dirname "$0")/.." && pwd)"
key="${HUTAO_SIGNING_KEY:-$HOME/.config/hutao-launcher/signing-key.pem}"
keys="$root/src/HutaoLauncher.Core/Update"
repo="${GITHUB_REPOSITORY:-qianmokano/HutaoLauncher}"
setup="HutaoLauncher-$version-Setup.exe"
zip="HutaoLauncher-$version-win-x64.zip"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
die() { echo "$1" >&2; exit 1; }

[ -f "$key" ] || die "没有找到私钥 $key"
[ "$(gh release view "$tag" -R "$repo" --json isDraft --jq .isDraft)" = true ] || die "$tag 不是草稿，不能重新签名"
# 防止标签在 GitHub 上被移到别的提交
local_commit="$(git -C "$root" rev-parse "$tag^{commit}")"
remote_commit="$(gh api "repos/$repo/commits/$tag" --jq .sha)"
[ "$local_commit" = "$remote_commit" ] || die "$tag 在本机和 GitHub 上指向不同的提交"

gh release view "$tag" -R "$repo" --json assets --jq '.assets[].name' | grep -qxF "$setup" || die "草稿里没有 $setup"

gh release download "$tag" -R "$repo" -p "$zip" -D "$tmp"
gh release view "$tag" -R "$repo" --json body --jq .body > "$tmp/notes"
jq -n --arg version "$version" --arg url "https://github.com/$repo/releases/download/$tag/$zip" \
  --argjson size "$(wc -c < "$tmp/$zip")" --arg sha256 "$(openssl dgst -sha256 -r "$tmp/$zip" | cut -d' ' -f1)" \
  --rawfile notes "$tmp/notes" '{version: $version, url: $url, size: $size, sha256: $sha256, notes: ($notes | rtrimstr("\n"))}' > "$tmp/payload"

openssl dgst -sha256 -sign "$key" -out "$tmp/signature" "$tmp/payload"
# 用错私钥时，已安装的启动器都会拒绝这次更新
verified=
for public in "$keys"/*.pem; do
  if openssl dgst -sha256 -verify "$public" -signature "$tmp/signature" "$tmp/payload" >/dev/null 2>&1; then verified=1; fi
done
[ -n "$verified" ] || die "私钥与程序内置的公钥不匹配"
jq -n --arg payload "$(openssl base64 -A -in "$tmp/payload")" --arg signature "$(openssl base64 -A -in "$tmp/signature")" \
  '{payload: $payload, signature: $signature}' > "$tmp/update.json"

echo "提交: $local_commit"
jq . "$tmp/payload"
if [ -z "$yes" ]; then
  read -r -p "签名并公开 ${tag}？用户的启动器会收到这次更新 [y/N] " answer
  [ "$answer" = y ] || die "已取消"
fi
gh release upload "$tag" "$tmp/update.json" -R "$repo" --clobber
gh release edit "$tag" -R "$repo" --draft=false --latest
