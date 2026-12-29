# Retrying native releases

Use a `v` tag matching the version in `package.blood`. A manual workflow
dispatch builds dry-run archives only. Select `include_macos` to also build
a macOS ARM64 workflow artifact. Tag pushes build Linux x86-64 and ARM64
only. They attest the archives, create a draft, verify GitHub's SHA-256
digests for both archives and `SHA256SUMS.txt`, then publish it. Leave the
hidden run ID comment in the draft while retrying.

If all builds passed and only `publish` failed, choose **Re-run failed jobs**
in GitHub Actions or run `gh run rerun RUN_ID --failed` while the original
artifacts are available. This keeps the same run ID and reuses those builds.

- Identical published files are left alone. Missing assets are added when
  GitHub permits uploads. Existing release notes are preserved.
- Conflicting digests, unverifiable assets and unrelated drafts stop the job.
  Compare the original artifacts with the release and check its provenance.
  Publish a new version if the distributed files need to change.
- Retries use the workflow from the original commit. These safeguards apply
  only to tags that include this workflow.
