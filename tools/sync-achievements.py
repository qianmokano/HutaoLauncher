#!/usr/bin/env python3
"""用法：tools/sync-achievements.py <游戏版本>，例如 tools/sync-achievements.py 7.3

从 theBowja/genshin-db 取得成就的编号、名称和说明，生成启动器内置的成就列表。
"""
import json
import pathlib
import re
import subprocess
import sys
import tempfile

REPO = "https://github.com/theBowja/genshin-db"
OUTPUT = pathlib.Path(__file__).resolve().parent.parent / "src/HutaoLauncher.Core/Achievements/achievements.json"
FOLDERS = ["achievements", "achievementgroups"]


def write_catalog(output, version, commit, goals):
    def count(groups):
        return sum(len(item["stages"]) for group in groups for item in group["items"])

    total = count(goals)
    if not goals or not total:
        sys.exit("没有取得成就数据，请检查上游目录。")
    if output.exists():
        old = json.loads(output.read_text("utf-8"))["goals"]
        if len(goals) < len(old) or total < count(old):
            sys.exit("成就分类或成就数量减少，请检查上游数据。")

    # 每个分类一行，更新时容易看出变化。写完再原子替换，避免留下半份文件。
    lines = ",\n".join(json.dumps(x, ensure_ascii=False, separators=(",", ":")) for x in goals)
    with tempfile.TemporaryDirectory(dir=output.parent) as folder:
        temp = pathlib.Path(folder) / output.name
        temp.write_text(f'{{"version":"{version}","source":"{commit}","goals":[\n{lines}\n]}}\n', "utf-8")
        temp.replace(output)
    print(f"{len(goals)} 个分类，{total} 个成就 → {output}")


def main():
    if len(sys.argv) != 2 or not re.fullmatch(r"\d+\.\d+", sys.argv[1]):
        sys.exit(__doc__)
    with tempfile.TemporaryDirectory() as folder:
        root = pathlib.Path(folder) / "db"

        def git(*args):
            return subprocess.run(["git", *args], check=True, capture_output=True, text=True).stdout.strip()

        git("clone", "--quiet", "--depth", "1", "--filter=blob:none", "--sparse", REPO, str(root))
        git("-C", str(root), "sparse-checkout", "set", *[f"src/data/ChineseSimplified/{x}" for x in FOLDERS])
        commit = git("-C", str(root), "rev-parse", "HEAD")
        achievements, groups = [
            [json.loads(x.read_text("utf-8")) for x in sorted((root / "src/data/ChineseSimplified" / name).glob("*.json"))]
            for name in FOLDERS
        ]

    items = {}
    ids = set()
    for x in sorted(achievements, key=lambda x: (x["sortOrder"], x["id"][0])):
        if len(set(x["id"])) != len(x["id"]) or len(x["id"]) != x["stages"] or ids & set(x["id"]):
            sys.exit(f"成就数据的格式变化了：{x['name']}")
        ids |= set(x["id"])
        stages = []
        for index, number in enumerate(x["id"], 1):
            stage = x[f"stage{index}"]
            if stage["reward"]["name"] != "原石":
                sys.exit(f"成就的奖励不是原石：{x['name']}")
            stages.append({"id": number, "text": stage["description"], "target": stage["progress"], "primogems": stage["reward"]["count"]})
        item = {"name": x["name"], "stages": stages}
        if x.get("isHidden"):
            item["hidden"] = True
        items.setdefault(x["achievementGroupId"], []).append(item)

    goals = [{"id": x["id"], "name": x["name"], "items": items.pop(x["id"])} for x in sorted(groups, key=lambda x: x["sortOrder"]) if x["id"] in items]
    if items:
        sys.exit(f"有成就不属于任何分类：{sorted(items)}")
    write_catalog(OUTPUT, sys.argv[1], commit, goals)


if __name__ == "__main__":
    main()
