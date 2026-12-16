# Open Items

Running list of known issues and possible follow-ups for the fork. Last updated 2026-11-22. Remove items when done; note the commit.

Feature research lives in `docs/roadmap.md`; the state of each feature is in
`docs/section-fc-handoff.md` → "Roadmap work, 2026-09-03". Rewind to section is in
`docs/section-fc-handoff.md` → "Rewind to section, 2026-09-10/11", with the locked design in
`docs/rewind-design.md`.

## Branch state and next steps

`feature/section-fc` was renamed to `main` (the default branch) on 2026-10-17, when the Section FC work was declared done; new work goes on `feature/<name>` branches off `main`. It is pushed through `20852984`, which is tagged `v0.15.0-sectionfc.15` (2026-11-22), with a Windows x64 zip and a macOS arm64 zip (release run 45083360070, 34 minutes). `.15` brings the 2026-11-22 upstream merge (the Profiles Rework, below). `.14` (`e72fe250`, run 42316399576) brought the 2026-11-06 merge. The release before that, `v0.15.0-sectionfc.13` (`ea19f534`, run 40614755615), merged `feature/mac-updater` (in-game download and install on macOS) and `feature/single-whammy`, which brings `feature/sp-whammy` with it (the "Star Power Path Assumes Whammy" toggle, the path's `NoStarPowerOverlap` gate, and the Single Whammy setting); single whammy, the whammy path toggle and the 2026-10-27 merge were verified in-game on `.13`. Next steps in order:
(1) check the Windows in-game update path on the first Windows update since `.13`, (2) periodic
merge of upstream `dev`, (3) optional updater slice 5. Both upstream merges below were verified
in-game on `.15` by the user on 2026-11-22 ("playtest checks out"; platform not recorded).

**Tremolo lane detection (2026-12-15, released in `.18`, NOT yet seen on the highway or played
in-game).** Lanes are charted (MIDI note 126), never detected, so pre-Rock Band 3
charts such as Creep and Jimmy Eat World's "23" have none. Settings > Gameplay > Detect Tremolo
Lanes (Off / Standard / Long Runs Only, default Off) marks them on the player's own copy of a
five-fret guitar or bass track in `FiveFretGuitarPlayer.GetNotes`, by setting the same note flags
the loader sets (`Assets/Script/Gameplay/TremoloLanes/`). Six-fret is not covered. The rule: 12 or
more evenly spaced notes, 40 to 125 ms apart, 80% of them in same-fret stretches of two or more,
stretches averaging 4 (Standard) or 8 (Long Runs Only); each stretch becomes its own lane. Tracks
with any charted lane are skipped, and so are players whose engine preset has lanes off.
- **Survey behind the numbers.** 602 charted tremolo lanes in 58 of 1,612 songs (GHRB3Main360,
  Rock Band Blitz, RB4 DLC and the `A`, `J`, `M` library folders): spacing 50 to 143 ms, middle 80%
  64 to 117 ms. A prototype of the rule found 93% of charted lane notes, and 81% of what it
  detected was inside a charted lane. That prototype lacked the hammer-on, tap and sustain checks
  the shipped rule has, so the figures are approximate. On Rock Band 1 and 2 (146 songs, no
  markers) it touched 34 to 38 songs.
- **Checked on the real charts through YARG's loader:** Creep guitar 25 lanes covering 489 of 881
  notes; "23" guitar 24 lanes covering 384 of 1,499; Highway Star guitar none (its solo is a
  two-note riff), Highway Star bass 11 lanes at Standard.
- **Engine comparison (tests).** On the "23" passage with its forced-strum fret changes, the
  engine with detected lanes was never worse than without, across early, late and off-pace
  play: e.g. strumming every 150 ms, 113/128 plain against 128/128 with lanes; strumming too fast,
  14 overstrums against 0. Bots get detected lanes too.
- **Cost.** A detected lane forgives uneven strumming, so full combos and Section FCs get easier
  on those songs and share leaderboard rows with runs made without it. The maximum score is
  unchanged. Stock YARG re-simulating such a replay disagrees wherever a note was auto-hit.
- **Replays.** The setting rides in the replay's `LaneAutohitWindow` as a few nanoseconds
  (`TremoloLaneParameters`), so a replay plays back with the lanes it was recorded with; the
  engine itself runs on the plain value.
- **Limits.** The engine never auto-hits the first note of a lane, so every fret change must
  still be hit on time, and a two-note lane only forgives its second note. Trills are not
  detected. Practice sections, mid-song difficulty changes and rewind into a detected lane rely on
  the stock handling for charted lanes and were not tried.

**Library pill under the stars (2026-12-15, released in `.18`, NOT yet seen in-game).** Upstream #1812 put the percent pill in a fixed-width column (130/150),
so the pill's section fraction ran under the star row in `.16` and `.17`. `SongView` now sizes the
column from `InstrumentDifficultyView.Width`. Measured in a headless editor on the row prefab: the
pill ends at the column's edge and the stars don't move; the pill's left edge moves instead, so
pills with and without a fraction start at different x. Not checked by eye.

**Strum rebound filter (2026-12-15, released in `.17`).** The InfinaKore's
strum bar swings back past centre on a hard strum and reports the opposite direction 20 to 70 ms
later, either as a straight flip or after one 10 ms report of rest, so hard strums counted twice. The
game's debounce is per binding and cannot catch it, and the guitar has no reachable sensitivity or
calibration setting (the manual's calibration combination only changes mode on this firmware).
`Gameplay/StrumRebound/StrumReboundFilter.cs`, hooked into `FiveFretGuitarPlayer.InterceptInput`,
drops such a strum and its release before the engine and the replay see it. Setting: Gameplay >
"Strum Rebound Filter" in ms, 0 (off) by default; 90 on this guitar. Played in the editor: 28 of 28
rebounds dropped, and all 304 alternate strokes of a tremolo kept, the fastest 80 ms apart. The margin
is narrow: rebounds after one report of rest came within 60 ms, real strokes of that shape from 80 ms,
and the cut is a fixed 70 ms. **Not covered: menus**, where a rebound still moves the cursor back; and
the installed release build has the strum debounce set to max, which should go back to 5 once this
ships.

**Upstream merge 2026-12-15, released in `.16`, NOT yet played in-game** (merged to `main` from `feature/upstream-2026-12-15`, with the InfinaKore guitar support) (upstream `dev` at
`0dd3f350`, YARG.Core `0ddc6667`; merge commit `8c3a427d`). Brings the Overshell (#1792), custom
characters and instruments, Party Vocals multi-mic (#1756), a v5 `bindings.json`, the `SettingsFile`
and `BackgroundVideoController` extractions, and a `PopupMenu` base class. Thirteen conflicts, listed
in the merge commit. Gates green: Unity batchmode compile, dotnet glob check with macOS and Windows
defines, 272 prefabs with no missing scripts, the auto-merged `Instrument Difficulty` and score card
prefabs with no null references, the pill prefab's eight colours against the eight presets, both CRKD
layouts resolving to `Gamepad`, ScoreSyncTests 130/130. **Sustain scoring is fixed locally and the Star Power model reworked (2026-12-15, SpPathTests
150/150).** The new YARG.Core pays sustains in pieces: `RebaseSustains` pays each held sustain's piece
since the last cut (ceil per piece) on every note hit, after the new multiplier is set, and at both
edges of a Star Power window, before `IsStarPowerActive` flips; a sustain cut by a hit note is paid
(#506); the half-bar activation time is predicted from the simulated meter (#507). It also has a bug:
the burst pays through to `TickEnd` without advancing `BaseTick`, so a note hit between a sustain's
burst and its end pays the last piece twice (the stock engine scores 31,082 on the synthetic chart with
Star Power off, against 30,731 without the second payment). **Local fix, to be dropped when upstream
fixes it:** `Assets/Script/Gameplay/SustainFix/` holds subclasses of the four sustain engines whose
`RebaseSustains` skips sustains that have finished scoring; the four players and the single-whammy
engines use them, and YARG.Core is untouched. The tripwire is
`StockEngine_PaysFinishedSustainsTwice_AndTheFixDoesNot`, which fails once the stock engine stops
over-paying. **Cost: replays with a guitar, bass or keys player are not verified.** YARG.Core's
`ReplayAnalyzer` re-simulates on the stock engines and scores the same inputs higher, so the score
screen and the History menu skip verification for those replays and show the stats recorded during
play, the same exemption single whammy has (`SustainFix.AppliesTo`); drums-only and vocals-only
replays are still verified. With bots and "save scores with bots", the human-only band score comes
from that stock re-simulation and is slightly high. `ScoreModel` now walks each sustain through the
passes that pay it and `SpScoreModel` adds `ScoreModel.SustainWindowAdjustment` for the sustains a
window's edges cut (`docs/sp-path-design.md` §1.4, 2026-12-15 note); every pinned score was
re-recorded. Not played in-game. **No downgrade path once it runs:** loading
writes the v5 `bindings.json` back, which `main` and `.15` cannot read; pre-merge copies of both data
folders are at `profiles.pre-upstream-2026-12-15.bak` and `settings.pre-upstream-2026-12-15.bak.json`
under `dev` and `nightly`.

**Upstream merge 2026-11-22, released in `.15`, verified in-game 2026-11-22** (merged to `main` from `feature/upstream-2026-11-22`) (upstream
`dev` at `e6e28a76`, whose #1778 is the only commit dated after nightly b4380 was published; YARG.Core `1541466f`, "The Profile Rework
(#456)"). 220 upstream commits, almost all the Profiles Rework: controller configs become
profiles plus reusable binding sets, with a new bindings menu and migration of v0-v3
`bindings.json`. Also career-menu fixes, the 5000% pitch-shift DSP (#1773), drum velocity fixes
and a `testing` build type. Two conflicts: a `BasePlayer` using, and the fork's macOS CRKD
defaults, whose file (`BindingCollection.Defaults.cs`) upstream deleted. The CRKD hook moved to
`PlayerDeviceInfo.GetBindingSetForController`, where `CrkdBluetoothGuitar`/`CrkdUsbGuitar` now
default to `DefaultCrkdMode1Menu` / `DefaultCrkdMode1Gameplay` (macOS only). Headless gates
green: Unity batchmode compile, dotnet glob check with both macOS and Windows defines, 250
prefabs with no missing scripts, SpPathTests 149/149. Also checked headlessly: both CRKD
layouts resolve to `ControllerFamily.Gamepad`, and upstream's migration run on copies of the
real `dev` and `nightly` `bindings.json` turns the saved CRKD bindings into Gamepad-family sets
(Green `buttonSouth` and so on) set as the profile's Five-Fret and Menu preferences. Rewind's
lead-in drop still sees InputSystem event time: button inputs keep `InputManager`'s clamped
event time through the new aggregator, and bindings still update in EarlyUpdate. Pre-migration
copies of both profile folders are kept as `*.pre-profiles-rework.bak`. **No downgrade path:**
`main` and `.14` throw on the v4 `bindings.json` this writes ("Unhandled bindings version") and
come up with no bindings, so going back means restoring the `.bak` files. The same applies to the
Windows machine's shared `nightly` folder once anything with the rework (this branch, or official
nightly b4380+) has run there. CRKD guitar verified working in the GUI editor by the user 2026-11-22
(connection type not recorded). Checked in-game on `.15` (user, 2026-11-22): rewind with an early strum at the marker, single
whammy, and the new bindings menu.

**Upstream merge 2026-11-06, released in `.14`, verified in-game on `.15` 2026-11-22** (upstream `dev` at `3e229311`,
nightly b4161; YARG.Core `2f3900cf`; merged to `main` from `feature/upstream-2026-11-06`). Brings
upstream's `Setlist` owner (#1758, replaces `PersistentState.PlayingAShow`/`ShowSongs`/`ShowIndex`),
notification history, editable vocal colors, the solo/unison box fix (#1760), opt-in native audio
rebuilds and a VLC plugin update. Five conflicts: four adjacent additions, and `StartSetlist`, where
upstream's `Setlist.TryStart` replaces the fork's empty-setlist guard. Follow-up commit `c826466a`
clears #1760's `_soloHiddenForUnison` latch on practice and rewind resets. Headless gates green
(Unity compile, dotnet check, 241 prefabs with no missing scripts, SpPathTests 149/149). Also
checked headlessly through editor `eval`: `Setlist` start/advance/end against 113 real cache
entries, including deleted-song hashes (skipped, and a fully deleted setlist refuses to start) and
the delete prune through `ShowPlaylist` (which is now `Setlist.Playlist`); and the Toast History
tab's wiring (entry prefab refs, `History` tab icon, strings, `ToastManager` refs in
`PersistentScene`). Checked in-game on `.15` (user, 2026-11-22): start a setlist from the menu, rewind to a section that
precedes a unison under a solo on a multi-player chart, and look at the Toast History tab's layout.

## Parked

- **Feature 1, score import.** The user's other machine runs the official nightly, and the fork's
  CI build defines `YARG_NIGHTLY_BUILD`, so it reads the same
  `%USERPROFILE%\AppData\LocalLow\YARC\YARG\nightly` folder; installing the fork there picks up
  scores and profiles automatically, so no import is needed. Confirmed by the user 2026-10-27: the
  fork installed on that machine shows its existing scores. `tools/import-scores.ps1` stays for
  the stable-install (release folder) case.

## Unfinished features

- **Feature 4, updater — slices 1-4 done and user-verified on packaged builds 2026-09-04; slice 5
  optional.** Slice 4 (apply) landed on 2026-09-04: `Assets/Script/Song/UpdateInstaller.cs` plus an
  Install and Restart button on the Update Ready dialog. Slice 5 is the optional automatic check
  behind a toggle plus a "latest build" line by the version watermark.

## Needs verification

- **Windows in-game update after the macOS updater change (`feature/mac-updater`).** The Windows
  path's code was only refactored (`TryReadAsset`, `CanWriteTo`) and two strings reworded
  (Installing, NoAsset); it compiles with the Windows defines but has not been run. Check it on
  the first Windows update to a release that contains it.
- **`tools/update-yarg.ps1`'s own copy-over-and-relaunch step is still untested against a real
  install**, if that remains true per `docs/updater-design.md`. The in-game helper path is verified
  (see "Done, lightly verified" below).
- **Feature 2, delete songs — risk 1 stays open by nature.** If `SongCacheDirty` fails to persist,
  a deleted song can come back unplayable after a quick scan on the next launch. Only a
  delete-then-restart test exercises it; the UI cannot show it.

## Done, lightly verified

- **Single whammy, the Star Power path whammy toggle, and the 2026-10-27 upstream merge
  (upstream `dev` at `696e149f`, YARG.Core `9dafd346`) — verified in-game 2026-10-27** by the
  user on the `v0.15.0-sectionfc.13` release ("everything works well on the new release").
  Designs and headless results: `docs/sp-path-design.md` → "Whammy" and "Single whammy".
- **macOS in-game updater — verified end to end 2026-10-27** on a local packaged build updating
  itself to `v0.15.0-sectionfc.12` (`docs/updater-design.md` → "macOS"). It ships in the first
  release cut after `feature/mac-updater` merges; Mac installs older than that have to be updated
  to it by hand once.
- **Upstream merge 2026-10-17 (upstream `dev` at `d3a03bea`, YARG.Core `7da84a1a`) — verified in-game
  by the user on a local macOS build.** New settings UI, Career mode, the new time stretch. A song
  played normally, the pause menu still offers Rewind to Section, and the settings rows checked out
  once the Score Sync folder row was widened: upstream's layout gives the label 55% of a row, which
  truncated the path, so `ScoreSyncFolderSetting.prefab` overrides the split to 25/75. Not yet
  checked on Windows.
- **Upstream merge 2026-10-06 (upstream `dev` at `f91ba737`, YARG.Core `6d4161d5`) — verified in-game
  by the user on the Windows build after the merge.** Free Harmonies earning no section credit and
  rewinding cleanly, missed phrases versus missed percussion on vocals and harmonies, score card
  avatars beside the section row and pills, the score sync import toast and menu input after
  loading, and Delete Song as the last context-menu entry all checked out.
- **Feature 4, updater — verified end to end on packaged builds, 2026-09-04.** Slices 1-4 done and
  user-verified: `v0.15.0-sectionfc.2` found and staged the latest release; `v0.15.0-sectionfc.3`
  was installed by hand, then Install and Restart updated it to `v0.15.0-sectionfc.4`. Releases
  `.2`/`.3`/`.4` came from CI runs 33913612079, 33915794938 and 33917288074; `.3` and `.4` were
  built from commit `6bf7e105`. Slice 5 remains optional and unimplemented.
- **Feature 3, SP path — verified by the user in the editor on 2026-09-04.** The green activation
  notes, the highway band, the countdown chip, and the four Graphics → HUD settings (colour picker,
  chip lead-in, chip hold, fret glow toggle) all work. Unison bonuses are modelled by the optimizer;
  harness stays green (49 tests, `dotnet test tools/SpPathTests/SpPathTests.csproj`). Remaining
  unverified: a second human player, drums/vocals, practice mode and replay exclusions have not been
  re-checked since the redesign (they are gated in code, not visuals).

## Not a bug

- **Three caught `NullReferenceException`s at settings load** (`SettingContainer` setters →
  `RefreshSongs` → `RequestContainerRefresh` → `GetSongLengthSort`) are stock upstream behaviour,
  confirmed by blame. Caught and harmless; ignore them in editor logs.

## Policy

- **The fork never modifies the `YARG.Core` submodule.** Anything that would belong there is worked
  around from the main repo instead (e.g. the `PreviewContext.Loop` mixer leak, disposed from
  `StopPreviewAsync`).

## Known low-severity issues (Section FC)

- Hidden strip still registered with the HUD editor: with `ShowSectionStrip` off, the strip's empty root GameObject stays in `DraggableHudManager`'s element list, so HUD edit mode can select an invisible outline above the track. Fix needs an unregister call whose timing against the manager's `Start()` must be verified in the editor.
- Pause-menu toggles apply on the next song only. Turning `TrackSectionCompletion` off mid-song leaves the live strip drawing though no credit is recorded at song end.
- `TrackSectionCompletionCallback` calls `MusicLibraryMenu.SetReload(Partial)` unconditionally, which can downgrade a pending Full reload if flipped right after a rescan. Same behavior as upstream's `AllowDuplicateSongs`.

## Known low-severity issues (Rewind to section)

Accepted for v1. Detail and the issue each came from are in `docs/section-fc-handoff.md` →
"Rewind to section, 2026-09-10/11" → "Known carry-overs".

- **Pause inside the lead-in resets a straddling unison phrase's count** (#16). Resume runs
  `RestartLeadIn` → `SetSongTime` → `UnisonDisplay.ResetState`, which zeroes the restored notes-hit
  count of a unison phrase straddling the marker. The rewind itself is exact.
- **Vocals: a note straddling the landing does not return until the next element** (#17); there is
  no vocals equivalent of the highway's held-note respawn.
- **The 1 s unpause rewind bypasses `GameManager.SetSongTime`** (#17), so the light and stage
  cursors stay ahead by up to 1 s after an ordinary unpause. Pre-existing upstream behaviour,
  surfaced by slice 6, deliberately left alone.
- **Fixed 2026-09-11: the section's first note was unhittable when it sat close after the marker.**
  The lead-in dropped inputs on the `IsLeadInActive` flag, so a legitimate early strum (front end
  plus strum leniency, ~0.12 s on the default 5-fret preset) landing before the marker was
  discarded, as was everything on the frame the marker was crossed on (EarlyUpdate bindings run
  before `UpdateRewindLeadIn`). The drop is now on the timestamp:
  `GameManager.ShouldDropLeadInInput` converts the raw input time with the same `GetInputTime` the
  live path uses and drops only what is earlier than `marker - BasePlayer.LeadInInputGrace`;
  anything inside the grace is queued to the frozen engine, which clamps it forward to the marker.
  The grace is per player - `|HitWindow.GetFrontEnd(MaxWindow)|`, plus `StrumLeniency` on guitar,
  plus 0.02 s of slack, capped at 0.25 s (`InfiniteFrontEnd` takes the cap). Queued grace inputs
  update `RewoundEngineInputState` and leave `LeadInInputs`, so `SendLeadInInputsAtMarker` does not
  resend them; strum/SP are still never resent at the marker.
  A Star Power press inside the grace window is still dropped (`BasePlayer.IsStarPowerAction`), so a
  tap on the countdown cannot deploy at the marker. A pause taken inside the lead-in used to leave
  already-queued grace inputs in the frozen engine's queue, where they would fire at the restarted
  window's marker; `RestartLeadIn` now drops them from the replay log and re-runs the rewind
  (fresh engines, empty input queues, re-simulated truncated log) whenever any player queued one.
  Inputs during the pause itself are excluded outright.
  **Remaining uncertainty, the marker seam:** a grace input can re-hit a note straddling the marker
  (one already judged by the re-simulation but still inside its back end). Accepted - the player
  owns notes still inside their back end - but it is the case to watch if a rewind ever reads as a
  free hit.

- **The marker seam** (#15). A note before the marker whose hit input fell after it loses that input
  to the truncation, so it is missed on the re-sim and drops the previous block. Correct by design
  (the strip follows the surviving timeline and agrees with `Note.WasHit` and the saved replay), but
  it can read as a lost section.
- **`CUSTOM ENGINE PRESET` plus two pills clips** (#18) in the score card's 430-wide Engine Settings
  strip. The three-pill normal case measures 424 px and fits; the custom-preset case is 477 px and
  each pill's `Mask` clips its own text. Shrinking the font on every card was judged the worse trade.
- **Pre-existing vocals practice-mode stalls** (#17), left alone: `ScrollingPhraseNoteTracker.Reset`
  and `VocalPercussionTrack.Initialize` omit the empty-first-phrase skip, and
  `ResetPracticeSection` does not return `_phraseLinePool`.
- **`BaseEngine.Reset()` is incomplete**, filed as fork issue
  [#10](https://github.com/djrobson5/YARG-fork/issues/10): the SP position block,
  `BaseTimeInStarPower`, the guitar button masks, `_scheduledUpdates` and `ActiveSustains` all
  survive a reset. It also affects today's replay scrubbing. Per fork policy it is worked around,
  not fixed: every rewind constructs a fresh engine.

## macOS (development moved to an Apple Silicon Mac, 2026-10-15)

- **CRKD guitar works over all three connections; Bluetooth needs Input Monitoring.** Each has a macOS-only layout presenting the guitar as a `Gamepad`, and `BindingCollection.SetDefaultBindings` gives both the CRKD Mode 1 preset (Mode Dial on 1). All three were verified by playing in the GUI editor (Bluetooth 2026-10-15, cable and receiver 2026-10-17). The official nightly supports none of them.
  - **Bluetooth** (`1949:0402`): macOS exposes the guitar as one HID device whose primary usage is Keyboard, so Unity left it unsupported. `Assets/Script/Input/Devices/CrkdBluetoothGuitar.cs` reads its gamepad report (ID 7). macOS withholds the reports until the app has Input Monitoring permission (System Settings → Privacy & Security), so a built YARG.app needs the same grant.
  - **USB cable and wireless receiver** (both `045e:028e`, a wired Xbox 360 controller): macOS's built-in Xbox driver claims them and passes the raw 20-byte 360 report through as a generic HID gamepad, which no stock layout matches by name. `Assets/Script/Input/Devices/CrkdUsbGuitar.cs` reads it, matched on the product name: "CRKD Guitar" (manufacturer CRKD) on the cable, "Guitar Controller" (manufacturer Microsoft) on the receiver. Matching the name keeps real 360 pads on Unity's layouts. No permission is needed. The receiver only appears on USB once it has paired: hold its Sync button 3 s, then the guitar's Sync button 3 s, and the guitar's status LEDs go solid green. Turn the Mac's Bluetooth off first, or the guitar reconnects over Bluetooth instead.
  - **Hardware limits in Mode 1:** the lower frets report the same buttons as the upper ones, and tilt shares Back with the Star Power button and Select, so solo frets and tilt can't be told apart. Whammy is the left trigger, the joystick is the left stick, and there is no pickup-selector input.
- **InfinaKore guitar works over USB (2026-12-15).** It identifies as `045e:028e` like the CRKD cable, with product name "InfinaKore Guitar", so it has its own layout (`InfinaKoreUsbGuitar` in `CrkdUsbGuitar.cs`) sharing the CRKD USB report and the CRKD Mode 1 defaults. Before this it fell to Unity's generic HID device, whose `Other` family has no binding sets. Mapping recorded from the hardware in the GUI editor: frets A/B/Y/X/LB (lower frets repeat them), strum on d-pad up/down (shared with the body d-pad), whammy on left trigger, Star Power button and tilt both on Back, body joystick on the left stick with its press sending A, Home on the Guide bit (control `systemButton`, also added to the CRKD cable layout), and an effects dial that sends nothing. The user played a song with it in the GUI editor on the CRKD Mode 1 defaults (2026-12-15). A dongle or Bluetooth mode, if it has one, is untested.
- **Mac player build works (2026-10-17).** `Editor.Build.CIBuild.BuildMac` builds an arm64-only player (`-buildTarget OSXUniversal`; the libusb dylibs have no x86_64 slice). The user verified a song scan, CRKD input, score saving and score sync in it. `libsqlite3.dylib` is x86_64-only and the player falls back to the system SQLite with no errors. `libVLCUnityPlugin.dylib` fails to load because upstream ships no `libvlc` on any platform, so video uses Unity's `VideoPlayer` fallback, as on Windows. Each local build makes `Assets/Settings/AddressableAssetsData/link.xml` (delete it), and upstream's `YargAudioAutoBuilder` may rebuild `libyarg_audio.dylib` on editor start when sources look newer after a checkout (revert it).
- **Song folders whose names end in a period are unreadable on a Mac from an exFAT drive.** macOS's exFAT driver lists them but can't open, copy or rename them (109 folders on the user's drive, e.g. `H.E.R.`). Fix on Windows with `tools/fix-trailing-dot-names.ps1` (dry run by default, `-Apply` to rename); not yet run. **Fix these before the first run** (2026-10-17 review): a relative `-Root` resolves against the process directory rather than `$PWD` (use `Resolve-Path`); a drive root such as `E:\` becomes `\\?\E:` and fails; failed `FindFirstFileW`/`FindNextFileW` calls skip a subtree silently, so a dry run can report a clean drive; the dry run does not simulate earlier renames, so two siblings that trim to the same name both print "Would rename" (`-Apply` safely skips the second); and nothing logs the renames for undo. `MoveFileW` never overwrites, so none of these lose data.
- **Mac releases: CI verified (2026-10-17).** `build-release.yml` builds the Mac player on Linux alongside Windows and publishes both zips in one release; test run 39084059442 (`publish=false`) passed on both. The Linux-built `.app` is ad-hoc signed and arm64-only, and passes `codesign --verify --deep --strict` as downloaded, so no `rcodesign` step is needed. YARG used to break that seal on first launch by downloading genres and song sources into StreamingAssets inside the bundle; on macOS they now go to the persistent data folder (`155550a4`). The in-game updater stays Windows-only by design (`docs/updater-design.md`); on a Mac it only offers the release page.

## Optional follow-ups (not requested)

- Vocals HUD surface for section progress; miss and hit hooks already exist on `VocalsPlayer`.
- Sidebar per-section checklist (deferred in `docs/section-fc-design.md`).
- Let section credit ignore bots (changes the slice 1 eligibility rule, which today mirrors the high-score rule).
- Ease-duration or no-animation setting for the strip (`_easeDuration` is a serialized field on `SectionStrip`).

## Maintenance

- Merge upstream `dev` into `main` every week or two; routine in `docs/section-fc-handoff.md` (Nightly tracking).
- Disable the Crowdin and label-conflicts workflows in the fork's Actions tab; they exist on the default branch and fail without upstream's secrets.
- If the `Library` cache in `build-release.yml` never saves (GitHub's 10 GB cap), remove the cache step to save time.
- The release pipeline is proven as of `v0.15.0-sectionfc.1` (run 33797702460); outcome recorded in `docs/release-build.md`. The `Library` cache did save on that run (~1.28 GB, well under GitHub's 10 GB cap), so the "cache never saves" concern above did not materialize — but it was a cold-cache first save, so watch whether it still saves once the cache grows over repeated runs.
- Downloaded update zips accumulate under `nightly/updates` (roughly 130 MB per version) and are never pruned; periodically clear old ones by hand.
- The updater helper deletes any folder named `backup` beside the install when it makes a new one, so don't keep anything else there under that name.
