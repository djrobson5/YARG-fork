# Building and releasing Windows and macOS players from CI

This fork ships a GitHub Actions workflow that builds a Windows x64 and a macOS arm64 YARG
player and publishes both as one GitHub Release, so you can hand someone a `.zip` without
asking them to install Unity.

- Workflow: `.github/workflows/build-release.yml` (renamed from `build-windows.yml` on
  2026-10-17, when the macOS build was added). Jobs: `meta` resolves the version, `build`
  runs once per platform (a matrix, both on `ubuntu-latest` with game-ci; the macOS player
  comes from the editor image's macOS module), and `release` publishes both zips once both
  builds pass.
- Build entry points: `Assets/Editor/Build/CIBuild.cs` → `Editor.Build.CIBuild.BuildWindows`
  and `Editor.Build.CIBuild.BuildMac` (arm64 only: the libusb dylibs have no x86_64 slice).

Upstream YARG has no CI for these (only a stale macOS workflow pinned to Unity 2021), so
this is fork-only machinery.

---

## 1. One-time setup: Unity license secrets

GameCI needs a Unity license to run the editor in a container. Unity **no longer supports
manual activation of Personal licenses**, so the `.alf` / `activation.yml` route is dead
for us. Instead, export the license that Unity Hub already created on your machine.

### 1a. Get the `.ulf`

Activate Unity Hub normally on your Windows machine (sign in, pick the Personal license).
Unity writes the license to:

```
C:\ProgramData\Unity\Unity_lic.ulf
```

Confirm it exists:

```powershell
Get-Item C:\ProgramData\Unity\Unity_lic.ulf
```

### 1b. Set the three secrets

The whole file contents go into `UNITY_LICENSE` (it is XML; keep it verbatim, including
the trailing newline). GameCI parses the serial out of it and then activates against
Unity's servers using your account credentials.

PowerShell has no `<` input redirection (it errors with "The '<' operator is reserved for
future use"), so pipe the file in instead:

```powershell
Get-Content -Raw C:\ProgramData\Unity\Unity_lic.ulf |
  gh secret set UNITY_LICENSE --repo djrobson5/YARG-fork
gh secret set UNITY_EMAIL    --repo djrobson5/YARG-fork
gh secret set UNITY_PASSWORD --repo djrobson5/YARG-fork
```

The last two prompt for the value. Use the Unity account email and password that the
license belongs to.

> `UNITY_SERIAL` is only for Plus/Pro licenses. Do not set it for Personal.

Personal is an account-based seat now, not a count of per-machine activations: on
2026-10-17 the Windows and macOS jobs activated from the same `UNITY_LICENSE` in parallel
while the Mac editor was also licensed, with no errors. CI returns the license at the end
of each run. If activation ever fails with "too many activations" (a cancelled or killed run
can leak one), release it at <https://id.unity.com/en/subscriptions>.

### 1c. Repository settings you must check

`workflow_dispatch` only appears in the Actions UI / `gh workflow run` if the workflow
file exists **on the repository's default branch**. The fork's default branch is
`main` (renamed from `feature/section-fc` on 2026-10-17), where the workflow lives, so this is already satisfied. You can still
run the build against any ref with `--ref` (see below), and a dispatch that publishes tags
the commit it built. Pushing a matching tag works regardless of the default branch.

---

## 2. Running a build

**Release by dispatch on `main`, not by pushing a tag** (decided 2026-12-15). GitHub scopes a saved
cache to the ref that created it, and a run can only restore caches from its own ref or from the
default branch. A tag-triggered run therefore saves its `Library` cache under that tag, where no later
tag can read it: `.16` and `.17` were both tag pushes and both built cold (about 20 minutes per
platform), with game-ci warning "Library folder does not exist". A dispatch with `--ref main` saves
the cache under `main`, so every later dispatch on `main` restores it. The first release cut this way
is still cold. The dispatch tags the commit it built, so no tag is pushed by hand.

```
gh workflow run build-release.yml --repo djrobson5/YARG-fork --ref main -f version=v0.15.0-sectionfc.<n>
```

### By dispatch

```powershell
gh workflow run build-release.yml `
  --repo djrobson5/YARG-fork `
  --ref main `
  -f version=v0.15.0-sectionfc.1 `
  -f prerelease=true
```

Add `-f publish=false` to build both zips as run artifacts (kept 14 days) without creating a
release, e.g. to test a workflow change.

Watch it:

```powershell
gh run list --repo djrobson5/YARG-fork --workflow build-release.yml --limit 1
gh run watch --repo djrobson5/YARG-fork <run-id>
```

(`gh run watch` with no run id drops into an interactive picker.)

`version` is used as the release tag, in the release title, and in the asset filenames
(`YARG-SectionFC_<version>-Windows-x64.zip`, `YARG-SectionFC_<version>-macOS-arm64.zip`). It is also stamped into
`PlayerSettings.bundleVersion`. The first job rejects a version with spaces or slashes, and
one that publishes must end in `-sectionfc.<n>`, the form the in-game updater parses; a
`publish=false` test run may use anything else, e.g. `v0.15.0-sectionfc.11-test`.

### By tag

Pushing a tag matching `v*-sectionfc.*` triggers the same build automatically and always
publishes a pre-release:

```powershell
git tag v0.15.0-sectionfc.1
git push origin v0.15.0-sectionfc.1
```

Pick **one** of the two triggers per version. If you dispatch `v0.15.0-sectionfc.1` and then
push a tag of the same name, both runs target the same release;
`softprops/action-gh-release` updates rather than fails, so the second run just overwrites the
first one's asset. The `concurrency` group is keyed on the version string so the two runs
queue instead of racing, but you still pay for the build twice.

### How long it takes

- **Cold** (no `Library` cache — the first run, or after any change under `Assets/`,
  `Packages/` or `ProjectSettings/`): roughly **60–100 minutes**. Most of it is pulling
  the `unityci/editor:ubuntu-6000.3.5f2-windows-mono-3` image (~5.9 GB compressed, well over
  that unpacked) and importing every asset from scratch. Note that the standalone scripting
  backend is **Mono**, not IL2CPP: `ProjectSettings.asset` sets `scriptingBackend` only for
  Android, so Standalone falls through to the `Mono2x` default, and game-ci accordingly pulls
  the `windows-mono` image. There is no IL2CPP/C++ cross-compile step.
- **Warm** (cache hit): roughly **25–40 minutes**.

The job timeout is 120 minutes. The `Library` cache key hashes `Assets/**`, `Packages/**`
and `ProjectSettings/**`, so an exact hit is rare in active development; the
`restore-keys` fallback still saves most of the import time.

> Treat the cache as best-effort. GitHub gives a repository **10 GB total** of Actions cache
> and evicts least-recently-used entries; a Unity `Library/` for a project this size can
> approach or exceed that by itself, in which case the save is dropped and every run is
> effectively cold. If the logs show the cache never restoring, that is why — the build still
> works, it is just slow.

---

## 3. Installing the result

1. Download `YARG-SectionFC_<version>-Windows-x64.zip` from the release.
2. Unzip anywhere. `YARG.exe` and `YARG_Data/` are at the root of the archive; the workflow
   excludes Unity's `*_BurstDebugInformation_DoNotShip` and
   `*_BackUpThisFolder_ButDontShipItWithYourGame` sidecar folders.
3. Run `YARG.exe`.

**Not compatible with the YARC Launcher.** The launcher only manages installs it
downloaded itself; it will not see this build and cannot update it.

### Updating

`tools/update-yarg.ps1` updates an existing install in place from the fork's GitHub
Releases. Copy it next to `YARG.exe` (it defaults to its own folder as the install
directory) or point it at the install with `-InstallDir`.

```powershell
# What is installed, and what is the latest release? Touches nothing.
powershell -ExecutionPolicy Bypass -File .\update-yarg.ps1 -CheckOnly

# Update in place, then relaunch.
powershell -ExecutionPolicy Bypass -File .\update-yarg.ps1

# Show exactly what would happen without downloading or changing anything.
powershell -ExecutionPolicy Bypass -File .\update-yarg.ps1 -DryRun

# Point it at an install elsewhere, and do not relaunch afterwards.
powershell -ExecutionPolicy Bypass -File .\update-yarg.ps1 `
  -InstallDir "D:\Games\YARG-SectionFC" -NoLaunch
```

Other flags: `-Force` (reinstall even when already up to date; also offers to close a
running YARG instead of waiting for it), `-CurrentVersion <tag>` (override version
detection), `-Repo owner/name` (default `djrobson5/YARG-fork`).

What it does: lists `/repos/<repo>/releases` (not `/releases/latest` — these are
pre-releases), keeps tags containing `-sectionfc`, picks the highest **trailing integer**
(`sectionfc.10` sorts before `sectionfc.9` lexically), downloads
`YARG-SectionFC_<tag>-Windows-x64.zip` into `%LOCALAPPDATA%\YARG-fork-updates`, checks the
downloaded byte count against the asset's `size` (the release publishes no checksum),
extracts it and verifies `YARG.exe` + `YARG_Data\` are at the staging root, moves the old
install into a sibling `backup\<old-tag>` folder, copies the new build in, and restores the
backup if anything fails. The backup is left behind deliberately — delete it once the new
build has launched cleanly.

It refuses to run if the install directory is not writable (probed by creating and deleting
a file) and **never elevates**. If YARG is running from that directory it waits for it to
exit.

Version detection, in order: `-CurrentVersion`, then the `.yarg-update-tag` marker the
script writes after each successful update, then the `bundleVersion` string baked into
`YARG_Data\globalgamemanagers` (which is what `Application.version` returns, and is set to
the release tag by `CIBuild.ApplyVersionOverride`). Two plausible-looking sources are
**not** usable and were checked against `v0.15.0-sectionfc.1`: `YARG.exe`'s version resource
carries the Unity *editor* version (`6000.3.5f2 (3fa8bc678cb0)`), and `version.txt` holds a
git description rather than the tag — and ships inside `resources.assets`, not as a loose
file.

### Where its data lives

The CI build defines `YARG_NIGHTLY_BUILD`, so `PathHelper` puts persistent data under the
`nightly` subfolder:

```
%USERPROFILE%\AppData\LocalLow\YARC\YARG\nightly\
```

A stable/official install uses `...\YARC\YARG\release\` instead, and the editor uses
`...\dev\`. **This means the fork build does not share settings, scores or song cache
with an official YARG install** — they are fully independent. That is a safety feature
(the fork cannot corrupt your real profile), but it also means you have to re-add your
song folders the first time you run it.

If you want to point the build at a specific folder, YARG accepts a persistent-data-path
override on the command line (see `CommandLineArgs.PersistentDataPath`).

The build also shows the nightly dev watermark and reports the version string baked into
`Assets/Resources/version.txt`.

That file is gitignored, so a CI checkout does not have one.
`Assets/Editor/Build/BuildGitCommitVersion.cs` writes it from an `IPreprocessBuildWithReport`
callback, but that runs *inside* the build with a raw `File.WriteAllText` and no
`AssetDatabase` import, so on a clean checkout Unity would never register the new file as a
`TextAsset` and `GlobalVariables.LoadVersion` would fall back to the hardcoded `v0.15`.
`CIBuild.WriteVersionFile` therefore writes **and imports** it before the build starts.

The text comes from `GlobalVariables.LoadVersionFromGit`, which runs in the *editor*
assembly — where `YARG_NIGHTLY_BUILD` is not defined, because `extraScriptingDefines` only
applies to the player compile. So the string is `<branch> b<commit-count> (<short-sha>)`, not
the bare `b<commit-count> (<short-sha>)` a real nightly produces. Under `actions/checkout` the
working tree is detached, so `<branch>` reads `HEAD` — e.g. `HEAD b4213 (51d52d8)`. Cosmetic,
but do not expect it to match an official nightly's format.

---

## First release (2026-09-03)

The first successful release build was `v0.15.0-sectionfc.1`, run
[33797702460](https://github.com/djrobson5/YARG-fork/actions/runs/33797702460) — published at
<https://github.com/djrobson5/YARG-fork/releases/tag/v0.15.0-sectionfc.1>.

- **Timings**: Unity step ran 19:42–20:18 UTC (~36 minutes, cold), with the Addressables
  build taking 752 s of that; total job time was ~40 minutes.
- **Asset**: `YARG-SectionFC_v0.15.0-sectionfc.1-Windows-x64.zip`, 129,623,695 bytes.
- **Version string** baked into the build: `feature/section-fc b4046 (76dfa421)`.

Two earlier attempts failed before this one succeeded:

- Run 33794133823: the Unity account had no password (it was created via Google
  sign-in), so the builder's login retries locked the account for 10 minutes. Fixed by
  setting a password on the account and updating the `UNITY_PASSWORD` secret.
- Run 33795939882: `CS0246: SharpGameInput could not be found` in HIDrogen, fixed by
  vendoring — see [`CS0246: SharpGameInput could not be found` in
  HIDrogen](#cs0246-sharpgameinput-could-not-be-found-in-hidrogen) below.

---

## 4. Troubleshooting

### License failures

Symptom: the builder step logs `Licensing::Module` errors, `No valid license found`, or
exits during `activate.sh`.

- Re-export the `.ulf`. A stale secret (from a reinstalled Unity, or a re-activated Hub)
  silently stops matching.
- Check `UNITY_EMAIL` / `UNITY_PASSWORD` are the account that owns that license. If the
  account has 2FA, Unity's activation endpoint can reject the password login — in that
  case, generate an app-specific setup or switch the CI account to one without 2FA.
- "Too many activations": free a seat at <https://id.unity.com/en/subscriptions>.
- Do **not** run `activation.yml`. It requests a `.alf` for manual activation, which
  Unity's license portal now refuses for Personal licenses; it is kept only for
  Plus/Pro serials.
- Unity emails "account locked for 10 minutes due to failed password attempts" during
  the build → the `UNITY_PASSWORD` secret is wrong or the account has no password
  (Google sign-in accounts); cancel the run, fix the password, wait out the lock, and
  re-dispatch.

### NuGet deadlock / hundreds of missing-type errors

Symptom: thousands of `CS0246 The type or namespace name 'Melanchall' / 'Cysharp' /
'SQLite' could not be found`.

`Assets/Packages/` is gitignored, so the checkout has none of the NuGet DLLs. The
"[Setup] Restore NuGetForUnity packages" step must run **before** the Unity builder step
and must succeed. If it fails (network, or a `dotnet tool install` conflict because the
tool is already present), the Unity step will fail in a confusing way. Check that step's
log first, and confirm `nugetforunity restore "$GITHUB_WORKSPACE"` printed a package list.

### `CS0246: SharpGameInput could not be found` in HIDrogen

Symptom: the builder step dies during asset import (before `[CIBuild]` ever logs) with ~60
`CS0246` errors, all in
`Library/PackageCache/com.thenathannator.hidrogen@*/HIDrogen/Backends/GameInput/GameInputBackend.cs`
and `GameInputBackendDevice.cs` — `IGameInput`, `IGameInputDevice`, `GameInputDeviceInfo`,
`GameInputCallbackToken`, `LightIGameInputDevice`, `GameInputDeviceStatus` and friends. The
failing command is `Csc Library/Bee/artifacts/*.dag/HIDrogen.dll`.

This is a **Linux-editor-building-a-Windows-player** problem and it does not reproduce in the
Windows editor.

- `GameInputBackend.cs` / `GameInputBackendDevice.cs` are wrapped in `#if UNITY_STANDALONE_WIN`.
  Unity defines that symbol from the *active build target*, so it is on in the editor assemblies
  too whenever the project is switched to StandaloneWindows64 — including in the Linux container.
- The types come from the managed `HIDrogen/Plugins/SharpGameInput.v0.dll`, which the package's
  asmdef pulls in via `overrideReferences` + `precompiledReferences`. Upstream, that DLL's `.meta`
  has its **Editor** platform entry pinned to `OS: Windows`:

  ```yaml
  - first:
      Editor: Editor
    second:
      enabled: 1
      settings:
        CPU: x86_64
        OS: Windows
  ```

  So on a Linux editor the DLL is not referenced by the editor compile, while the sources that
  need it are still compiled. Windows editor: referenced, compiles, nobody notices.

HIDrogen has no define to turn the GameInput backend off (the README documents only
`HIDROGEN_VERBOSE_LOGGING` and `HIDROGEN_FORCE_REPORT_IDS`), and `CIBuild`'s
`extraScriptingDefines` would not help anyway — it applies to the *player* compile, and this
failure happens earlier, in the editor compile.

**Fix in this fork: HIDrogen is vendored as an embedded package.**

- `Packages/com.thenathannator.hidrogen/` is a verbatim copy of the openupm 0.5.3 package
  (`Library/PackageCache/com.thenathannator.hidrogen@fdda5cf073c6`), with exactly one edit:
  `HIDrogen/Plugins/SharpGameInput.v0.dll.meta`'s Editor entry is `OS: AnyOS` / `CPU: AnyCPU`
  instead of `OS: Windows` / `CPU: x86_64`.
- `.gitignore` ignores `Packages/com.thenathannator.hidrogen/` upstream (it is the "manual
  import" escape hatch for users who fight the package manager), so the fork adds a `!` negation
  right after it. Without that the vendored copy never reaches CI.
- `Packages/packages-lock.json` marks the package `"source": "embedded"`. The
  `Packages/manifest.json` entry is deliberately left at `0.5.3` — embedded packages take
  precedence over registry ones, so it is inert, but it keeps a working fallback if the folder is
  ever deleted.
- `.github/workflows/build-release.yml` has a `[Setup] Check vendored HIDrogen is present` step
  that fails in seconds if the folder or the `OS: AnyOS` line goes missing.

Loosening the *editor* import setting does not make the Linux editor try to P/Invoke into
GameInput: `HIDrogen/Initialization.cs` already refuses to start any backend unless the editor
host OS matches the build target
(`#if !UNITY_EDITOR || (UNITY_STANDALONE_WIN && UNITY_EDITOR_WIN) || ...`). The DLL is merely
loaded as managed metadata so the compile can resolve types. The shipped Windows player is
unaffected — the DLL is still enabled for `Standalone: Win64`, so **Xbox One / GameInput
controller support is fully preserved**.

Alternatives that were rejected:

- *Disable the GameInput backend for CI.* No supported define exists, the failure predates
  `extraScriptingDefines`, and it would cost raw Xbox One controller support in the shipped
  build — a real regression for a rhythm game.
- *Move the job to a Windows runner.* game-ci's Windows entrypoint
  (`dist/platforms/windows/activate.ps1`) only implements **serial** activation and floating
  license servers; there is no `UNITY_LICENSE` (`.ulf`) path like the Ubuntu one has. A Personal
  license has no serial, so `unity-builder` on `windows-2022` would fail with "no license
  activation strategy matched". Doing it anyway would mean installing Unity by hand on the runner
  and dropping the `.ulf` into `C:\ProgramData\Unity\` — a much larger, unsupported workflow, plus
  a multi-GB Windows image/editor install per run.
- *Patch the `.meta` in `Library/PackageCache/`.* Not persistent; the cache is regenerated from
  the registry tarball on every clean checkout.

Upstream YARC does not hit this: their CI builds each platform on that platform's own runner, so
they never cross-compile a Windows player from a Linux editor.

**When updating HIDrogen**, re-copy the new version over `Packages/com.thenathannator.hidrogen/`
and re-apply the one `.meta` edit — bumping the `manifest.json` version alone does nothing while
the embedded copy exists.

### `MissingScriptBuildValidator` aborts the build

Symptom: `BuildFailedException: Build aborted: Found N missing script(s) on '<object>' in
'<asset path>'`.

`Assets/Editor/Build/MissingScriptBuildValidator.cs` runs at `callbackOrder = -100` and
opens every enabled scene and every prefab. A missing script usually means either a
script was deleted/renamed without fixing its references, or an asset's `.meta` was not
committed. Reproduce locally by making a build from the Unity editor (`File > Make
Nightly Build`) — the same validator runs there. It is not a CI-only failure.

### Addressables

Symptom: the game launches but menus, venues or characters are missing/pink, or the log
shows `Unable to load asset ... from the Addressables system`.

`AddressableAssetSettings.asset` has `m_BuildAddressablesWithPlayerBuild: 0`, which means
"use the per-machine editor preference" — and that preference does not exist on a CI
runner. `CIBuild.BuildWindows` therefore calls
`AddressableAssetSettings.BuildPlayerContent(out var result)` explicitly before
`BuildPipeline.BuildPlayer`, and throws if `result.Error` is non-empty. If content is
still missing, check the `[CIBuild] Building Addressables player content...` log line and
the group settings; note that `Assets/StreamingAssets/aa*` is gitignored, so the CI build
is always generating this from scratch.

### Disk space

Symptom: `No space left on device` mid-build.

The `jlumbroso/free-disk-space` step reclaims ~25 GB. If the build outgrows even that,
drop `docker-images: true` (harmless — the Unity image is pulled fresh anyway) or move
the job to a larger runner.

### Ownership / permission errors after the build

The builder runs with `runAsHostUser: true` so build output and `Library/` are owned by
the runner user. If you remove that input, the zip and cache-save steps will need `sudo
chown -R $(id -u):$(id -g) build Library` first.

---

## 5. Building locally without the GUI

The same entry point works from a local batchmode Unity, which is handy for reproducing a
CI failure. **Close the Unity editor first** (it holds a project lock).

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.5f2\Editor\Unity.exe" `
  -batchmode -nographics -quit `
  -projectPath "C:\Users\djrob\.gemini\antigravity\scratch\YARG-fork" `
  -buildTarget Win64 `
  -executeMethod Editor.Build.CIBuild.BuildWindows `
  -buildPath "C:\temp\yarg-build" `
  -logFile "C:\temp\yarg-build.log"
```

`-buildTarget Win64` is not optional. Addressables resolves its `[BuildTarget]` profile
variable from `EditorUserBuildSettings.activeBuildTarget`, *not* from the `BuildPlayerOptions`
handed to `BuildPipeline`, so building with the editor switched to another platform would
quietly emit the catalog under the wrong `StreamingAssets/aa/<platform>` folder.
`CIBuild.BuildWindows` refuses to run in that case rather than ship a contentless player.
(game-ci's `unity-builder` always passes `-buildTarget StandaloneWindows64`, so CI is fine.)

`CIBuild` reads, in order of preference: `-customBuildPath` (a full path to the `.exe`,
which is what game-ci passes), then `-buildPath` (a directory), defaulting to
`build/StandaloneWindows64`. The executable name comes from `-customBuildName`
(default `YARG`). `-version` / `-buildVersion` optionally override
`PlayerSettings.bundleVersion`.
