---
trigger: model_decision
description: GitHub publishing, git push (OpenSSL backend & interactive GCM auth), DPB2Project privacy/PII/IP hygiene, and markdown link verification rules.
---

# GitHub Publishing & Privacy Protocol (`DPB2Project`)

Apply these rules whenever committing, pushing, auditing, or updating public documentation for `https://github.com/robynedge99-bot/DPB2Project`.

## 1. GitHub Auth, SSL Proxy & Push Workflow
- **Use OpenSSL Backend (Never Disable SSL Verification)**: Standard Schannel `git push` / `git ls-remote` fails in this environment with `schannel: SEC_E_UNTRUSTED_ROOT (0x80090325)`. Always use `git -c http.sslBackend=openssl ...` (never `http.sslVerify=false`).
- **No Interactive `git push` in Background Shells**: Git Credential Manager cannot open an interactive browser login from a background agent shell and will hang. Stage and commit locally, then present a `🛠️ MANUAL ACTION REQUIRED FROM YOU` block telling the user to run `git -c http.sslBackend=openssl push origin main` in their own PowerShell terminal.
- **Verify Live Remote State**: Confirm pushes via `https://api.github.com/repos/robynedge99-bot/DPB2Project/commits/main` (`Invoke-RestMethod`).
- **Public Commit Identity**: Keep local repo `user.name = "robynedge99-bot"` and `user.email = "robynedge99-bot@users.noreply.github.com"`.
- **Surgical Staging**: Check `git status -s` before committing so unrelated in-progress bot/skill edits are not accidentally swept into documentation or config commits.
- **Short Commit Titles (`<= 50` chars)**: Keep commit subject lines `<= 50` characters (e.g., `Add CurrencyExchange gold fees & Waystone thresholds`) so GitHub's file browser column never truncates them.
- **GitHub API, Traffic & Repo Discovery**: Read `[Environment]::GetEnvironmentVariable('GITHUB_DPB2_TOKEN', 'User')` (never echo or commit the token) to inspect `/traffic/views`, `/traffic/clones`, `/actions/runs`, and search GitHub for active PoE2 repos (`pushed:>YYYY-MM-DD`). Always check repository license before porting (`MIT`/`Apache-2.0` compatible; `GPL`/`AGPL` = clean-room ideas or external MCP only).
- **PowerShell 5.1 (.NET Framework 4.8) Gotchas**: `[System.IO.Path]::GetRelativePath` does not exist in PS 5.1—use `[System.Uri]::MakeRelativeUri`. Never pipe `foreach (...) { ... } | Sort-Object` directly; assign `$out = foreach (...)` first.

## 2. Privacy, Proprietary Binary & Third-Party Hygiene
- **Never Commit Proprietary or Personal Files**: Keep `DPB2_Live/`, `extracted/`, `inputs/`, `evidence/`, `reports/`, `Logs/`, `captures/`, `INVESTIGATION_LEDGER.md`, `TEST_READY.md`, `*.dll`, `*.exe`, `POESESSID`, and webhooks out of Git.
- **No Personal Paths**: Never commit `C:\Users\<username>\...` or `OneDrive\...` paths; use `WorkspacePathResolver` (C#), `$PSScriptRoot` (PowerShell), `%USERPROFILE%`, or `<WORKSPACE_ROOT>` (docs).
- **Third-Party Branding & Credits**: Do not include commercial/third-party plugin branding (`ExPlugins`, `PHILter2`, `Philtomation`, `Auto Merchant`) in public UI labels, docs, or comments; credit open-source and public data sources in `README.md`.
- **Markdown Link Integrity**: Ensure every link in `.md` files resolves relative to that file's directory (not repo-root-relative inside `.agents/` or `knowledgebase/`), and never link to gitignored directories (`evidence/`, `reports/`).
- **Paid / Member-Gated Third-Party Data (BYO-Membership)**: Never commit paid/member-gated datasets (e.g., private weight tables, member-only transcripts, or Discord logs) or account identifiers into tracked files. Load user-exported data from gitignored `evidence/` at runtime with safe public/uniform fallbacks, and document only how users can link their own membership.
