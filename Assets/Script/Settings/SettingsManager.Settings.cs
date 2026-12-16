using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Gameplay.TremoloLanes;
using YARG.Core.Audio;
using YARG.Core.Engine;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Gameplay.HUD;
using YARG.Helpers;
using YARG.Integration;
using YARG.Integration.RB3E;
using YARG.Integration.Sacn;
using YARG.Integration.StageKit;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Dialogs;
using YARG.Menu.Filters;
using YARG.Menu.History;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Player;
using YARG.Scores;
using YARG.Settings.Metadata;
using YARG.Settings.Types;
using YARG.Song;
using YARG.Song.Exporters;
using YARG.Venue;
using CharacterType = YARG.Venue.Characters.VenueCharacter.CharacterType;
using Object = UnityEngine.Object;

namespace YARG.Settings
{
    public enum SongLengthLabelMode
    {
        RangeLabels,
        LegacyLabels,
    }

    public enum NavigationJumpDistance
    {
        Sections,
        Pages,
    }

    public enum OvershellMode
    {
        Everywhere,
        DifficultySelect,
        Off,
    }

    public enum DateAddedSortMode
    {
        ChartFileDate,
        ReleaseDate,
    }

    public enum SecondaryAlbumSortMode
    {
        AlbumsByTitleSongsByTitle,
        AlbumsByTitleSongsByTrack,
        AlbumsByYearSongsByTitle,
        AlbumsByYearSongsByTrack,
        Off,
    }

    public enum SecondarySourceSortMode
    {
        Off,
        Intensity,
    }

    public enum SecondaryIntensitySortMode
    {
        Off,
        Source,
    }

    public enum ShowMeanSongOffsetCalibrationMode
    {
        Off,
        OnlyOnePlayer,
        Always,
    }

    public enum QualityMode
    {
        NativeAA = 0,
        UltraQuality = 1,
        Quality = 2,
        Balanced = 3,
        Performance = 4,
        UltraPerformance = 5,
    }

    public enum MaximumRating
    {
        Family_Friendly,
        Supervision_Recommended,
        Mature,
        Unspecified,
        No_Rating,
        Sensitive_Content,
        Any
    }

    public enum CustomCharacterSource
    {
        // None means "the user did not specify a custom character"
        None,
        File,
        Addressable
    }

    public enum CustomInstrumentSource
    {
        // None means "the user did not specify a custom instrument"
        None,
        // Downloaded by the launcher, under the launcher's downloaded instruments folder
        LauncherFile,
        // A package chosen by the user from disk
        LocalFile,
        Addressable
    }

    public enum ReverbMode
    {
        Performance = 0,
        Quality = 1
    }

    public enum TempoEngine
    {
        BassFx = 0,
        YargStretch = 1
    }

    public enum EffectsMode
    {
        Performance = 0,
        Quality = 1
    }

    public struct CustomCharacterInfo : IEquatable<CustomCharacterInfo>
    {
        public CustomCharacterSource          Source;
        public string                         Identifier;

        public bool Equals(CustomCharacterInfo other)
        {
            return Source == other.Source && Identifier == other.Identifier;
        }

#nullable enable
        public override bool Equals(object? obj)
#nullable disable
        {
            return obj is CustomCharacterInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Source, Identifier);
        }

        public static bool operator == (CustomCharacterInfo left, CustomCharacterInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator != (CustomCharacterInfo left, CustomCharacterInfo right)
        {
            return !left.Equals(right);
        }
    }

    public struct CustomInstrumentInfo : IEquatable<CustomInstrumentInfo>
    {
        public CustomInstrumentSource Source;
        public string                 Identifier;

        public bool Equals(CustomInstrumentInfo other)
        {
            return Source == other.Source && Identifier == other.Identifier;
        }

#nullable enable
        public override bool Equals(object? obj)
#nullable disable
        {
            return obj is CustomInstrumentInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Source, Identifier);
        }

        public static bool operator == (CustomInstrumentInfo left, CustomInstrumentInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator != (CustomInstrumentInfo left, CustomInstrumentInfo right)
        {
            return !left.Equals(right);
        }
    }

    public enum VenueEntrySource
    {
        // None means "the user did not select a venue", i.e. random rotation
        None,
        Addressable,
        LocalFile,
        LauncherFile
    }

    public struct VenueSelectionInfo : IEquatable<VenueSelectionInfo>
    {
        public VenueEntrySource Source;
        // Addressables primary key, or a path relative to the source's root folder.
        public string           Identifier;

