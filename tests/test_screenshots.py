import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
FILES = ("home.png", "play-time.png", "achievements.png")

# 代替 kano，不需要连接 Windows 桌面。
SSH = r"""#!/usr/bin/env bash
set -eu
case "$2" in
    *mktemp*) echo artifacts/screenshots.test1234 ;;
    *"tar -xf -"*) tar -xf - -C "$REMOTE" ;;
    *powershell.exe*)
        test -s "$REMOTE/tools/screenshots/Program.cs"
        test ! -e "$REMOTE/src/bin"
        test "$MODE" != failed ;;
    *"tar -cf -"*)
        cd "$REMOTE"
        for file in home.png play-time.png achievements.png; do echo new > "$file"; done
        if [[ $MODE == incomplete ]]; then tar -cf - home.png; else tar -cf - *.png; fi ;;
    *"rm -rf"*) touch "$REMOTE/cleaned" ;;
    *) exit 2 ;;
esac
"""


@unittest.skipIf(os.name == "nt", "通过 SSH 截图的脚本在 Mac 上运行")
class ScreenshotTests(unittest.TestCase):
    def test_only_replaces_complete_sets(self):
        for mode in ("failed", "incomplete", "success"):
            with self.subTest(mode=mode), tempfile.TemporaryDirectory() as folder:
                repo = pathlib.Path(folder)
                remote = repo / "remote"
                remote.mkdir()
                (repo / "tools/screenshots").mkdir(parents=True)
                shutil.copy(ROOT / "tools/screenshots.sh", repo / "tools")
                (repo / "tools/screenshots/Program.cs").write_text("sample")
                (repo / "src/bin").mkdir(parents=True)
                (repo / "src/bin/ignored").touch()
                (repo / ".gitignore").write_text("bin/\n")
                subprocess.run(["git", "init", "-q"], cwd=repo, check=True)
                (repo / "ssh").write_text(SSH)
                (repo / "ssh").chmod(0o755)
                out = repo / "docs/screenshots"
                out.mkdir(parents=True)
                for name in FILES:
                    (out / name).write_text("old")
                env = dict(os.environ, MODE=mode, REMOTE=str(remote), PATH=f"{repo}:{os.environ['PATH']}")
                result = subprocess.run(["bash", "tools/screenshots.sh"], cwd=repo, env=env, capture_output=True)
                self.assertEqual(result.returncode == 0, mode == "success", result.stderr)
                self.assertTrue((remote / "cleaned").exists())
                for name in FILES:
                    self.assertEqual((out / name).read_text().strip(), "new" if mode == "success" else "old")
