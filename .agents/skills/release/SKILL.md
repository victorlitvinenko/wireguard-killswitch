---
name: release
description: >-
  Release a new version of WireGuard Kill Switch: draft English release notes in docs/release-notes/<version>.md, bump .csproj version, tag v*, and push to publish on GitHub Releases. Use when the user invokes /release or asks to cut, tag, or publish a release.
---

# Release WireGuard Kill Switch

Follow these steps in order. Pause and report to the user if any gate fails. Communicate with the user in Russian; write `docs/release-notes/<version>.md` in English.

## 1. Preflight

1. Run `git status --porcelain`, `git branch --show-current`, and `git fetch origin --tags`.
2. Verify all three hold before proceeding:
   - Working tree is clean.
   - Current branch is `main`.
   - `HEAD` is in sync with `origin/main` (ask the user before proceeding with unpushed commits).

## 2. Determine version and collect changes

1. Inspect existing tags (`git tag --list 'v*' --sort=-v:refname`) and `<Version>` in `src/WireGuardKillSwitch/WireGuardKillSwitch.csproj`.
2. Let `<last-tag>` be the latest `v*` tag. Collect changes in `<last-tag>..HEAD` (or full history if no tag exists):
   - `git log <last-tag>..HEAD --no-merges --format='%h %s%n%b'`
   - `git diff <last-tag>..HEAD --stat`
   - Read the actual diffs whenever a commit subject is too narrow or technical to tell what a user sees.
3. If the user supplied a version, normalize to `v<version>` and validate against `^v\d+\.\d+(\.\d+){0,2}(-[0-9A-Za-z.-]+)?$` (matching `.github/workflows/release.yml`). Otherwise propose the next semver version based on the collected changes and confirm with the user.
4. Confirm `v<version>` exists neither locally nor on `origin`.

## 3. Write release notes (`docs/release-notes/<version>.md`)

1. If `docs/release-notes/<version>.md` already exists, ask before overwriting it.
2. Audit the diffs for user-visible impact:
   - **Include:** `feat:` and `fix:` commits, plus any commit with a visible effect (a changed default, clearer wording, smoother UI behavior, standalone script flags or output).
   - **Leave out:** internal-only commits (`docs:`, `test:`, `ci:`, `chore:`, pure `refactor:`, build/workflow/skill changes without a visible effect), unfinished work, and fixes for bugs introduced and fixed within `<last-tag>..HEAD`.
   - **Consolidate:** merge multiple commits about one change into a single bullet; drop any change undone by a later commit in the same range.
   - **Check for "Important when updating":** inspect changes to `scripts/WireGuardKillSwitch.ps1` (backup schema `BackupV1`, firewall rule changes, `hosts` pinning, or CLI flags affecting users upgrading while protection is already enabled), `src/WireGuardKillSwitch/WireGuardInfo.cs` (saved registry preferences), and `.csproj` / `UpdateChecker.cs` (changed requirements or defaults).
3. Write `docs/release-notes/<version>.md` (creating the directory if needed) in English using only these sections, in this order:

```markdown
## Important when updating

- ...

## New

- ...

## Improvements

- ...

## Fixes

- ...
```

Rules for the notes file:
- Omit any empty section; include `## Important when updating` only when existing users need to know something before or after updating.
- Omit any top-level title or version heading (GitHub displays the release title).
- Write one concise bullet per change in present tense from the user's point of view — what they can do now or what no longer goes wrong, grounded strictly in actual changes in `<last-tag>..HEAD`.
- Keep entries free of commit hashes, issue/PR numbers, file or symbol names, and internal implementation details; refer to UI controls and options in clear, natural English.
- Keep each section concise (roughly 8 bullets max; group minor items). Put uncertain user visibility in the report as a question rather than guessing in the file.

## 4. Sync `.csproj` version and verify build

1. Set `<Version>` in `src/WireGuardKillSwitch/WireGuardKillSwitch.csproj` to `<version>` (without leading `v`).
2. Run a `Release` build via `dotnet` (or WSL Windows `dotnet.exe` per `README.md`) and confirm exit code `0`. If unavailable in the current environment, report that build verification was skipped.

## 5. Review, commit, tag, and push

1. Report to the user in Russian:
   - Range (`<last-tag>..HEAD`, commit count), target tag `v<version>`, build check status, and link to `docs/release-notes/<version>.md`.
   - The full drafted release notes so the user can review or adjust wording.
   - Non-obvious exclusions with brief reasons (skip routine `docs:`/`ci:`/`chore:` items) and any open questions.
2. Wait for explicit user confirmation before committing, tagging, and pushing (pushing `v*` immediately runs `.github/workflows/release.yml` and publishes a GitHub Release using `docs/release-notes/<version>.md`). If the user requests wording edits, update the file and confirm again.
3. Commit the version bump and release notes together, create an annotated tag, and push both `main` and the tag:
   ```bash
   git add src/WireGuardKillSwitch/WireGuardKillSwitch.csproj docs/release-notes/<version>.md
   git commit -m "release: v<version>"
   git tag -a v<version> -m "Release v<version>"
   git push origin main v<version>
   ```

## 6. Report

Provide the pushed tag name and clickable links resolved from `git remote get-url origin`:
- Workflow runs: `https://github.com/<owner>/<repo>/actions/workflows/release.yml`
- Release page: `https://github.com/<owner>/<repo>/releases/tag/v<version>`
