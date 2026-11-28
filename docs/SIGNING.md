# Code signing (free, via SignPath Foundation)

Icy PC Temps' release `.exe`s are currently **unsigned**, so Windows SmartScreen
warns people on first download. The [**SignPath Foundation**](https://signpath.org/)
provides **free Authenticode code signing for open-source projects**, which removes
that warning. This repo is already wired up for it — the
[`Release`](../.github/workflows/release.yml) workflow builds the exes and, when SignPath
is configured, signs them before publishing the release. (Checksums are always generated,
signed or not.)

> ⚠️ The steps below require a SignPath account and your identity, and agreeing to
> SignPath's terms. **Only the project owner can do them** — they can't be automated.
> They take ~10 minutes, once.

---

## 1. Apply to the SignPath Foundation OSS program
- Go to <https://signpath.org/> → apply for free code signing for an open-source project.
- Eligibility basics: an **OSI-approved license** (this repo is **MIT** ✓), a **public repo** ✓,
  and their review. Approval gives you a SignPath.io **organization** with a certificate.

## 2. Configure the project in SignPath.io
Inside your SignPath organization:
1. **Project** — create one (note its *slug*, e.g. `icy-pc-temps`).
2. **Trusted Build System** — add **GitHub Actions** and link this repository
   (SignPath verifies that artifacts really came from this repo's workflow).
3. **Artifact configuration** — describe the files to sign (the two `.exe`s).
4. **Signing policy** — create one (note its *slug*, e.g. `release-signing`) bound to the certificate.
5. **CI user + API token** — create a CI user and generate an **API token**.

## 3. Add GitHub repository secrets & variables
Repo → **Settings → Secrets and variables → Actions**:

| Kind | Name | Value |
|---|---|---|
| Secret | `SIGNPATH_API_TOKEN` | the CI user's API token |
| Variable | `SIGNPATH_ORGANIZATION_ID` | your organization id (GUID) |
| Variable | `SIGNPATH_PROJECT_SLUG` | e.g. `icy-pc-temps` |
| Variable | `SIGNPATH_POLICY_SLUG` | e.g. `release-signing` |

## 4. Cut a signed release
Repo → **Actions → Release → Run workflow** → enter the tag (e.g. `v1.3.1`).
The workflow builds the exes, submits them to SignPath, waits for the signed
artifacts, and publishes the release with the **signed** binaries.

Verify afterward on Windows:
```powershell
(Get-AuthenticodeSignature ictmp-gui.exe).Status   # should be: Valid
```

---

### Notes
- Signing is **optional**: the step runs only when the SignPath variables are set. Without
  them, releases are still built, checksummed, and published — just unsigned. The workflow is
  manual (`workflow_dispatch`) only, so it never blocks normal CI.
- SignPath's GitHub Action inputs can change between versions. If the step errors,
  check the current docs at
  <https://github.com/SignPath/github-action-submit-signing-request> and adjust
  [`release.yml`](../.github/workflows/release.yml).
- Alternatives if SignPath OSS isn't a fit: **Azure Trusted Signing** (~$10/mo,
  identity-verified) or a paid **OV/EV code-signing certificate**.
