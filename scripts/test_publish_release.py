import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import publish_release as publisher


class PublishTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.dist = Path(temp.name)
        self.assets = []
        for name in ["serviceblood-1.0.0-linux-arm64.tar.gz",
                     "serviceblood-1.0.0-linux-x86_64.tar.gz",
                     "SHA256SUMS.txt"]:
            (self.dist / name).write_text(name)
            self.assets.append({"name": name, "state": "uploaded",
                                "digest": "sha256:" + hashlib.sha256(name.encode()).hexdigest()})
        self.release = {"id": 42, "tag_name": "v1.0.0", "draft": False,
                        "body": "Personal notes", "assets": self.assets}
        self.draft = dict(self.release, draft=True, body="<!-- serviceblood-run:123 -->")
        mock = patch("publish_release.gh")
        self.gh = mock.start()
        self.addCleanup(mock.stop)

    def publish(self):
        publisher.publish("v1.0.0", "123", self.dist)

    def test_mac_artifact_cannot_enter_linux_release(self):
        (self.dist / "serviceblood-1.0.0-macos-arm64.tar.gz").touch()
        with self.assertRaisesRegex(SystemExit, "both Linux"):
            self.publish()
        self.gh.assert_not_called()

    def test_missing_architecture_stops_before_publication(self):
        (self.dist / self.assets[0]["name"]).unlink()
        with self.assertRaisesRegex(SystemExit, "both Linux"):
            self.publish()
        self.gh.assert_not_called()

    def test_identical_release_unchanged(self):
        self.gh.return_value = json.dumps([[self.release]])
        self.publish()
        self.assertEqual(self.gh.call_count, 1)

    def test_conflict_stops_before_filling_gaps(self):
        self.release["assets"] = self.assets[1:]
        self.assets[-1]["digest"] = "sha256:different"
        self.gh.return_value = json.dumps([[self.release]])
        with self.assertRaisesRegex(SystemExit, "Conflicting"):
            self.publish()
        self.assertEqual(self.gh.call_count, 1)

    def test_only_missing_file_uploaded(self):
        partial = dict(self.release, assets=self.assets[:-1])
        self.gh.side_effect = [json.dumps([[partial]]), "", json.dumps([[self.release]])]
        self.publish()
        self.assertEqual(self.gh.call_args_list[1].args,
                         ("release", "upload", "v1.0.0", str(self.dist / "SHA256SUMS.txt")))
        self.assertEqual(self.gh.call_count, 3)

    def test_manual_draft_untouched(self):
        self.gh.return_value = json.dumps([[dict(self.release, draft=True)]])
        with self.assertRaisesRegex(SystemExit, "Existing draft"):
            self.publish()
        self.assertEqual(self.gh.call_count, 1)

    def test_create_verify_then_publish(self):
        self.gh.side_effect = ["[[]]", "", json.dumps([[dict(self.draft, assets=[])]]),
                               "", json.dumps([[self.draft]]), ""]
        self.publish()
        self.assertIn("--draft", self.gh.call_args_list[1].args)
        self.assertIn("draft=false", self.gh.call_args_list[-1].args)

    def test_incomplete_upload_leaves_draft(self):
        draft = json.dumps([[dict(self.draft, assets=[])]])
        self.gh.side_effect = [draft, "", draft]
        with self.assertRaisesRegex(SystemExit, "verify uploaded"):
            self.publish()
        self.assertEqual(self.gh.call_count, 3)

    def test_resume_verified_draft(self):
        self.gh.return_value = json.dumps([[self.draft]])
        self.publish()
        self.assertEqual(self.gh.call_count, 2)
        self.assertIn("draft=false", self.gh.call_args_list[-1].args)


if __name__ == "__main__":
    unittest.main()
