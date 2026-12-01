---
name: release
description: >-
  Release a new version of WireGuard Kill Switch: bump csproj version, create a v* tag, and push to trigger the GitHub Actions release workflow. Use when the user invokes /release or asks to cut, tag, or publish a release.
---

# Release WireGuard Kill Switch

Follow these steps in order. Pause and report to the user if any gate fails.

## 1. Preflight

1. Run `git status --porcelain`, `git branch --show-current`, and `git fetch origin --tags`.
2. Verify all three hold:
   - Working tree is clean.
   - Current branch is `main`.
   - `HEAD` is in sync with `origin/main` (or ask the user before proceeding with unpushed commits).

## 2. Determine version

1. Inspect existing tags (`git tag --list 'v*' --sort=-v:refname`), `<Version>` in `src/WireGuardKillSwitch/WireGuardKillSwitch.csproj`, and commits since the latest tag (`git log <last-tag>..HEAD --oneline`, or full log if no tags exist).
2. If the user supplied a version, normalize to `v<version>` and validate against `^v\d+\.\d+(\.\d+){0,2}(-[0-9A-Za-z.-]+)?$` (matching `.github/workflows/release.yml`).
3. If no version was supplied, propose the next semver tag based on the commit list and confirm it with the user.
4. Confirm the tag exists neither locally nor on `origin`.

## 3. Sync `.csproj` version and verify build

1. Set `<Version>` in `src/WireGuardKillSwitch/WireGuardKillSwitch.csproj` to `<version>` (without leading `v`) so local builds match the release title.
2. If `dotnet` (or WSL Windows `dotnet.exe` per `README.md`) is available, run a `Release` build and confirm exit code `0`. If unavailable in the current environment, report that build verification was skipped.
3. If `.csproj` changed, create a single commit: `release: v<version>`.

## 4. Tag and push

1. Present the summary to the user: target tag `v<version>`, commits included since the previous tag, whether a version-bump commit will be pushed, and build check status.
2. Obtain explicit user confirmation before pushing to `origin` (pushing `v*` immediately runs `.github/workflows/release.yml` and publishes a GitHub Release).
3. Create an annotated tag and push both `main` and the tag:
   ```bash
   git tag -a v<version> -m "Release v<version>"
   git push origin main v<version>
   ```

## 5. Report

Provide the pushed tag name and clickable links to monitor and view the release:
- Workflow runs: `https://github.com/<owner>/<repo>/actions/workflows/release.yml`
- Release page: `https://github.com/<owner>/<repo>/releases/tag/v<version>`

(Resolve `<owner>/<repo>` from `git remote get-url origin`.)