        // Identifiers are paths or Addressables keys, whose casing is not stable across platforms
        // and hand-authored venue hints, so compare them case-insensitively.
        public bool Equals(VenueSelectionInfo other)
        {
            return Source == other.Source
                && string.Equals(Identifier, other.Identifier, StringComparison.OrdinalIgnoreCase);
        }

#nullable enable
        public override bool Equals(object? obj)
#nullable disable
        {
            return obj is VenueSelectionInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Source,
                Identifier == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Identifier));
        }

        public static bool operator == (VenueSelectionInfo left, VenueSelectionInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator != (VenueSelectionInfo left, VenueSelectionInfo right)
        {
            return !left.Equals(right);
        }
    }

    public static partial class SettingsManager
    {
        public class SettingContainer
        {
            /// <summary>
            /// Have the settings been initialized?
            /// </summary>
            public static bool IsInitialized = false;

            #region Hidden Settings

            public List<string> SongFolders = new();

            public bool ShowAntiPiracyDialog = true;
            public bool ShowEngineInconsistencyDialog = true;
            public bool ShowExperimentalWarningDialog = true;

            [JsonProperty("LastWindowsAudioDevice")]
            public string LastSharedAudioDevice = "Default";
            public string LastAsioDevice = string.Empty;
            public string LastWasapiDevice = string.Empty;

            public SortAttribute LibrarySort = SortAttribute.Name;
            public SortAttribute PreviousLibrarySort = SortAttribute.Name;

            public Dictionary<string, HUDPositionProfile> HUDPositionProfiles = new();

            // Filter selections are stored separately from the toggle setting because their
            // available values are generated from the user's song library at runtime.
            public Dictionary<string, Dictionary<string, bool>> RememberedFilters = new();

            private static MetronomeSample? _previousMetronomeSound;

            public bool ShowCustomCharacterInstructions = true;

            // This is user-controllable, but hidden because it is not exposed in the settings menu.
            // it is a dictionary because in the future we will allow multiple band members to be customized
            // and we want to enforce the constraint that kind be unique
            public Dictionary<CharacterType,CustomCharacterInfo> CustomCharacters = new();
            public List<CustomCharacterInfo> HiddenCharacters = new();

            /// <summary>
            /// Set when the in-memory song library and <c>songcache.bin</c> have been allowed to
            /// disagree — today only by deleting a song, which removes its files and its entry from
            /// memory but cannot rewrite the cache incrementally. While this is set, startup runs a
            /// full song scan instead of the quick one, because the quick scan does not stat files
            /// and would resurrect the deleted song as an unplayable ghost entry. Cleared and saved
            /// by whichever full scan runs next. See docs/delete-song-design.md.
            /// </summary>
            public bool SongCacheDirty = false;
            public Dictionary<CharacterType,CustomInstrumentInfo> CustomInstruments = new();

            public VenueSelectionInfo PinnedVenue;
            public List<VenueSelectionInfo> HiddenVenues = new();
            // Opt-in random rotation for venues tagged "venue-no-random".
            public List<VenueSelectionInfo> IncludedVenues = new();

            #endregion

            #region General

            /// <summary>
            /// The folder score sync reads and writes; see docs/score-sync-design.md.
            /// </summary>
            public ScoreSyncFolderSetting SyncFolder { get; } = new();

            /// <summary>
            /// Off, or where the sync folder lives. Picking an entry detects its folder into
            /// <see cref="SyncFolder"/>.
            /// </summary>
            public ScoreSyncProviderSetting SyncProvider { get; }

            /// <summary>
            /// Exports this PC's scores, imports every other PC's, and reports each PC in a dialog.
            /// </summary>
            public async void SyncScoresNow()
            {
                if (DialogManager.Instance.IsDialogShowing || SyncProvider.Value.IsOff ||
                    ScoreSyncRunner.IsSyncNowPending)
                {
                    return;
                }

                // Never throws; the status line shows "Syncing…" meanwhile and then reads the
                // state the run saved
                var result = await ScoreSyncRunner.SyncNow(SyncFolder.Value);

                // ShowMessage throws if another dialog opened meanwhile
                if (DialogManager.Instance.IsDialogShowing)
                {
                    return;
                }

                DialogManager.Instance.ShowMessage(
                    Localize.Key(result.Error is null
                        ? "Menu.Dialog.ScoreSync.Synced.Title"
                        : "Menu.Dialog.ScoreSync.Failed.Title"),
                    result.DialogMessage());
            }

            /// <summary>
            /// Asks GitHub whether a newer <c>-sectionfc</c> release exists and reports the
            /// answer in a dialog. Manual only, never automatic; see docs/updater-design.md.
            /// </summary>
            public async void CheckForUpdates()
            {
                // ShowMessage throws if a dialog is already up, and this is an async void, so
                // that exception would go unobserved. A press while the answer is still on
                // screen (or still in the air) does nothing.
                if (DialogManager.Instance.IsDialogShowing)
                {
                    return;
                }

                try
                {
                    var result = await UpdateChecker.CheckForUpdate();

                    // Another dialog may have opened while the request was in the air.
                    if (DialogManager.Instance.IsDialogShowing)
                    {
                        return;
                    }

                    // The build description ("HEAD b4213 (51d52d8)") is worth showing when
                    // there is no update to talk about, and noise next to a concrete new tag.
                    string buildDescription = GlobalVariables.Instance.CurrentVersion;

                    switch (result.Status)
                    {
                        case UpdateChecker.UpdateStatus.UpdateAvailable:
                        {
                            var dialog = DialogManager.Instance.ShowMessage(
                                Localize.Key("Menu.Dialog.Updates.UpdateAvailable.Title"),
                                Localize.KeyFormat("Menu.Dialog.Updates.UpdateAvailable.Description",
                                    result.InstalledTag, result.LatestTag));

                            AddOpenReleasePageButton(dialog, result.ReleaseUrl);

#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX
                            // Only Windows and macOS releases ship an asset this can install.
                            // Everywhere else the dialog is the release-page link and nothing more.
                            if (result.HasDownloadableAsset)
                            {
                                var downloadable = result;
                                dialog.AddDialogButton(
                                    "Menu.Dialog.Updates.DownloadUpdate",
                                    MenuData.Colors.ConfirmButton,
                                    () => DownloadUpdate(downloadable));
                            }
#endif

                            break;
                        }
                        case UpdateChecker.UpdateStatus.UpToDate:
                        {
                            DialogManager.Instance.ShowMessage(
                                Localize.Key("Menu.Dialog.Updates.UpToDate.Title"),
                                Localize.KeyFormat("Menu.Dialog.Updates.UpToDate.Description",
                                    result.InstalledTag, buildDescription));
                            break;
                        }
                        case UpdateChecker.UpdateStatus.NoReleases:
                        {
                            DialogManager.Instance.ShowMessage(
                                Localize.Key("Menu.Dialog.Updates.Failed.Title"),
                                Localize.KeyFormat("Menu.Dialog.Updates.Failed.NoReleases",
                                    result.InstalledTag, buildDescription));
                            break;
                        }
                        case UpdateChecker.UpdateStatus.RateLimited:
                        {
                            DialogManager.Instance.ShowMessage(
                                Localize.Key("Menu.Dialog.Updates.Failed.Title"),
                                Localize.KeyFormat("Menu.Dialog.Updates.Failed.RateLimited",
                                    result.InstalledTag, buildDescription));
                            break;
                        }
                        default:
                        {
                            DialogManager.Instance.ShowMessage(
                                Localize.Key("Menu.Dialog.Updates.Failed.Title"),
                                Localize.KeyFormat("Menu.Dialog.Updates.Failed.Description",
                                    result.InstalledTag, buildDescription));
                            break;
                        }
                    }
                }
                catch (Exception e)
                {
                    // Nothing here may throw out of an async void.
                    YargLogger.LogException(e, "Failed to show the update check result.");
                }
            }

            private static void AddOpenReleasePageButton(Dialog dialog, string releaseUrl)
            {
                if (string.IsNullOrEmpty(releaseUrl))
                {
                    return;
                }

                dialog.AddDialogButton(
                    "Menu.Dialog.Updates.OpenReleasePage",
                    MenuData.Colors.ConfirmButton,
                    () =>
                    {
                        Application.OpenURL(releaseUrl);
                        DialogManager.Instance.ClearDialog();
                    });
            }

#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX
            /// <summary>
            /// Downloads, verifies and stages the release asset, reporting progress in the
            /// dialog's own message text. Nothing here writes to the install directory.
            /// </summary>
            private static async void DownloadUpdate(UpdateChecker.UpdateCheckResult result)
            {
                // A download already running owns the dialog and the files on disk. Joining it
                // here would only mean two progress callbacks fighting over one message field.
                if (UpdateDownloader.IsDownloading)
                {
                    return;
                }

                using var cancellation = new CancellationTokenSource();

                try
                {
                    // Replace the Update Available dialog with the progress one. ShowMessage
                    // throws if a dialog is already up.
                    DialogManager.Instance.ClearDialog();

                    var dialog = DialogManager.Instance.ShowMessage(
                        Localize.Key("Menu.Dialog.Updates.Downloading.Title"),
                        Localize.KeyFormat("Menu.Dialog.Updates.Downloading.Description", result.LatestTag, 0));

                    // There is no progress dialog type in the project, so the message text is
                    // rewritten in place. The callback runs on the player loop, so touching TMP
                    // from it is safe.
                    int lastPercent = -1;
                    var progress = Progress.Create<float>(value =>
                    {
                        // The forced Close button destroys the dialog. That is the only cancel
                        // affordance there is, so treat it as one.
                        if (dialog == null || !dialog.IsOpen)
                        {
                            cancellation.Cancel();
                            return;
                        }

                        int percent = Mathf.Clamp(Mathf.FloorToInt(value * 100f), 0, 100);
                        if (percent == lastPercent)
                        {
                            return;
                        }

                        lastPercent = percent;
                        dialog.Message.text = percent >= 100
                            ? Localize.KeyFormat("Menu.Dialog.Updates.Downloading.Extracting", result.LatestTag)
                            : Localize.KeyFormat("Menu.Dialog.Updates.Downloading.Description",
                                result.LatestTag, percent);
                    });

                    var stage = await UpdateDownloader.DownloadAndStage(result, progress, cancellation.Token);

                    // The user closed the progress dialog, or something else took the screen
                    // while the download was in the air. Either way, say nothing.
                    if (stage.Status == UpdateDownloader.StageStatus.Cancelled ||
                        dialog == null || !dialog.IsOpen)
                    {
                        return;
                    }

                    DialogManager.Instance.ClearDialog();

                    if (stage.Status == UpdateDownloader.StageStatus.Staged)
                    {
                        ShowUpdateReadyDialog(result, stage.StagingPath);
                        return;
                    }

                    string messageKey = stage.Status switch
                    {
                        UpdateDownloader.StageStatus.NoAsset       => "Menu.Dialog.Updates.DownloadFailed.NoAsset",
                        UpdateDownloader.StageStatus.SizeMismatch  => "Menu.Dialog.Updates.DownloadFailed.SizeMismatch",
                        UpdateDownloader.StageStatus.ExtractFailed => "Menu.Dialog.Updates.DownloadFailed.ExtractFailed",
                        UpdateDownloader.StageStatus.StageIoError  => "Menu.Dialog.Updates.DownloadFailed.StageIoError",
                        UpdateDownloader.StageStatus.InvalidLayout => "Menu.Dialog.Updates.DownloadFailed.InvalidLayout",
                        _                                          => "Menu.Dialog.Updates.DownloadFailed.Description",
                    };

                    // A disk or permission failure is about the folder, not the release, so it
                    // is the only message that wants a path rather than a tag.
                    string message = stage.Status == UpdateDownloader.StageStatus.StageIoError
                        ? Localize.KeyFormat(messageKey, UpdateDownloader.UpdatesRoot)
                        : Localize.KeyFormat(messageKey, result.LatestTag);

                    var failedDialog = DialogManager.Instance.ShowMessage(
                        Localize.Key("Menu.Dialog.Updates.DownloadFailed.Title"), message);

                    AddOpenReleasePageButton(failedDialog, result.ReleaseUrl);
                }
                catch (Exception e)
                {
                    // Nothing here may throw out of an async void.
                    YargLogger.LogException(e, "Failed to download and stage the update.");
                }
            }

            /// <summary>
            /// The dialog shown once a build is staged: what was downloaded, where it is, and —
            /// when this build can actually replace itself — the button that does it.
            /// </summary>
            private static void ShowUpdateReadyDialog(UpdateChecker.UpdateCheckResult result, string stagingPath)
            {
                // Without an installable install (the editor, a non-packaged build), the dialog
                // degrades to the slice 3 wording: here is the staged build, install it yourself.
                bool canInstall = UpdateInstaller.IsSupported;

#if UNITY_STANDALONE_OSX
                // The Mac backup is kept in the updates folder, not next to the install.
                const string readyKey = "Menu.Dialog.Updates.Ready.DescriptionMac";
#else
                const string readyKey = "Menu.Dialog.Updates.Ready.Description";
#endif

                var dialog = DialogManager.Instance.ShowMessage(
                    Localize.Key("Menu.Dialog.Updates.Ready.Title"),
                    Localize.KeyFormat(
                        canInstall ? readyKey : "Menu.Dialog.Updates.Ready.DescriptionManual",
                        result.LatestTag, stagingPath));

                AddOpenReleasePageButton(dialog, result.ReleaseUrl);

                if (!canInstall)
                {
                    return;
                }

                string tag = result.LatestTag;
                dialog.AddDialogButton(
                    "Menu.Dialog.Updates.InstallAndRestart",
                    MenuData.Colors.ConfirmButton,
                    () => InstallUpdate(tag, stagingPath));
            }

            // The failure messages that name Windows tools and paths have macOS variants.
#if UNITY_STANDALONE_OSX
            private const string NOT_WRITABLE_KEY = "Menu.Dialog.Updates.InstallFailed.NotWritableMac";
            private const string INSTALL_FAILED_KEY = "Menu.Dialog.Updates.InstallFailed.DescriptionMac";
#else
            private const string NOT_WRITABLE_KEY = "Menu.Dialog.Updates.InstallFailed.NotWritable";
            private const string INSTALL_FAILED_KEY = "Menu.Dialog.Updates.InstallFailed.Description";
#endif

            /// <summary>
            /// Hands the staged build to <see cref="UpdateInstaller"/> and quits so its helper can
            /// replace the install. Nothing here writes to the install directory itself.
            /// </summary>
            private static async void InstallUpdate(string tag, string stagingPath)
            {
                try
                {
                    // The writability probe happens inside Apply(), but it is worth doing first so
                    // that the "move your install" dialog replaces the Update Ready one rather than
                    // appearing after an "Installing…" flash.
                    DialogManager.Instance.ClearDialog();

                    // A translocated app is not writable either, but the fix is different: it
                    // was opened where it was unzipped, so it has to be moved, not given rights.
                    if (UpdateInstaller.IsTranslocated || !UpdateInstaller.IsInstallWritable())
                    {
                        DialogManager.Instance.ShowMessage(
                            Localize.Key("Menu.Dialog.Updates.InstallFailed.Title"),
                            Localize.KeyFormat(
                                UpdateInstaller.IsTranslocated
                                    ? "Menu.Dialog.Updates.InstallFailed.Translocated"
                                    : NOT_WRITABLE_KEY,
                                UpdateInstaller.InstallDirectory));
                        return;
                    }

                    DialogManager.Instance.ShowMessage(
                        Localize.Key("Menu.Dialog.Updates.Installing.Title"),
                        Localize.KeyFormat("Menu.Dialog.Updates.Installing.Description", tag));

                    // Give the dialog a frame to actually paint before the process goes away.
                    await UniTask.NextFrame();

                    var status = UpdateInstaller.Apply(tag, stagingPath);
                    if (status != UpdateInstaller.InstallStatus.Launched)
                    {
                        string key = status switch
                        {
                            UpdateInstaller.InstallStatus.NotWritable  => NOT_WRITABLE_KEY,
                            UpdateInstaller.InstallStatus.Translocated => "Menu.Dialog.Updates.InstallFailed.Translocated",
                            UpdateInstaller.InstallStatus.NotStaged    => "Menu.Dialog.Updates.InstallFailed.NotStaged",
                            _                                         => INSTALL_FAILED_KEY,
                        };

                        DialogManager.Instance.ClearDialog();
                        DialogManager.Instance.ShowMessage(
                            Localize.Key("Menu.Dialog.Updates.InstallFailed.Title"),
                            Localize.KeyFormat(key,
                                status == UpdateInstaller.InstallStatus.NotStaged
                                    ? stagingPath
                                    : UpdateInstaller.InstallDirectory));
                        return;
                    }

                    // The helper is already polling for this PID, so the sooner this happens the
                    // sooner the user is back in the game.
                    YargLogger.LogFormatInfo("Quitting to install {0}.", tag);
                    Application.Quit();
                }
                catch (Exception e)
                {
                    // Nothing here may throw out of an async void.
                    YargLogger.LogException(e, "Failed to install the staged update.");
                }
            }
#endif

            public static float GetUpscaleRatioFromQualityMode(QualityMode qualityMode)
            {
                return qualityMode switch
                {
                    QualityMode.NativeAA         => 1.0f,
                    QualityMode.UltraQuality     => 1.2f,
                    QualityMode.Quality          => 1.5f,
                    QualityMode.Balanced         => 1.7f,
                    QualityMode.Performance      => 2.0f,
                    QualityMode.UltraPerformance => 3.0f,
                    _                            => 1.0f
                };
            }

            public void OpenCalibrator()
            {
                SettingsMenu.OpenOnNextMenuLoad();
                SettingsMenu.Instance.PrepareForSceneTransition();
                GlobalVariables.Instance.LoadScene(SceneIndex.Calibration);
            }

            public IntSetting AudioCalibration { get; } = new(0);
            public IntSetting VideoCalibration { get; } = new(0);
            public ToggleSetting AutoCalibrateAudio { get; } = new(false);
            public ToggleSetting AutoCalibrateVideo { get; } = new(false);
            public ToggleSetting AutoCalibrateOffset { get; } = new(false);
            public DropdownSetting<ShowMeanSongOffsetCalibrationMode> ShowMeanSongOffsetCalibration { get; } = new(ShowMeanSongOffsetCalibrationMode.OnlyOnePlayer)
            {
                ShowMeanSongOffsetCalibrationMode.Off,
                ShowMeanSongOffsetCalibrationMode.OnlyOnePlayer,
                ShowMeanSongOffsetCalibrationMode.Always
            };
            public ToggleSetting UseSongOffsetCalibration { get; } = new(true);

            public ToggleSetting AccountForHardwareLatency { get; } = new(true);

            public void OpenVenueFolder()
            {
                FileExplorerHelper.OpenFolder(VenueLoader.VenueFolder);
            }

            public DropdownSetting<NoFailMode> NoFail { get; } = new(NoFailMode.Off)
            {
                NoFailMode.Off,
                NoFailMode.On,
                NoFailMode.NoMeter
            };

            /// <summary>
            /// One whammy on a Star Power sustain earns all the Star Power that sustain can give.
            /// </summary>
            /// <remarks>
            /// 5- and 6-fret guitar and bass, 5-lane keys and pro keys; human players only. Stored
            /// in the replay through the engine parameters, and makes the Star Power path plan
            /// for full whammy. Read at song start. See <c>docs/sp-path-design.md</c>,
            /// "Single whammy".
            /// </remarks>
            public ToggleSetting SingleWhammy { get; } = new(false);

            /// <summary>
            /// How long after a strum an opposite-direction strum is treated as the strum bar
            /// rebounding and ignored, in milliseconds. Zero is off.
            /// </summary>
            /// <remarks>
            /// 5- and 6-fret guitar and bass. Read on every strum, so it takes effect at once.
            /// See <c>StrumReboundFilter</c>.
            /// </remarks>
            public SliderSetting StrumReboundFilter { get; } = new(0f, 0f, 150f, step: 5f);

            /// <summary>
            /// Whether fast, evenly spaced runs of a repeated note become tremolo lanes on
            /// charts whose author marked none.
            /// </summary>
            /// <remarks>
            /// 5-fret guitar and bass. Read at song start. See <c>TremoloLaneDetector</c>.
            /// </remarks>
            public DropdownSetting<TremoloLaneDetection> DetectTremoloLanes { get; } =
                new(TremoloLaneDetection.Off)
                {
                    TremoloLaneDetection.Off,
                    TremoloLaneDetection.Standard,
                    TremoloLaneDetection.LongOnly
                };

            public ToggleSetting DisableDefaultBackground  { get; } = new(false);
            public ToggleSetting DisableGlobalBackgrounds  { get; } = new(false);
            public ToggleSetting DisablePerSongBackgrounds { get; } = new(false);
            public ToggleSetting WaitForSongVideo          { get; } = new(true);
            public ToggleSetting AllowRemoteContent        { get; } = new(true);


            public SliderSetting InputPollingFrequency { get; } = new(250f, 60f, 1000f,
                (value) => InputSystem.pollingFrequency = value
            );
            public ToggleSetting VoiceActivatedVocalStarPower { get; } = new(true);
            public ToggleSetting EnablePracticeSP { get; } = new(false);
            public SliderSetting PracticeRestartDelay { get; } = new(2f, 0.5f, 5f);

            /// <summary>
            /// How long the rewind lead-in runs for, in <b>real</b> seconds.
            /// </summary>
            /// <remarks>
            /// Real seconds, like <see cref="PracticeRestartDelay"/> and unlike the one-second
            /// unpause rewind of <c>GameManager.RewindAndResume</c>, so the seek goes back
            /// <c>value * SongSpeed</c> chart seconds and the wall-clock settle time is the same at
            /// every song speed (<c>docs/rewind-design.md</c>, "Lead-in").
            /// </remarks>
            public SliderSetting RewindLeadIn { get; } = new(2f, 0.5f, 5f, step: 0.5f);

            public ToggleSetting ShowBattery { get; } = new(false, ShowBatteryCallback);
            public ToggleSetting ShowTime { get; } = new(false, ShowTimeCallback);
            public ToggleSetting MemoryStats { get; } = new(false, MemoryStatsCallback);
            public ToggleSetting ShowActivePlayers { get; } = new(false, ShowActivePlayersCallback);
            public ToggleSetting ShowActiveBots { get; } = new(false, ShowActiveBotsCallback);

            public ToggleSetting ReconnectProfiles  { get; } = new(true);

            public ToggleSetting ReduceNoteSpeedByDifficulty { get; } = new(true);

            public ToggleSetting LearningGuides { get; } = new(false);

            public SliderSetting ShowCursorTimer      { get; } = new(2f, 0f, 5f);

            public ToggleSetting PauseOnDeviceDisconnect { get; } = new(true);
            public ToggleSetting PauseOnFocusLoss { get; } = new(true);
            public ToggleSetting PauseOnMenuOpen { get; } = new(true);
            public ToggleSetting MuteOnFocusLoss { get; } = new(false);

            public ToggleSetting WrapAroundNavigation { get; } = new(true);

            public DropdownSetting<DiscordRichPresenceMode> DiscordRichPresence { get; }
                = new(DiscordRichPresenceMode.Show, DiscordRichPresenceCallback)
                {
                    DiscordRichPresenceMode.Show,
                    DiscordRichPresenceMode.Limited,
                    DiscordRichPresenceMode.Hide
                };

            public ToggleSetting AmIAwesome { get; } = new(false);

            #endregion

            #region Songs

            private static void RefreshSongs()
            {
                if (!IsInitialized)
                {
                    return;
                }

                SongContainer.RequestContainerRefresh();
                MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
                HistoryMenu.ForceUpdate = true;
            }

            public DropdownSetting<SongRating> MaxSongRating { get; }
                = new(SongRating.None, _ => RefreshSongs())
            {
                SongRating.Family_Friendly,
                SongRating.Supervision_Recommended,
                SongRating.Mature,
                SongRating.Sensitive_Content,
                SongRating.None,
            };

            public DropdownSetting<SongRating> UnratedSongRating { get; }
                = new(SongRating.None, _ => RefreshSongs())
            {
                SongRating.Family_Friendly,
                SongRating.Supervision_Recommended,
                SongRating.Mature,
                SongRating.Sensitive_Content,
                SongRating.None,
            };

            // If MaxSongRating is set to anything other than Family_Friendly,
            // this setting could change the available songs, so we need to refresh the song list
            public ToggleSetting CensorMatureContent { get; } = new(false, _ => RefreshSongs());

            public ToggleSetting RememberFilters { get; } = new(false);

            public SliderSetting NumberOfRecommendations { get; } = new(10, 0, 100,
                _ => ShowRecommendedSongsCallback(true), wholeNumbers: true, clampMax: false,
                inputMax: () => Mathf.Max(0, SongContainer.Count - 1));

            public ToggleSetting AllowDuplicateSongs { get; } = new(true, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));
            public ToggleSetting UseFullDirectoryForPlaylists { get; } = new(false);

            public ToggleSetting ShowFavoriteButton { get; } = new(true);

            public DropdownSetting<NavigationJumpDistance> NavigationJumpDistance { get; }
                = new(YARG.Settings.NavigationJumpDistance.Sections)
                {
                    YARG.Settings.NavigationJumpDistance.Sections,
                    YARG.Settings.NavigationJumpDistance.Pages,
                };

            public DropdownSetting<SecondaryAlbumSortMode> SecondaryAlbumSort { get; }
                = new(SecondaryAlbumSortMode.AlbumsByTitleSongsByTitle,
                    _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial))
                {
                    SecondaryAlbumSortMode.AlbumsByTitleSongsByTitle,
                    SecondaryAlbumSortMode.AlbumsByTitleSongsByTrack,
                    SecondaryAlbumSortMode.AlbumsByYearSongsByTitle,
                    SecondaryAlbumSortMode.AlbumsByYearSongsByTrack,
                    SecondaryAlbumSortMode.Off,
                };

            public DropdownSetting<SecondarySourceSortMode> SecondarySourceSort { get; }
                = new(SecondarySourceSortMode.Off,
                    _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial))
                {
                    SecondarySourceSortMode.Off,
                    SecondarySourceSortMode.Intensity,
                };

            public DropdownSetting<SecondaryIntensitySortMode> SecondaryIntensitySort { get; }
                = new(SecondaryIntensitySortMode.Off,
                    _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial))
                {
                    SecondaryIntensitySortMode.Off,
                    SecondaryIntensitySortMode.Source,
                };

            public ToggleSetting ShowRecommendedSongs { get; } = new(true, ShowRecommendedSongsCallback);
            public ToggleSetting OnlyShowPlayableSongs { get; } = new(false, RefreshLibraryFilterCallback);

            public DropdownSetting<SongLengthLabelMode> SongLengthLabels { get; }
                = new(SongLengthLabelMode.RangeLabels, _ => RefreshSongs())
                {
                    SongLengthLabelMode.RangeLabels,
                    SongLengthLabelMode.LegacyLabels,
                };

            public DropdownSetting<DateAddedSortMode> DateAddedSort { get; }
                = new(DateAddedSortMode.ChartFileDate, _ => RefreshSongs())
                {
                    DateAddedSortMode.ChartFileDate,
                    DateAddedSortMode.ReleaseDate,
                };

            public ToggleSetting EnablePlayAShow { get; } = new(true);
            public SliderSetting PlayAShowTimeout { get; } = new (10.0f, 1.0f, 30.0f);
            public ToggleSetting RequireAllDifficulties { get; } = new(true);

            public DropdownSetting<DifficultyRingMode> DifficultyRings { get; }
                = new(DifficultyRingMode.Classic)
                {
                    DifficultyRingMode.Classic,
                    DifficultyRingMode.Expanded,
                };

            public DropdownSetting<GenrelizerMode> Genrelizer { get; } =
                new(GenrelizerMode.Genrelize)
                {
                    GenrelizerMode.Genrelize,
                    GenrelizerMode.Overgenrelize,
                    GenrelizerMode.Off,
                };

            public ToggleSetting ShowHighScorePercent { get; } =
                new(true, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            public ToggleSetting ShowHighScore { get; } =
                new(false, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            public ToggleSetting ShowHighScoreStars { get; } =
                new(true, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            public DropdownSetting<PerformanceCriteria> BestPlayBy { get; }
                = new(PerformanceCriteria.Percentage, _ => RefreshBestPerformance())
                {
                    PerformanceCriteria.Percentage,
                    PerformanceCriteria.Score,
                };

            public DropdownSetting<PerformanceSearchArea> BestPlayFrom { get; }
                = new(PerformanceSearchArea.HighestPlayedDifficulty, _ => RefreshBestPerformance())
                {
                    PerformanceSearchArea.AllDifficulties,
                    PerformanceSearchArea.HighestPlayedDifficulty,
                    PerformanceSearchArea.CurrentDifficultyOnly,
                };

            // History modes are grouped by criteria, with three search areas per criterion.
            internal HighScoreHistoryMode HighScoreHistory =>
                (HighScoreHistoryMode) ((int) BestPlayBy.Value * 3 + (int) BestPlayFrom.Value);

            private static void RefreshBestPerformance()
            {
                ScoreContainer.InvalidateScoreCache();
                SongContainer.InvalidateStarsCache();
                MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
            }

            public ToggleSetting ShowPercentDecimals { get; } =
                new(false, _ => MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial));

            /// <summary>
            /// Master switch for the Section FC feature.
            /// </summary>
            /// <remarks>
            /// When off, no per-section scan runs at the end of a song, nothing is written to the
            /// section tables, and none of the surfaces show: no in-game strip, no score card row,
            /// strip or tag, and no fraction in the Music Library pill. Rows already in the
            /// database are left alone, so turning it back on restores everything that was earned.
            /// <para>
            /// The callback drops the cached section progress and forces the Music Library to
            /// rebuild its views, so a stale fraction cannot survive the toggle.
            /// </para>
            /// </remarks>
            public ToggleSetting TrackSectionCompletion { get; } = new(true, TrackSectionCompletionCallback);

            #endregion

            #region Sound

            public ToggleSetting EnableNormalization { get; } = new(true);
            public VolumeSetting MasterMusicVolume   { get; } = new(0.75f, v => GlobalAudioHandler.SetMasterVolume(v));

            public VolumeSetting GuitarVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Guitar, v));

            public VolumeSetting RhythmVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Rhythm, v));

            public VolumeSetting BassVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Bass, v));

            public VolumeSetting KeysVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Keys, v));

            public VolumeSetting DrumsVolume { get; } =
                new(1f, v =>
                {
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums1, v);
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums2, v);
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums3, v);
                    GlobalAudioHandler.SetVolumeSetting(SongStem.Drums4, v);
                });

            public VolumeSetting VocalsVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Vocals, v));

            public VolumeSetting SongVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Song, v));

            public VolumeSetting CrowdVolume { get; } =
                new(1f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Crowd, v));

            public VolumeSetting SfxVolume { get; } =
                new(0.8f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Sfx, v));

            public VolumeSetting VenueSfxVolume { get; } =
                new(0.8f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.VenueSample, v));

            public VolumeSetting DrumSfxVolume { get; } =
                new(0.8f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.DrumSfx, v));

            public VolumeSetting MetronomeVolume { get; } =
                new(0.5f, v => GlobalAudioHandler.SetVolumeSetting(SongStem.Metronome, v));

            public VolumeSetting PreviewVolume { get; } = new(0.25f);
            public VolumeSetting MusicPlayerVolume { get; } = new(0.15f, MusicPlayerVolumeCallback);
            public VolumeSetting VocalMonitoring { get; } =
                new(0.7f, 1f, VocalMonitoringCallback);

            public VolumeSetting VocalReverb { get; } =
                new(0.25f, 1f, VocalReverbCallback);

            public IntSetting PlaybackBufferLength { get; }
                = new(75, 0, GlobalAudioHandler.MaximumBufferLength,
                    GlobalAudioHandler.SetBufferLength);

            public SettingContainer()
            {
                SyncProvider = new(SyncFolder);
                SyncFolder.EditableWhen = () => !SyncProvider.Value.IsOff;

                MuteOnlyWhenAllPlayersMiss.EditableWhen = () => MuteOnMiss.Value != AudioFxMode.Off;

                // The Star Power path customisations only mean anything while the path is being
                // drawn at all, so they grey out with the master toggle.
                StarPowerPathWhammy.EditableWhen = () => ShowStarPowerPath.Value;
                StarPowerPathColor.EditableWhen = () => ShowStarPowerPath.Value;
                StarPowerPathChipLeadIn.EditableWhen = () => ShowStarPowerPath.Value;
                StarPowerPathChipHold.EditableWhen = () => ShowStarPowerPath.Value;
                StarPowerPathFretGlow.EditableWhen = () => ShowStarPowerPath.Value;
            }

            public SliderSetting MicrophoneSensitivity { get; } = new(2f, -50f, 50f);

            public DropdownSetting<AudioFxMode> MuteOnMiss { get; } = new(AudioFxMode.MultitrackOnly)
            {
                AudioFxMode.Off,
                AudioFxMode.MultitrackOnly,
                AudioFxMode.On
            };

            public ToggleSetting MuteOnlyWhenAllPlayersMiss { get; } = new(false);

            public DropdownSetting<AudioFxMode> UseStarpowerFx { get; } = new(AudioFxMode.On)
            {
                AudioFxMode.Off,
                AudioFxMode.MultitrackOnly,
                AudioFxMode.On
            };

            public ToggleSetting UseCrowdCheering { get; } = new(true);

            public ToggleSetting UseCrowdIdle { get; } = new(true);

            public ToggleSetting UseStarPowerClaps { get; } = new(true);

            public ToggleSetting UsePerformanceClaps { get; } = new(true);

            public ToggleSetting UseVenueSfx { get; } = new(true);

            public ToggleSetting OverstrumAndOverhitSoundEffects { get; } = new(true);

            public ToggleSetting AlwaysOnDrumSFX { get; } = new(false);

            public ToggleSetting UseWhammyFx { get; } = new(true, v => GlobalAudioHandler.UseWhammyFx = v);

            public SliderSetting WhammyPitchShiftAmount { get; } = new(1, 1, 5, v => GlobalAudioHandler.WhammyPitchShiftAmount = v);

            public ToggleSetting UseChipmunkSpeed { get; } = new(false, UseChipmunkSpeedChange);

            public ToggleSetting ApplyVolumesInMusicLibrary { get; } = new(true);

            public ToggleSetting ApplyVolumesInMusicPlayer { get; } = new(false, ApplyVolumesInMusicPlayerChange);

            public ToggleSetting EnableVoxSamples { get; } = new(true);

            public DropdownSetting<MetronomeSample> MetronomeSound { get; }
                = new(MetronomeSample.None, MetronomePreviewCallback)
                {
                    MetronomeSample.None,
                    MetronomeSample.Castanet,
                    MetronomeSample.Clap,
                    MetronomeSample.Party,
                    MetronomeSample.Quartz,
                    MetronomeSample.Sine,
                    MetronomeSample.Square,
                    MetronomeSample.Trashcan
                };

            #endregion

            #region Graphics

            public ToggleSetting VSync            { get; } = new(true, VSyncCallback);
            public IntSetting    FpsCap           { get; } = new(60, 0, onChange: FpsCapCallback);
            public IntSetting    VenueFpsCap      { get; } = new(60, 0);
            public IntSetting    BackgroundFpsCap { get; } = new(10, 0);

            public DropdownSetting<FullScreenMode> FullscreenMode { get; }
                = new(FullScreenMode.FullScreenWindow, FullscreenModeCallback)
                {
#if UNITY_STANDALONE_WIN
                    FullScreenMode.ExclusiveFullScreen,
#elif UNITY_STANDALONE_OSX
                FullScreenMode.MaximizedWindow,
#endif
                    FullScreenMode.FullScreenWindow,
                    FullScreenMode.Windowed,
                };

            public DropdownSetting<QualityMode> VenueRenderingQuality { get; }
                 = new(QualityMode.NativeAA, VenueQualityModeCallback)
                 {
                     QualityMode.NativeAA,
                     QualityMode.UltraQuality,
                     QualityMode.Quality,
                     QualityMode.Balanced,
                     QualityMode.Performance,
                     QualityMode.UltraPerformance
                 };

            public DropdownSetting<VenueAntiAliasingMethod> VenueAntiAliasing { get; }
                 = new(YARG.VenueAntiAliasingMethod.None, VenueAACallback)
                 {
                     YARG.VenueAntiAliasingMethod.None,
                     YARG.VenueAntiAliasingMethod.FXAA,
                     YARG.VenueAntiAliasingMethod.MSAA,
                     YARG.VenueAntiAliasingMethod.TAA,
                 };

            public ToggleSetting VenuePostProcessing { get; } = new(true);
            public ToggleSetting ReduceFlashingLights { get; } = new(false);
            public ResolutionSetting Resolution { get; } = new(ResolutionCallback);
            public ToggleSetting FpsStats { get; } = new(false, FpsCounterCallback);

            public ToggleSetting LowQuality { get; } = new(false, LowQualityCallback);
            public ToggleSetting DisableBloom { get; } = new(false, DisableBloomCallback);
            public ToggleSetting DisableFilmGrain { get; } = new(false, DisableFilmGrainCallback);

            public DropdownSetting<StarPowerHighwayFxMode> StarPowerHighwayFx { get; }
                = new(StarPowerHighwayFxMode.On)
                {
                    StarPowerHighwayFxMode.On,
                    StarPowerHighwayFxMode.Reduced,
                    StarPowerHighwayFxMode.Off
                };

            public SliderSetting SongBackgroundOpacity { get; } = new(1f, 0f, 1f);
            public ToggleSetting StaticVocalsMode { get; } = new(false);
            public ToggleSetting UseThreeLaneLyricsInHarmony { get; } = new(true);
            public ToggleSetting EnableTrackEffects { get; } = new(true);
            public ToggleSetting EnableHighwayAnimation { get; } = new(true);
            public SliderSetting KickBounceMultiplier { get; } = new(1f, 0f, 2f);
            public SliderSetting HighwayTiltMultiplier { get; } = new(0.5f, 0f, 0.85f);

            public ToggleSetting ShowHitWindow { get; } = new(false, ShowHitWindowCallback);
            public ToggleSetting DisableTextNotifications { get; } = new(false);

            public DropdownSetting<NoteStreakFrequencyMode> NoteStreakFrequency { get; }
                = new(NoteStreakFrequencyMode.Frequent)
                {
                    NoteStreakFrequencyMode.Frequent,
                    NoteStreakFrequencyMode.Sparse,
                    NoteStreakFrequencyMode.Disabled
                };

            public DropdownSetting<VocalStreakFrequencyMode> VocalStreakFrequency { get; }
                = new(VocalStreakFrequencyMode.Frequent)
                {
                    VocalStreakFrequencyMode.Frequent,
                    VocalStreakFrequencyMode.Sparse,
                    VocalStreakFrequencyMode.Disabled
                };

            public DropdownSetting<CountdownDisplayMode> CountdownDisplay { get; }
                = new(CountdownDisplayMode.Measures)
                {
                    CountdownDisplayMode.Measures,
                    CountdownDisplayMode.Seconds,
                    CountdownDisplayMode.Disabled
                };

            public DropdownSetting<UnisonDisplaySetting> UnisonDisplay { get; }
                = new(UnisonDisplaySetting.MultiplayerOnly)
                {
                    UnisonDisplaySetting.Always,
                    UnisonDisplaySetting.MultiplayerOnly,
                    UnisonDisplaySetting.Disabled
                };

            public ToggleSetting ShowPlayerNameWhenStartingSong { get; } = new(true);

            public DropdownSetting<LyricDisplayMode> LyricDisplay { get; }
                = new(LyricDisplayMode.Normal)
                {
                    LyricDisplayMode.Normal,
                    LyricDisplayMode.Transparent,
                    LyricDisplayMode.NoBackground,
                    LyricDisplayMode.Disabled
                };

            public ToggleSetting KeepLyricBar { get; } = new(false);

            public DropdownSetting<SongProgressMode> SongTimeOnScoreBox { get; }
                = new(SongProgressMode.CountUpAndTotal)
                {
                    SongProgressMode.None,
                    SongProgressMode.CountUpAndTotal,
                    SongProgressMode.CountDownAndTotal,
                    SongProgressMode.CountUpOnly,
                    SongProgressMode.CountDownOnly,
                    SongProgressMode.TotalOnly
                };

            public ToggleSetting GraphicalProgressOnScoreBox { get; } = new(true);

            public ColorSetting GraphicalSongProgressTint { get; }
                = new ColorSetting(Color.white, false);

            public ToggleSetting KeepSongInfoVisible { get; } = new(false);

            /// <summary>
            /// Shows the per-player section strip above the far end of the highway.
            /// </summary>
            /// <remarks>
            /// Affects the in-game HUD only; section completion is still scanned, recorded, and
            /// shown on the score screen and in the Music Library. A no-op when
            /// <see cref="TrackSectionCompletion"/> is off, since nothing is tracked then.
            /// Read at song start, so flipping it mid-song does nothing until the next run.
            /// </remarks>
            public ToggleSetting ShowSectionStrip { get; } = new(true);

            /// <summary>
            /// Draws a marker on the highway at every note where a perfect run should activate
            /// Star Power.
            /// </summary>
            /// <remarks>
            /// 5-fret guitar and bass only, single player only (band Star Power is coupled across
            /// players, so a per-player path would be wrong), and not with an engine preset that
            /// sets <c>NoStarPowerOverlap</c> (the model does not reproduce its phrase stripping).
            /// The path assumes a full combo, and
            /// either no whammy or full whammy per <see cref="StarPowerPathWhammy"/>. Read at song
            /// start, so flipping it mid-song does nothing until the next run.
            /// </remarks>
            public ToggleSetting ShowStarPowerPath { get; } = new(false);

            /// <summary>
            /// Plans the Star Power path as if every Star Power sustain is whammied from start to
            /// end, instead of not whammied at all.
            /// </summary>
            /// <remarks>
            /// Whammying a sustain inside a Star Power phrase earns meter, and while Star Power is
            /// active it stretches the window, so the two plans can activate in different places.
            /// See <c>docs/sp-path-design.md</c>, "Whammy". Read at song start.
            /// </remarks>
            public ToggleSetting StarPowerPathWhammy { get; } = new(false);

            /// <summary>
            /// The colour the whole Star Power path cue is drawn in: the recoloured activation
            /// note, the highway band, rails, ring and lead-in tick, the strike line glow, and
            /// the HUD chip's border and label.
            /// </summary>
            /// <remarks>
            /// The band's darker body tint is derived from this by dropping the value to about a
            /// third, the way <c>#005400</c> relates to the default <c>#52FF00</c>. Read at song
            /// start, so changing it mid-song does nothing until the next run.
            /// </remarks>
            public ColorSetting StarPowerPathColor { get; }
                = new ColorSetting(new Color(0.32132697f, 1f, 0f, 1f), false);

            /// <summary>
            /// How many seconds before a planned activation the HUD chip appears, at the latest.
            /// </summary>
            /// <remarks>
            /// The chip actually appears at the <i>earlier</i> of the measure line before the
            /// activation and this many seconds before it, capped so a very slow chart cannot
            /// leave it up half the song. Read at song start.
            /// </remarks>
            public SliderSetting StarPowerPathChipLeadIn { get; } = new(3f, 1f, 8f, step: 0.5f);

            /// <summary>
            /// How many seconds the HUD chip lingers past the activation window — a short beat of
            /// confirmation. Read at song start.
            /// </summary>
            public SliderSetting StarPowerPathChipHold { get; } = new(0.75f, 0f, 3f, step: 0.25f);

            /// <summary>
            /// Draws a steady wash over the strike line while a planned activation is due.
            /// </summary>
            /// <remarks>
            /// Never built when <see cref="ReduceFlashingLights"/> is on, whatever this says.
            /// Read at song start.
            /// </remarks>
            public ToggleSetting StarPowerPathFretGlow { get; } = new(true);

            #endregion

            #region File Management

            public void ExportSongsJson()
            {
                SongExport.Export(SongExport.ExportFormat.Json);
            }

            public void ExportSongsText()
            {
                SongExport.Export(SongExport.ExportFormat.Text);
            }


            public void ExportSongsCsv()
            {
                SongExport.Export(SongExport.ExportFormat.Csv);
            }

            public void ExportSongsWeb()
            {
                SongExport.Export(SongExport.ExportFormat.WebBrowser);
            }

            public void CopyCurrentSongTextFilePath()
            {
                GUIUtility.systemCopyBuffer = CurrentSongController.TextFilePath;
            }

            public void CopyCurrentSongJsonFilePath()
            {
                GUIUtility.systemCopyBuffer = CurrentSongController.JsonFilePath;
            }

            public void OpenPersistentDataPath()
            {
                FileExplorerHelper.OpenFolder(PathHelper.PersistentDataPath);
            }

            public void OpenExecutablePath()
            {
                FileExplorerHelper.OpenFolder(PathHelper.ExecutablePath);
            }

            public void RemoveRemoteContent()
            {
                // Pop confirmation dialog
                DialogManager.Instance.ShowConfirmDeleteDialog("Are you sure you want to remove all cached content?\n\nRemote content you access will be redownloaded, possibly causing loading delays.",
                    () =>
                    {
                        var result = Caching.ClearCache();
                        if (!result)
                        {
                            YargLogger.LogWarning("Failed to clear some cached items.");
                        }
                    },
                    "");
            }

            #endregion

            #region Lighting Peripherals
            public ToggleSetting StageKitEnabled  { get; } = new(true, StageKitEnabledCallback);
            public ToggleSetting DMXEnabled       { get; } = new(false, DMXEnabledCallback);
            public ToggleSetting RB3EEnabled      { get; } = new(false, RB3EEnabledCallback);

            public DMXChannelsSetting DMXDimmerChannels { get; } = new(
                new[] { 01, 09, 17, 25, 33, 41, 49, 57 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.DimmerChannels = v; });

            public DMXChannelsSetting DMXRedChannels { get; } = new(
                new[] { 02, 10, 18, 26, 34, 42, 50, 58 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.RedChannels = v; });

            public DMXChannelsSetting DMXGreenChannels { get; } = new(
                new[] { 03, 11, 19, 27, 35, 43, 51, 59 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.GreenChannels = v; });

            public DMXChannelsSetting DMXBlueChannels { get; } = new(
                new[] { 04, 12, 20, 28, 36, 44, 52, 60 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BlueChannels = v; });

            public DMXChannelsSetting DMXYellowChannels { get; } = new(
                new[] { 05, 13, 21, 29, 37, 45, 53, 61 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.YellowChannels = v; });

            public DMXChannelsSetting DMXFogChannels { get; } = new(
                new[] { 06, 14, 22, 30, 38, 46, 54, 62 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.FogChannels = v; });

            public DMXChannelsSetting DMXStrobeChannels { get; } = new(
                new[] { 07, 15, 23, 31, 39, 47, 55, 63 }, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.StrobeChannels = v; });

            public IntSetting DMXCueChangeChannel { get; } =
                new(8, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.CueChangeChannel = v; });

            public IPv4Setting RB3EBroadcastIP { get; } =
                new("255.255.255.255", ip => { if (RB3EHardware.Instance != null) RB3EHardware.Instance.IPAddress = IPAddress.Parse(ip); });

            public IntSetting DMXBeatlineChannel { get; } =
                new(14, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BeatlineChannel = v; });

            public IntSetting DMXBonusEffectChannel { get; } =
                new(15, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BonusEffectChannel = v; });

            public IntSetting DMXKeyframeChannel { get; } =
                new(16, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.KeyframeChannel = v; });

            public IntSetting DMXDrumsChannel { get; } =
                new(22, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.DrumChannel = v; });

            public IntSetting DMXPostProcessingChannel { get; } =
                new(23, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.PostProcessingChannel = v; });

            public IntSetting DMXGuitarChannel { get; } =
                new(24, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.GuitarChannel = v; });

            public IntSetting DMXBassChannel { get; } = new(30, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.BassChannel = v; });

            //NYI
            //public IntSetting DMXPerformerChannel { get; } = new(31, 1, 512);

            public IntSetting DMXKeysChannel { get; } = new(32, 1, 512, v => { if (SacnInterpreter.Instance != null) SacnInterpreter.Instance.KeysChannel = v; });

            public IPv4Setting DMXLocalIP { get; } = new(defaultValue: string.Empty, allowEmpty: true);

            public IntSetting DMXUniverseChannel { get; } = new(1, 1, 65535);

            public IntSetting DMXTargetFPS { get; } = new(44, 10, 60);

            public IntSetting DMXPulseDuration { get; } = new(60, 0, 500);

            public DMXChannelsSetting DMXDimmerValues { get; } = new(new[] { 255, 255, 255, 255, 255, 255, 255, 255 });

            #endregion

            #region Debug and Developer

            public ToggleSetting InputDeviceLogging { get; } = new(false, InputDeviceLoggingCallback);

            public ToggleSetting ShowAdvancedMusicLibraryOptions { get; } = new(false);

            public ToggleSetting ShowAdvancedSettings { get; } = new(false);

            public DropdownSetting<LogLevel> MinimumLogLevel { get; } = new(
#if UNITY_EDITOR
                LogLevel.Debug,
#else
                LogLevel.Info,
#endif
                SetLogLevelCallback
            )
            {
                LogLevel.Trace,
                LogLevel.Debug,
                LogLevel.Info,
                LogLevel.Warning,
                LogLevel.Error,
                // No real need to distinguish these two,
                // they're very important to have in logs regardless
                // LogLevel.Exception,
                // LogLevel.Failure,
            };

            #endregion

            #region Experimental

            public ToggleSetting DataStreamEnable { get; } = new(false, DataStreamEnableCallback );
            public DropdownSetting<BandComboType> BandComboTypeSetting { get; } = new(BandComboType.Off)
            {
                BandComboType.Off,
                BandComboType.Lenient,
                BandComboType.Strict
            };
            public EffectsModeSetting EffectsMode { get; } = new(mode => EffectsModeCallback(mode).Forget());

            public ReverbMode CurrentReverbMode => EffectsMode.Value == YARG.Settings.EffectsMode.Quality
                ? ReverbMode.Quality
                : ReverbMode.Performance;

            public TempoEngine CurrentTempoEngine => EffectsMode.Value == YARG.Settings.EffectsMode.Quality
                ? TempoEngine.YargStretch
                : TempoEngine.BassFx;
            public ToggleSetting SaveScoresWithBots { get; } = new(false);
            public DropdownSetting<OvershellMode> ShowOvershell { get; } = new(OvershellMode.Off)
            {
                OvershellMode.Everywhere,
                OvershellMode.DifficultySelect,
                OvershellMode.Off,
            };
            public SliderSetting FontScaling { get; } = new(0f, 0f, 100f, FontScalingCallback);

            public DropdownSetting<AudioOutputMode> OutputMode { get; } = new(AudioOutputMode.Shared,
                OutputModeCallback)
            {
                AudioOutputMode.Shared,
                AudioOutputMode.Asio,
                AudioOutputMode.WasapiExclusive
            };
            public OutputDeviceSetting OutputDevice { get; } = new("Default", OutputDeviceCallback);
            public OutputBufferSizeSetting AsioBufferSize { get; } = new(0);
            public OutputChannelDefaultSetting OutputChannelDefault { get; } = new(1, OutputChannelDefaultCallback);
            public OutputChannelSetting OutputChannelDrumSfx { get; } = new(-1, OutputChannelDrumSfxCallback);
            public OutputChannelSetting OutputChannelSfx { get; } = new(-1, OutputChannelSfxCallback);
            public OutputChannelSetting OutputChannelVox { get; } = new(-1, OutputChannelVoxCallback);
            public OutputChannelSetting OutputChannelMetronome { get; } = new(-1, OutputChannelMetronomeCallback);

            public CustomCharacterSetting CustomVocalsCharacter { get; } = new(string.Empty, CharacterType.Vocals, CustomCharacterCallback);

            public void RefreshAsioBufferSize()
            {
                AsioBufferSize.UpdateValues();
                if (SettingsMenu.Instance?.gameObject.activeInHierarchy == true)
                {
                    SettingsMenu.Instance.RefreshAndKeepPosition();
                }
            }
            #endregion

            #region Helpers
            private static void ResetChannelSetting(OutputChannelSetting channelSetting, SongStem stem, int defaultValue = -1)
            {
                channelSetting.UpdateValues();

                // Only change value if the current value exceeds the number of available channels on the device
                int currentValue = channelSetting.Value;
                if (currentValue > GlobalAudioHandler.GetOutputChannelCount())
                {
                    channelSetting.Value = defaultValue;
                    SetOutputChannel(channelSetting, stem);
                }

            }

            private static void SetOutputChannel(OutputChannelSetting channelSetting, SongStem stem)
            {
                GlobalAudioHandler.SetOutputChannel(stem, channelSetting.Value == -1 ? Settings.OutputChannelDefault.Value : channelSetting.Value);
            }
            #endregion

            #region Callbacks

            private static void SetLogLevelCallback(LogLevel level)
            {
                YargLogger.MinimumLogLevel = level;
            }

            private static void DiscordRichPresenceCallback(DiscordRichPresenceMode mode)
            {
                // Dispose Discord instance if rich presence is turned off, otherwise try initializing it again
                if (mode == DiscordRichPresenceMode.Hide)
                {
                    DiscordController.Instance?.TryDispose();
                }
                else
                {
                    DiscordController.Instance?.CreateInstance();
                }
            }

            private static void ShowBatteryCallback(bool value)
            {
                // Only show if battery status is reported and has a valid value
                value &= SystemInfo.batteryStatus != BatteryStatus.Unknown &&
                    SystemInfo.batteryLevel is >= 0 and <= 1;
                StatsManager.Instance?.SetShowing(StatsManager.Stat.Battery, value);
            }

            private static void ShowTimeCallback(bool value)
            {
                StatsManager.Instance?.SetShowing(StatsManager.Stat.Time, value);
            }

            private static void MemoryStatsCallback(bool value)
            {
#if UNITY_EDITOR
                // Force in editor
                value = true;
#endif

                StatsManager.Instance?.SetShowing(StatsManager.Stat.Memory, value);
            }

            private static void ShowActivePlayersCallback(bool value)
            {
                StatsManager.Instance?.SetShowing(StatsManager.Stat.ActivePlayers, value);
            }

            private static void ShowActiveBotsCallback(bool value)
            {
                StatsManager.Instance?.SetShowing(StatsManager.Stat.ActiveBots, value);
            }

            private static void ShowRecommendedSongsCallback(bool value)
            {
                if (FiltersMenu.Instance != null && FiltersMenu.Instance.gameObject.activeInHierarchy)
                {
                    // Defer refresh until the filters menu closes to avoid switching navigation schemes.
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                    return;
                }

                var library = Object.FindFirstObjectByType<MusicLibraryMenu>();
                if (library != null)
                {
                    library.RefreshAndReselect();
                }
                else
                {
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                }
            }

            private static void RefreshLibraryFilterCallback(bool value)
            {
                if (FiltersMenu.Instance != null && FiltersMenu.Instance.gameObject.activeInHierarchy)
                {
                    // Defer refresh until the filters menu closes to avoid switching navigation schemes.
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                    return;
                }

                FiltersMenu.RefreshActiveFilterPredicate();
                var library = Object.FindFirstObjectByType<MusicLibraryMenu>();
                if (library != null)
                {
                    library.RefreshAndReselect();
                }
                else
                {
                    MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
                }
            }

            /// <summary>
            /// Clears anything that could keep showing section progress after the feature is
            /// turned off (or keep hiding it after it is turned back on).
            /// </summary>
            /// <remarks>
            /// The fraction in the Music Library pill is read once per <c>SongViewType</c> and
            /// then held on the view, so dropping <c>ScoreContainer</c>'s cache alone is not
            /// enough; the views themselves have to be rebuilt. Settings are only reachable from
            /// the main menu and the pause menu, so the library is always re-enabled afterwards
            /// and picks the queued reload up in <c>OnEnable</c>.
            /// </remarks>
            private static void TrackSectionCompletionCallback(bool value)
            {
                ScoreContainer.InvalidateSectionProgressCache();
                MusicLibraryMenu.SetReload(MusicLibraryReloadState.Partial);
            }

            private static void DataStreamEnableCallback(bool value)
            {
                //To avoid being toggled on twice at start
                if (!IsInitialized)
                {
                    return;
                }
                DataStreamController.Instance?.HandleEnabledChanged(value);
            }

            private static void FontScalingCallback(float value)
            {
                MenuFontScaler.Instance?.SetFontScalePercent(value);
            }

            private static void RB3EEnabledCallback(bool value)
            {
                RB3EHardware.Instance?.HandleEnabledChanged(value);
            }

            private static void StageKitEnabledCallback(bool value)
            {
                //To avoid being toggled on twice at start
                if (!IsInitialized)
                {
                    return;
                }
                StageKitHardware.Instance?.HandleEnabledChanged(value);
            }

            private static void DMXEnabledCallback(bool value)
            {
                SacnHardware.Instance?.HandleEnabledChanged(value);
            }

            private static void VSyncCallback(bool value)
            {
                QualitySettings.vSyncCount = value ? 1 : 0;
            }

            private static void FpsCounterCallback(bool value)
            {
#if UNITY_EDITOR
                // Force in editor
                value = true;
#endif

                StatsManager.Instance?.SetShowing(StatsManager.Stat.FPS, value);
            }

            private static void VenueAACallback(VenueAntiAliasingMethod value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.VenueAntiAliasing = value;
                }
            }

            private static void FpsCapCallback(int value)
            {
                Application.targetFrameRate = value;
            }

            private static void FullscreenModeCallback(FullScreenMode value)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                Screen.fullScreenMode = value;
            }

            private static void VenueQualityModeCallback(QualityMode value)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.VenueRenderScale = 1.0f / GetUpscaleRatioFromQualityMode(value);
                }
            }

            private static void ResolutionCallback(Resolution? value)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                var resolution = value ?? ScreenHelper.GetScreenResolution();
                ScreenHelper.SetResolution(resolution);

                // Make sure to refresh the preview since it'll look stretched if we don't
                SettingsMenu.Instance?.RefreshPreview(true);
            }

            private static void LowQualityCallback(bool value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.LowQuality = value;
                }
            }

            private static void DisableBloomCallback(bool value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.BloomEnabled = !value;
                }
            }

            private static void DisableFilmGrainCallback(bool value)
            {
                if (GraphicsManager.Instance != null)
                {
                    GraphicsManager.Instance.FilmGrainEnabled = !value;
                }
            }

            private static void ShowHitWindowCallback(bool value)
            {
                SettingsMenu.Instance?.RefreshPreview();
            }

            private static void VocalMonitoringCallback(float volume)
            {
                foreach (var player in PlayerContainer.Players)
                {
                    foreach (var mic in player.DeviceInfo.Microphones)
                    {
                        mic.SetMonitoringLevel(volume);
                    }
                }
            }

            private static void VocalReverbCallback(float wet)
            {
                foreach (var player in PlayerContainer.Players)
                {
                    foreach (var mic in player.DeviceInfo.Microphones)
                    {
                        mic.SetReverbLevel(wet);
                    }
                }
            }

            private static async UniTaskVoid EffectsModeCallback(EffectsMode mode)
            {
                if (!IsInitialized)
                {
                    return;
                }

                // This toggle will reinitialize audio which blocks the ui briefly, so flip the toggle first then execute
                await UniTask.WaitForEndOfFrame();
                await UniTask.NextFrame();

                // Abort if the setting was changed again while yielding
                if (mode != Settings.EffectsMode.Value)
                {
                    return;
                }

                BindingsContainer.ReleaseMicrophones();
                try
                {
                    if (!GlobalAudioHandler.ReinitializeOutput())
                    {
                        YargLogger.LogError("Failed to reinitialize audio output after effects mode change");
                        ToastManager.ToastError("Failed to reinitialize audio output after effects mode change.");
                    }
                }
                finally
                {
                    BindingsContainer.ResolveMicrophones();
                }
            }

            private static void MusicPlayerVolumeCallback(float volume)
            {
                HelpBar.Instance?.MusicPlayer.UpdateVolume(volume);
            }

            // private static void WhammyOversampleFactorChange(int value)
            // {
            //     AudioManager.WhammyOversampleFactor = value;
            // }

            private static void UseChipmunkSpeedChange(bool value)
            {
                GlobalAudioHandler.IsChipmunkSpeedup = value;
            }

            private static void ApplyVolumesInMusicPlayerChange(bool value)
            {
                StemSettings.ApplySettings = value;
            }

            private static void InputDeviceLoggingCallback(bool value)
            {
                if (!value) return;

                foreach (var device in InputSystem.devices)
                {
                    YargLogger.LogFormatInfo("Description for device {0}:\n{1}\n", device.displayName,
                        item2: device.description.ToJson());
                }
            }

            private static void OutputDeviceCallback(string name)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                BindingsContainer.ReleaseMicrophones();
                try
                {
                    GlobalAudioHandler.SetOutputDevice(name);
                }
                finally
                {
                    BindingsContainer.ResolveMicrophones();
                }

                string activeDevice = Settings.OutputDevice.Value;
                AudioOutputMode mode = GlobalAudioHandler.GetOutputMode(activeDevice);
                Settings.OutputMode.SetValueWithoutNotify(mode);
                Settings.RememberOutputDevice(mode, activeDevice);

                Settings.AsioBufferSize.UpdateValues();

                ResetChannelSetting(Settings.OutputChannelDefault, SongStem.Master, 1);
                ResetChannelSetting(Settings.OutputChannelDrumSfx, SongStem.DrumSfx);
                ResetChannelSetting(Settings.OutputChannelSfx, SongStem.Sfx);
                ResetChannelSetting(Settings.OutputChannelVox, SongStem.VoxSample);
                ResetChannelSetting(Settings.OutputChannelMetronome, SongStem.Metronome);
                SettingsMenu.Instance?.RefreshAndKeepPosition();
            }

            private static void OutputModeCallback(AudioOutputMode mode)
            {
                if (!IsInitialized)
                {
                    return;
                }

                string currentDevice = Settings.OutputDevice.Value;
                AudioOutputMode currentMode = GlobalAudioHandler.GetOutputMode(currentDevice);
                Settings.RememberOutputDevice(currentMode, currentDevice);
                Settings.OutputDevice.UpdateValues(mode);

                if (currentMode == mode && Settings.OutputDevice.FindAvailable(currentDevice) == currentDevice)
                {
                    SettingsMenu.Instance?.RefreshAndKeepPosition();
                    return;
                }

                string preferred = mode switch
                {
                    AudioOutputMode.Asio => Settings.LastAsioDevice,
                    AudioOutputMode.WasapiExclusive => Settings.LastWasapiDevice,
                    _ => Settings.LastSharedAudioDevice
                };
                string target = Settings.OutputDevice.FindAvailable(preferred);

                if (string.IsNullOrEmpty(target))
                {
                    Settings.OutputMode.SetValueWithoutNotify(currentMode);
                    Settings.OutputDevice.UpdateValues(currentMode);
                    string errorMsg = mode == AudioOutputMode.WasapiExclusive
                        ? "No WASAPI output devices were found."
                        : "No ASIO output devices were found.";
                    ToastManager.ToastError(errorMsg);
                    SettingsMenu.Instance?.RefreshAndKeepPosition();
                    return;
                }

                Settings.OutputDevice.Value = target;
            }

            public void OpenAsioControlPanel()
            {
                if (!IsInitialized || GlobalAudioHandler.GetOutputMode(Settings.OutputDevice.Value) !=
                    AudioOutputMode.Asio)
                {
                    return;
                }

                if (!GlobalAudioHandler.OpenOutputControlPanel())
                {
                    ToastManager.ToastError("Failed to open ASIO control panel.");
                    return;
                }

                if (!GlobalAudioHandler.ReinitializeOutput())
                {
                    ToastManager.ToastError("Failed to reinitialize audio after closing ASIO control panel.");
                    return;
                }

                RefreshAsioBufferSize();
            }

            internal void RememberOutputDevice(AudioOutputMode mode, string name)
            {
                if (mode == AudioOutputMode.Asio)
                {
                    Settings.LastAsioDevice = name;
                }
                else if (mode == AudioOutputMode.WasapiExclusive)
                {
                    Settings.LastWasapiDevice = name;
                }
                else
                {
                    Settings.LastSharedAudioDevice = name;
                }
            }

            private static void OutputChannelDefaultCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                GlobalAudioHandler.SetOutputChannel(SongStem.Master, channelId);

                SetOutputChannel(Settings.OutputChannelDrumSfx, SongStem.DrumSfx);
                SetOutputChannel(Settings.OutputChannelSfx, SongStem.Sfx);
                SetOutputChannel(Settings.OutputChannelVox, SongStem.VoxSample);
                SetOutputChannel(Settings.OutputChannelMetronome, SongStem.Metronome);
            }

            private static void OutputChannelDrumSfxCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelDrumSfx, SongStem.DrumSfx);
            }

            private static void OutputChannelMetronomeCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelMetronome, SongStem.Metronome);
            }

            private static void OutputChannelSfxCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelSfx, SongStem.Sfx);
            }

            private static void OutputChannelVoxCallback(int channelId)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                SetOutputChannel(Settings.OutputChannelVox, SongStem.VoxSample);
            }

            private static void MetronomePreviewCallback(MetronomeSample sample)
            {
                // Unity saves this information automatically
                if (!IsInitialized)
                {
                    return;
                }

                // Only play sound if this isn't the initial settings load to avoid beeping on start up
                if (_previousMetronomeSound != null)
                {
                    _ = metronomePreview(sample);
                }

                _previousMetronomeSound = sample;
            }

            private static async Task metronomePreview(MetronomeSample sample)
            {
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Hi);
                await Task.Delay(200);
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Lo);
                await Task.Delay(200);
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Lo);
                await Task.Delay(200);
                GlobalAudioHandler.PlayMetronomeSoundEffect(sample, MetronomePitch.Lo);
            }

            private static void CustomCharacterCallback(string file)
            {
                // CharacterPreviewBuilder.CharacterFile = file;
                CharacterPreviewBuilder.ChangeCharacter(file);
            }
            #endregion
        }
    }
}
