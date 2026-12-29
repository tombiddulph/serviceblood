"""Publish verified native archives without replacing existing downloads."""

import hashlib
import json
import os
from pathlib import Path
import subprocess


def gh(*args):
    return subprocess.check_output(["gh", *args], text=True)


def find_release(tag):
    # Include drafts. API failures must abort rather than look like a missing tag.
    pages = json.loads(gh("api", "repos/{owner}/{repo}/releases?per_page=100",
                          "--paginate", "--slurp"))
    matches = [r for page in pages for r in page if r["tag_name"] == tag]
    if len(matches) > 1:
        raise SystemExit(f"Multiple releases for {tag}; review manually")
    return matches[0] if matches else None


def missing_assets(release, files):
    existing = {a["name"]: a for a in release["assets"]}
    missing = []
    for path in files:
        asset = existing.get(path.name)
        if asset is None:
            missing.append(path)
            continue
        digest = "sha256:" + hashlib.sha256(path.read_bytes()).hexdigest()
        if asset["state"] != "uploaded" or asset.get("digest") != digest:
            raise SystemExit(f"Conflicting or unverifiable asset: {path.name}")
    return missing


def publish(tag, run_id, dist):
    targets = ("linux-arm64", "linux-x86_64", "macos-arm64")
    files = [dist / f"serviceblood-{tag[1:]}-{target}.tar.gz" for target in targets]
    files.append(dist / "SHA256SUMS.txt")
    if set(dist.iterdir()) != set(files) or not all(p.is_file() for p in files):
        raise SystemExit("Expected all three native archives and SHA256SUMS.txt")

    marker = f"<!-- serviceblood-run:{run_id} -->"
    release = find_release(tag)
    if release is None:
        gh("release", "create", tag, "--draft", "--verify-tag", "--title",
           f"ServiceBlood {tag}", "--generate-notes", "--notes", marker)
        release = find_release(tag)
        if not release or not release["draft"]:
            raise SystemExit("Could not verify new draft")
    if release["draft"] and marker not in (release["body"] or ""):
        raise SystemExit("Existing draft belongs to another run; review manually")

    # Check all conflicts before the first upload. Never pass --clobber.
    missing = missing_assets(release, files)
    if missing:
        if release.get("immutable"):
            raise SystemExit("Immutable release is missing assets")
        gh("release", "upload", tag, *map(str, missing))
        updated = find_release(tag)
        if not updated or updated["id"] != release["id"] or missing_assets(updated, files):
            raise SystemExit("Could not verify uploaded assets")
        release = updated
    if release["draft"]:
        if marker not in (release["body"] or ""):
            raise SystemExit("Draft changed during upload")
        gh("api", "--method", "PATCH", f"repos/{{owner}}/{{repo}}/releases/{release['id']}",
           "-F", "draft=false")
    print(f"{tag}: all four assets verified")


if __name__ == "__main__":
    publish(os.environ["TAG"], os.environ["GITHUB_RUN_ID"], Path("dist"))
