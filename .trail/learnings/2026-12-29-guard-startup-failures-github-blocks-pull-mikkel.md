---
title: "guard startup failures: GitHub blocks pull_request_target on public repos unless an Actions policy allows it"
author: Mikkel
date: 2026-12-29
branch: ci/guard-actions-policy-note
cost: { minutes: 1, tokens: 4789 }
id: l-91b0d172
scope: repo
status: active
touches:
  - ".github/workflows/guard.yml"
  - ".github/scripts/trail-guard.sh"
---

## Decided
- `.github/workflows/guard.yml` runs on `pull_request_target`, which GitHub blocks by default on public repositories since 2026-12-02 (trial blocks on 2026-11-09 and 2026-11-16, 16:00-18:00 UTC). Every `guard` run then ended as `startup_failure` with no jobs. Fixed with a repository Actions policy (Settings > Actions > Policies, REST `/repos/{owner}/{repo}/actions/policies`) that allows only `pull_request_target`, for only `.github/workflows/guard.yml`.
- The trigger is acceptable here because the workflow never checks out or runs PR code, and its token is read-only.

## Tried and ruled out
- `gh run rerun` on the failed runs: GitHub refuses ("This workflow run cannot be retried"). They need a new PR event.
- Switching to `pull_request`: the workflow would come from the PR, so a PR could edit its own guard.
- Blaming a GitHub outage because the failures came and went: the gap was the time between the trial blocks and enforcement.

## Watch out
- The reason shows only as an annotation on the run's web page. `gh run view` says "workflow file issue", and the check-runs API returns nothing.
- `gh pr checks` does not list a startup failure, so a PR looks fully green when guard never ran. `gh run list --workflow guard` shows it.
- The policy lives in repository settings, not in the tree. Renaming `guard.yml` or adding another trigger to it means updating the policy too.
