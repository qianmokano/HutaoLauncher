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

# 公开后会成为 latest，已有更新的版本时不能再公开，否则用户会收不到那个版本。
# 也要包含 latest 的全部改动，否则会丢掉自动发布的版本
check_latest() {
  local latest commit
  latest="$(gh release list -R "$repo" --exclude-drafts --exclude-pre-releases --json tagName,isLatest --jq '.[] | select(.isLatest) | .tagName')"
  [ -n "$latest" ] || return 0
  [ "$(printf '%s\n' "${latest#v}" "$version" | sort -V | tail -1)" = "$version" ] \
    || die "已经公开了更新的 ${latest}，不能再公开 ${tag}"
  commit="$(gh api "repos/$repo/commits/$latest" --jq .sha)"
  git -C "$root" cat-file -e "$commit^{commit}" 2>/dev/null \
    || die "本机没有 ${latest} 的提交 ${commit}，请先运行 git fetch --tags origin"
  git -C "$root" merge-base --is-ancestor "$commit" "$local_commit" \
    || die "$tag 不包含已公开的 ${latest}，公开后会丢掉它的改动。请先合并 ${latest}，再重新打标签"
}

[ -f "$key" ] || die "没有找到私钥 $key"
[ "$(gh release view "$tag" -R "$repo" --json isDraft --jq .isDraft)" = true ] || die "$tag 不是草稿，不能重新签名"
# 防止标签在 GitHub 上被移到别的提交
local_commit="$(git -C "$root" rev-parse "$tag^{commit}")"
remote_commit="$(gh api "repos/$repo/commits/$tag" --jq .sha)"
[ "$local_commit" = "$remote_commit" ] || die "$tag 在本机和 GitHub 上指向不同的提交"

check_latest

gh release view "$tag" -R "$repo" --json assets --jq '.assets[].name' | grep -qxF "$setup" || die "草稿里没有 $setup"

gh release download "$tag" -R "$repo" -p "$zip" -p build-info.txt -D "$tmp"
[ -f "$tmp/build-info.txt" ] || die "草稿里没有 build-info.txt，不能确认安装包来自哪个提交"
sha256="$(openssl dgst -sha256 -r "$tmp/$zip" | cut -d' ' -f1)"
# 标签移动后，草稿里可能还是旧提交的安装包
built_commit="$(sed -n 's/^commit=//p' "$tmp/build-info.txt" | tr -d '\r')"
[ "$built_commit" = "$local_commit" ] || die "草稿里的安装包来自提交 ${built_commit}，不是 $tag 现在的 ${local_commit}。请等 CI 完成后再签名"
[ "$(sed -n 's/^sha256=//p' "$tmp/build-info.txt" | tr -d '\r')" = "$sha256" ] || die "草稿里的 $zip 与 build-info.txt 不一致，请重新运行 CI"
gh release view "$tag" -R "$repo" --json body --jq .body > "$tmp/notes"
jq -n --arg version "$version" --arg url "https://github.com/$repo/releases/download/$tag/$zip" \
  --argjson size "$(wc -c < "$tmp/$zip")" --arg sha256 "$sha256" \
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
# 等待确认期间可能公开了别的版本
check_latest
gh release upload "$tag" "$tmp/update.json" -R "$repo" --clobber
gh release edit "$tag" -R "$repo" --draft=false --latest
