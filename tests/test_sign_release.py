import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
ZIP = "HutaoLauncher-0.7.0-win-x64.zip"

# 代替 gh，草稿内容放在 $RELEASE 里，上传和公开只记录下来
GH = r"""#!/usr/bin/env bash
case "$1 $2" in
  "release view")
    case "$*" in
      *isDraft*) echo true ;;
      *assets*) ls "$RELEASE" ;;
      *) echo "说明" ;;
    esac ;;
  "release list") echo "$LATEST" ;;
  "release download")
    while [ $# -gt 0 ]; do
      case "$1" in
        -p) files+=("$2"); shift ;;
        -D) folder="$2"; shift ;;
      esac
      shift
    done
    for file in "${files[@]}"; do [ ! -f "$RELEASE/$file" ] || cp "$RELEASE/$file" "$folder"; done ;;
  "api "*)
    case "$2" in
      */commits/v0.5.9) exit 1 ;;
      */commits/v0.6.9) echo 1111111111111111111111111111111111111111 ;;
      */commits/*) git -C "$REPO" rev-parse "${2##*/}^{commit}" ;;
    esac ;;
  "release upload"|"release edit") echo "$*" >> "$LOG" ;;
  *) echo "unexpected: $*" >&2; exit 1 ;;
esac
"""


@unittest.skipIf(os.name == "nt", "签名脚本只在 macOS 和 Linux 上运行")
class SignReleaseTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.dir = pathlib.Path(temp.name)
        self.repo, self.release, self.log = self.dir / "repo", self.dir / "release", self.dir / "log"
        keys = self.repo / "src/HutaoLauncher.Core/Update"
        for folder in (self.repo / "tools", keys, self.release, self.dir / "bin"):
            folder.mkdir(parents=True)
        shutil.copy(ROOT / "tools/sign-release.sh", self.repo / "tools")
        gh = self.dir / "bin/gh"
        gh.write_text(GH, encoding="utf-8")
        gh.chmod(0o755)
        self.key = self.dir / "key.pem"
        self.run_checked("openssl", "ecparam", "-name", "prime256v1", "-genkey", "-noout", "-out", self.key)
        self.run_checked("openssl", "ec", "-in", self.key, "-pubout", "-out", keys / "update-key.pem")
        self.git("init", "--quiet", "--initial-branch=main")
        self.commit()
        self.git("tag", "v0.6.0")
        self.commit()
        self.git("tag", "v0.7.0")
        self.build()

    def run_checked(self, *args):
        return subprocess.run([str(x) for x in args], check=True, capture_output=True, text=True).stdout.strip()

    def git(self, *args):
        return self.run_checked("git", "-C", self.repo, "-c", "user.name=test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", *args)

    def commit(self, message="test"):
        self.git("commit", "--quiet", "--allow-empty", "-m", message)

    def build(self):
        """和 package.yml 一样生成草稿里的文件。"""
        (self.release / ZIP).write_bytes(b"zip")
        (self.release / "HutaoLauncher-0.7.0-Setup.exe").write_bytes(b"setup")
        sha256 = self.run_checked("openssl", "dgst", "-sha256", "-r", self.release / ZIP).split()[0]
        (self.release / "build-info.txt").write_text(f"commit={self.git('rev-parse', 'v0.7.0')}\nsha256={sha256}\n")

    def sign(self, latest="v0.6.0"):
        env = os.environ | {"PATH": f"{self.dir / 'bin'}:{os.environ['PATH']}", "RELEASE": str(self.release), "REPO": str(self.repo),
                            "LOG": str(self.log), "LATEST": latest, "HUTAO_SIGNING_KEY": str(self.key), "GITHUB_REPOSITORY": "example/test"}
        return subprocess.run(["bash", str(self.repo / "tools/sign-release.sh"), "v0.7.0", "--yes"], env=env, capture_output=True, text=True)

    def assert_refused(self, result, text):
        self.assertNotEqual(0, result.returncode)
        self.assertIn(text, result.stderr)
        self.assertFalse(self.log.exists())

    def test_publishes_matching_draft(self):
        for latest in ("v0.6.0", ""):
            result = self.sign(latest)
            self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("--draft=false --latest", self.log.read_text())

    def test_refuses_when_a_newer_version_is_public(self):
        self.assert_refused(self.sign("v0.10.0"), "v0.10.0")

    def test_refuses_to_drop_changes_of_the_public_version(self):
        # 自动发布的版本还没有合并回来
        self.git("checkout", "--quiet", "-b", "auto", "v0.6.0")
        self.commit("auto")
        self.git("tag", "v0.6.1")
        self.git("checkout", "--quiet", "main")
        self.assert_refused(self.sign("v0.6.1"), "请先合并 v0.6.1")
        self.git("merge", "--quiet", "--no-edit", "v0.6.1")
        self.git("tag", "--force", "v0.7.0")
        self.build()
        result = self.sign("v0.6.1")
        self.assertEqual(0, result.returncode, result.stderr)

    def test_refuses_when_the_public_version_cannot_be_checked(self):
        self.assert_refused(self.sign("v0.6.9"), "git fetch")
        # 查询失败
        self.assert_refused(self.sign("v0.5.9"), "")

    def test_refuses_package_of_another_commit(self):
        self.commit()
        self.git("tag", "--force", "v0.7.0")
        self.assert_refused(self.sign(), "请等 CI 完成后再签名")
        self.build()
        self.assertEqual(0, self.sign().returncode)

    def test_refuses_replaced_or_unknown_package(self):
        (self.release / ZIP).write_bytes(b"other")
        self.assert_refused(self.sign(), "不一致")
        (self.release / "build-info.txt").unlink()
        self.assert_refused(self.sign(), "build-info.txt")


if __name__ == "__main__":
    unittest.main()
