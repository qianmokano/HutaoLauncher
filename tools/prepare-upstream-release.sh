#!/usr/bin/env bash
# 上游发布新版后，在本仓库最新的已公开版本上同步 UnlockerStub 并递增修订号，提交到本地分支 auto/vX.Y.Z。
# 只改本地仓库，不推送，也不影响当前工作区。由 .github/workflows/upstream.yml 调用。
# 用法: tools/prepare-upstream-release.sh [--force] [--base <标签>]
#   --force  UnlockerStub 没有变化时也生成提交，用于试运行
#   --base   指定基准版本，默认为最新的已公开版本
# 结果以 key=value 输出到标准输出，说明输出到标准错误。需要 gh、jq 和 curl。
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
repo="${GITHUB_REPOSITORY:-qianmokano/HutaoLauncher}"
upstream="34736384/genshin-fps-unlock"
stub="external/genshin-fps-unlock"
force=
base=
say() { echo "$1" >&2; }
die() { say "$1"; exit 1; }
while [ $# -gt 0 ]; do
  case "$1" in
    --force) force=1 ;;
    --base) base="${2:?--base 需要标签}"; shift ;;
    *) die "未知参数 $1" ;;
  esac
  shift
done

# 以已公开的版本为准，不用 main：main 上可能有还没发布的改动
[ -n "$base" ] || base="$(gh release view -R "$repo" --json tagName --jq .tagName)"
[[ "$base" =~ ^v([0-9]+)\.([0-9]+)\.([0-9]+)$ ]] || die "无法识别版本标签 $base"
major="${BASH_REMATCH[1]}" minor="${BASH_REMATCH[2]}" patch="${BASH_REMATCH[3]}"
old() { git -C "$root" show "$base:$stub/UPSTREAM" | sed -n "s/^$1=//p"; }
old_commit="$(old commit)"
old_game="$(old game_version)"

# releases/latest 不包含草稿和预发布版
tag="$(gh api "repos/$upstream/releases/latest" --jq .tag_name)"
[[ "$tag" =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]] || die "上游标签格式异常"
echo "upstream=$tag"

tmp="$(mktemp -d)"
cleanup() {
  local code=$?
  git -C "$root" worktree remove --force "$tmp/tree" 2>/dev/null || true
  rm -rf "$tmp"
  exit "$code"
}
trap cleanup EXIT
git -c advice.detachedHead=false clone --quiet --depth 1 --branch "$tag" "https://github.com/$upstream" "$tmp/upstream"
new_commit="$(git -C "$tmp/upstream" rev-parse HEAD)"

if [ "$(git -C "$tmp/upstream" rev-parse HEAD:UnlockerStub)" = "$(git -C "$root" rev-parse "$base:$stub/UnlockerStub")" ]; then
  if [ -z "$force" ]; then
    say "$base 的 UnlockerStub 与上游 $tag 相同，不用发布。"
    echo "changed=false"
    exit 0
  fi
else
  # 防止降级：手动同步过的提交可能比上游最新的正式版还新
  status="$(gh api "repos/$upstream/compare/$old_commit...$new_commit" --jq .status)"
  if [ "$status" != ahead ]; then
    say "上游 $tag 不比 $base 使用的 $old_commit 新（${status}），不用发布。"
    echo "changed=false"
    exit 0
  fi
fi

# 上游不一定写明适配的游戏版本，这里取当前正式服的版本。拿不到时沿用原值，最多是多提示一次可能失效
api='https://hyp-api.mihoyo.com/hyp/hyp-connect/api/getGameBranches?launcher_id=jGHBHlcOq1&game_ids%5B%5D=1Z8W5NHUQb'
game="$(curl -fsS --retry 3 --max-time 30 "$api" \
  | jq -r '.data.game_branches[] | select(.game.biz == "hk4e_cn") | .main.tag' || true)"
if [[ "$game" =~ ^([0-9]+\.[0-9]+)(\.[0-9]+)*$ ]]; then
  game="$(printf '%s\n' "$old_game" "${BASH_REMATCH[1]}" | sort -V | tail -1)"
else
  say "没有取得游戏版本，沿用 ${old_game}。"
  game="$old_game"
fi

# 避开已有的标签，包括还没公开的
while IFS= read -r existing; do
  if [[ "$existing" =~ ^v$major\.$minor\.([0-9]+)$ ]] && [ "${BASH_REMATCH[1]}" -gt "$patch" ]; then
    patch="${BASH_REMATCH[1]}"
  fi
done < <(git -C "$root" tag -l "v$major.$minor.*")
version="$major.$minor.$((patch + 1))"
branch="auto/v$version"

git -C "$root" worktree add --quiet --force -B "$branch" "$tmp/tree" "$base"
"$tmp/tree/tools/sync-upstream.sh" "$game" "$tag" >&2
grep -qx "commit=$new_commit" "$tmp/tree/$stub/UPSTREAM" || die "上游标签 $tag 在同步过程中变了"
props="$tmp/tree/Directory.Build.props"
sed "s|<Version>[^<]*</Version>|<Version>$version</Version>|" "$props" > "$tmp/props"
cat "$tmp/props" > "$props"
grep -qF "<Version>$version</Version>" "$props" || die "没有找到版本号"
# external 里的文件可能被上游或本仓库的 .gitignore 忽略，要强制加入
git -C "$tmp/tree" add -f -A "$stub"
git -C "$tmp/tree" add Directory.Build.props
git -C "$tmp/tree" commit --quiet -m "同步上游 ${tag}，版本号改为 $version"
if [ "$(git -C "$tmp/tree" rev-parse "HEAD:$stub/UnlockerStub")" != "$(git -C "$tmp/upstream" rev-parse HEAD:UnlockerStub)" ]; then
  die "提交里的 UnlockerStub 与上游不一致"
fi

say "已在 $base 上生成 ${branch}。"
echo "changed=true"
echo "base=$base"
echo "tag=v$version"
echo "branch=$branch"
echo "commit=$(git -C "$tmp/tree" rev-parse HEAD)"
echo "game_version=$game"
