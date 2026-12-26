# How to make a release

The release files are built by the [Release workflow](../.github/workflows/release.yml) when a version tag is pushed. Nobody builds them on their own PC, so everybody can see which commit and which workflow run produced them.

## Prepare the release
- Check that all intended PRs are merged.
- Update `AssemblyVersion` and `FileVersion` in `Yafc/Yafc.csproj`. The top of `changelog.txt` explains what each number means.
- Fill in the version and the date of the unreleased section in `changelog.txt`.
- Merge these changes into master with a PR, like any other change.

## Build the release
- Tag the merge commit on master with the version and push the tag to the Yafc-CE repository, for example:
  ```
  git tag v2.22.0 <commit>
  git push <remote> v2.22.0
  ```
  Only admins can push version tags.
- The workflow checks that the tagged commit is on master and that the tag matches the versions in `Yafc.csproj` and `changelog.txt`. Then it runs the tests, builds the release files, attests them and creates a draft release.
- If the workflow fails, fix the problem on master with a PR and tag the fixed commit.

## Publish the release
- Open the draft on the Releases page. Its notes are generated from the titles of the merged PRs, edit them where needed.
- Check that all six files are attached, then publish the draft.
- Update the latest version in the Discord sticky message.

## Verify a download
The draft release explains this to users as well. With the [GitHub CLI](https://cli.github.com/) you can check that a file was built by the Release workflow of this repository:
```
gh attestation verify Yafc-CE-Windows-2.22.0.zip --repo Yafc-CE/yafc-ce
```
