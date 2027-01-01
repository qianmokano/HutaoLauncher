import json
import pathlib
import runpy
import tempfile
import unittest
from unittest.mock import patch

script = pathlib.Path(__file__).resolve().parents[1] / "tools/sync-achievements.py"
write_catalog = runpy.run_path(str(script))["write_catalog"]


class CatalogTests(unittest.TestCase):
    def test_preserves_existing_catalog_on_missing_or_partial_data(self):
        group = {"items": [{"stages": [{"id": 1}, {"id": 2}]}]}
        with tempfile.TemporaryDirectory() as folder:
            output = pathlib.Path(folder) / "achievements.json"
            write_catalog(output, "7.3", "old", [group])
            original = output.read_bytes()
            for goals in ([], [{"items": []}], [{"items": [{"stages": [{"id": 1}]}]}]):
                with self.assertRaises(SystemExit):
                    write_catalog(output, "7.4", "new", goals)
                self.assertEqual(original, output.read_bytes())
            with patch.object(pathlib.Path, "replace", side_effect=OSError), self.assertRaises(OSError):
                write_catalog(output, "7.4", "new", [group])
            self.assertEqual(original, output.read_bytes())
            write_catalog(output, "7.4", "new", [group])
            self.assertEqual("new", json.loads(output.read_bytes())["source"])
