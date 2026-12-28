using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;
using DiceChaosDisplay.ViewModels;
using DiceChaosDisplay.Views;
using Microsoft.Win32;

namespace DiceChaosDisplay;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private PlayerWindow? _playerWindow;
    private bool _isDmFullscreen;
    private bool _isExitConfirmed;
    private WindowState _prevDmWindowState = WindowState.Normal;
    private WindowStyle _prevDmWindowStyle = WindowStyle.SingleBorderWindow;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        SizeChanged += MainWindow_SizeChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsTouchMode))
        {
            UpdateResponsiveBrandBadge();
        }
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
        _viewModel.SyncOfflineTvViewportSizeFromMonitor();
        UpdateResponsiveBrandBadge();

        GitHubUpdateService.CleanupResidualUpdateFiles();
        if (GitHubUpdateService.ConsumeLastUpdateError() is { } updateErr)
        {
            _viewModel.StatusMessage = $"Previous update did not complete cleanly — check Help → Check for Updates ({updateErr.Split('\n')[0]}).";
        }

        _ = OpenStartupCommandLineFilesAsync();
        _ = RunStartupUpdateCheckAsync();
    }

    private async Task OpenStartupCommandLineFilesAsync()
    {
        try
        {
            var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
            if (args.Length == 0) return;
            await _viewModel.OpenStartupFilesAsync(args);
        }
        catch (Exception ex)
        {
            _viewModel.StatusMessage = $"Could not open startup file: {ex.Message}";
        }
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveBrandBadge();

    private void UpdateResponsiveBrandBadge()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double threshold = _viewModel.IsTouchMode ? 1460.0 : 1340.0;
        BrandBadgeText.Text = w < threshold ? "DICE CHAOS" : "DICE CHAOS DISPLAY";
    }

    private void BrandLogo_Click(object sender, RoutedEventArgs e)
    {
        var prompt = new CampaignPromptDialog(
            title: "Visit Dice Chaos",
            headline: "Open dicechaos.com in your browser?",
            body: "This will open https://dicechaos.com in your default web browser.",
            showSaveOption: false,
            discardButtonLabel: "🌐 Open Website",
            cancelButtonLabel: "Cancel",
            usePositivePrimaryStyle: true)
        {
            Owner = this
        };

        prompt.ShowDialog();
        if (prompt.Choice == CampaignPromptChoice.DiscardAndContinue)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://dicechaos.com") { UseShellExecute = true });
            }
            catch { }
        }
    }

    private async Task RunStartupUpdateCheckAsync()
    {
        try
        {
            await Task.Delay(2500);
            if (!IsLoaded) return;
            await _viewModel.CheckForUpdatesBackgroundAsync();
        }
        catch
        {
            // Never interrupt tabletop startup on offline laptops
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnSystemDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            _viewModel.RefreshMonitors();
            if (_playerWindow is not null && _playerWindow.IsLoaded)
            {
                _playerWindow.ApplyDisplayPlacement(this);
            }
        });
    }

    #region File & Campaign Menu Actions

    private async void NewCampaign_Click(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmUnsavedChangesAsync("starting a new campaign")) return;
        _viewModel.NewCampaign();
    }

    private async void OpenCampaign_Click(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmUnsavedChangesAsync("opening another campaign")) return;

        var dlg = new OpenFileDialog
        {
            Title = "Open Dice Chaos Display Campaign",
            Filter = "Dice Chaos Campaign (*.dicechaos)|*.dicechaos|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            await LoadCampaignSafeAsync(dlg.FileName);
        }
    }

    private void RecentCampaignsMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        _viewModel.RefreshRecentCampaigns();
        RecentCampaignsMenu.Items.Clear();

        if (_viewModel.RecentCampaignFiles.Count == 0)
        {
            RecentCampaignsMenu.Items.Add(new MenuItem { Header = "(No recent campaigns)", IsEnabled = false });
            return;
        }

        foreach (string file in _viewModel.RecentCampaignFiles)
        {
            string captured = file;
            var item = new MenuItem
            {
                Header = Path.GetFileName(captured),
                ToolTip = captured
            };
            item.Click += async (_, _) =>
            {
                if (!await ConfirmUnsavedChangesAsync("opening another campaign")) return;
                await LoadCampaignSafeAsync(captured);
            };
            RecentCampaignsMenu.Items.Add(item);
        }
    }

    private async Task LoadCampaignSafeAsync(string filePath)
    {
        try
        {
            await _viewModel.LoadCampaignAsync(filePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not load campaign:\n{ex.Message}", "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void SaveCampaign_Click(object sender, RoutedEventArgs e)
    {
        await SaveCampaignInteractiveAsync(forceSaveAs: false);
    }

    private async void SaveCampaignAs_Click(object sender, RoutedEventArgs e)
    {
        await SaveCampaignInteractiveAsync(forceSaveAs: true);
    }

    private async Task<bool> SaveCampaignInteractiveAsync(bool forceSaveAs)
    {
        string? path = forceSaveAs ? null : _viewModel.CurrentCampaignFilePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            string safeBaseName = string.Concat(
                (_viewModel.CampaignName ?? "Untitled Campaign")
                    .Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries))
                .Trim();
            if (string.IsNullOrWhiteSpace(safeBaseName)) safeBaseName = "Untitled Campaign";

            var dlg = new SaveFileDialog
            {
                Title = "Save Dice Chaos Display Campaign",
                FileName = $"{safeBaseName}.dicechaos",
                DefaultExt = ".dicechaos",
                Filter = "Dice Chaos Campaign (*.dicechaos)|*.dicechaos"
            };
            if (dlg.ShowDialog(this) != true) return false;
            path = dlg.FileName;
        }

        try
        {
            await _viewModel.SaveCampaignAsync(path);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to save campaign:\n{ex.Message}", "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void ExitMenu_Click(object sender, RoutedEventArgs e) => Close();

    #endregion

    #region Scenes & Stage-and-Push Workflow

    private async void AddScene_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Add .dcvtt Multi-Floor Bundle, Battlemaps, Universal VTT (.dd2vtt/.uvtt), or Video Maps",
            Multiselect = true,
            Filter = "All Supported Maps (*.dcvtt;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.dd2vtt;*.uvtt;*.df2vtt;*.mp4;*.webm;*.mkv)|*.dcvtt;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.dd2vtt;*.uvtt;*.df2vtt;*.mp4;*.webm;*.mkv|Dice Chaos Multi-Floor VTT (*.dcvtt)|*.dcvtt|Static Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|Universal VTT (*.dd2vtt;*.uvtt;*.df2vtt)|*.dd2vtt;*.uvtt;*.df2vtt|Video Maps (*.mp4;*.webm;*.mkv)|*.mp4;*.webm;*.mkv|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
        {
            await _viewModel.AddScenesFromFilesAsync(dlg.FileNames);
        }
    }

    private async void DuplicateStagedScene_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.StagedScene is { } s)
        {
            await _viewModel.DuplicateSceneAsync(s);
        }
    }

    private async void SceneCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SceneViewModel scene })
        {
            bool pushImmediate = e.ClickCount >= 2;
            await _viewModel.SelectAndStageSceneAsync(scene, pushIfFirstOrAuto: pushImmediate);
            e.Handled = true;
        }
    }

    private static SceneViewModel? TryGetSceneFromMenuSender(object sender)
    {
        if (sender is FrameworkElement { DataContext: SceneViewModel direct })
            return direct;
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: SceneViewModel viaTarget } } })
            return viaTarget;
        return null;
    }

    private async void SceneMenu_Push_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetSceneFromMenuSender(sender) is { } scene)
        {
            await _viewModel.SelectAndStageSceneAsync(scene, pushIfFirstOrAuto: true);
        }
    }

    private async void SceneMenu_Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetSceneFromMenuSender(sender) is { } scene)
        {
            await _viewModel.DuplicateSceneAsync(scene);
        }
    }

    private void SceneMenu_MoveLeft_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetSceneFromMenuSender(sender) is { } scene)
            _viewModel.MoveScene(scene, -1);
    }

    private void SceneMenu_MoveRight_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetSceneFromMenuSender(sender) is { } scene)
            _viewModel.MoveScene(scene, +1);
    }

    private async void SceneMenu_ResetFog_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetSceneFromMenuSender(sender) is { } scene)
        {
            await scene.EnsureHydratedAsync();
            _viewModel.HideAllFogForScene(scene);
        }
    }

    private async void RemoveSceneCard_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetSceneFromMenuSender(sender) is { } scene)
        {
            e.Handled = true;
            await _viewModel.RemoveSceneAsync(scene);
        }
    }

    private async void PushToTv_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.PushStagedSceneToTvAsync();
    }

    #endregion

    #region Drag & Drop Files

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        var campaignFile = files.FirstOrDefault(f => Path.GetExtension(f).Equals(".dicechaos", StringComparison.OrdinalIgnoreCase));
        if (campaignFile is not null)
        {
            if (await ConfirmUnsavedChangesAsync("opening that campaign"))
                await LoadCampaignSafeAsync(campaignFile);
            return;
        }

        await _viewModel.AddScenesFromFilesAsync(files);
    }

    #endregion

    #region TV Window, Sync & Pre-Staged Handouts

    private void TogglePlayerWindow_Click(object sender, RoutedEventArgs e) => TogglePlayerWindow();

    public void TogglePlayerWindow()
    {
        if (_playerWindow is not null || _viewModel.IsPlayerWindowOpen)
        {
            ClosePlayerWindow();
        }
        else
        {
            OpenPlayerWindow();
        }
    }

    public void OpenPlayerWindow()
    {
        if (_playerWindow is not null)
        {
            _playerWindow.ApplyDisplayPlacement(this);
            return;
        }

        _viewModel.PrepareForPlayerWindowOpen();

        _playerWindow = new PlayerWindow(_viewModel, this);
        _playerWindow.Closed += (_, _) =>
        {
            _playerWindow = null;
            if (_viewModel.IsPlayerWindowOpen)
            {
                _viewModel.IsPlayerWindowOpen = false;
                _viewModel.StatusMessage = "Player TV Screen turned OFF (press F12 or click 'TV Off' to turn back ON).";
            }
        };

        _viewModel.IsPlayerWindowOpen = true;
        _playerWindow.Show();

        if (_viewModel.IsPlayerWindowPreviewMode)
        {
            _viewModel.StatusMessage = "Player TV opened in Floating Preview (same screen as Dice Chaos Display) — select/connect a 2nd display for fullscreen, or press F12 / Esc to close.";
        }
        else
        {
            if (IsLoaded) Activate();
            _viewModel.StatusMessage = _viewModel.IsTvBlackedOut && !_viewModel.HasLiveTvScene
                ? "Player TV Screen is LIVE (Auto-Blackout engaged for spoiler safety — push a scene or press 'B' to reveal)."
                : "Player TV Screen is LIVE on secondary display (press F12 to toggle OFF).";
        }
    }

    public void ClosePlayerWindow()
    {
        var win = _playerWindow;
        _playerWindow = null;
        _viewModel.IsPlayerWindowOpen = false;

        if (win is not null)
        {
            win.Close();
        }

        _viewModel.StatusMessage = "Player TV Screen turned OFF (press F12 or click 'TV Off' to turn back ON).";
    }

    private void ForceFullscreenSameMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (_playerWindow is not null)
        {
            _playerWindow.ApplyDisplayPlacement(this);
        }
    }

    private void TvMonitor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_playerWindow is not null)
        {
            _playerWindow.ApplyDisplayPlacement(this);
        }
    }

    private void RefreshMonitors_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.RefreshMonitors();
        if (_playerWindow is not null)
        {
            _playerWindow.ApplyDisplayPlacement(this);
        }
    }

    private void CenterTv_Click(object sender, RoutedEventArgs e) => DmViewport.CenterTvAtCursorOrViewCenter();

    private void SetSyncOneInch_Click(object sender, RoutedEventArgs e) => _viewModel.TvProfile.SyncMode = TvSyncMode.PhysicalOneInch;
    private void SetSyncMirror_Click(object sender, RoutedEventArgs e) => _viewModel.TvProfile.SyncMode = TvSyncMode.MirrorDm;
    private void SetSyncIndependent_Click(object sender, RoutedEventArgs e) => _viewModel.TvProfile.SyncMode = TvSyncMode.IndependentTv;

    private void OpenTvRulerCalibration_Click(object sender, RoutedEventArgs e)
    {
        OpenPlayerWindow();
        _viewModel.IsTvCalibrationRulerVisible = true;
        _viewModel.IsRightInspectorExpanded = true;
        InspectorTabControl.SelectedIndex = 3;
        _viewModel.StatusMessage = "Showing 1-Inch Calibration Shapes on TV — adjust slider in the 'TV & 1\"' tab until it matches a physical 1-inch mini base!";
    }

    private async void AddHandouts_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Add Monster, NPC, Letter, or Item Artwork to Handout Gallery",
            Multiselect = true,
            Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            await _viewModel.AddHandoutsFromFilesAsync(dlg.FileNames);
            _viewModel.IsRightInspectorExpanded = true;
        }
    }

    private void ProjectHandoutCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HandoutItemModel item })
        {
            _viewModel.ProjectHandoutItem(item);
        }
    }

    private void RemoveHandoutCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HandoutItemModel item })
        {
            _viewModel.RemoveHandout(item);
        }
    }

    private void ShowAdHocHandout_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Monster, NPC, Item, or Puzzle Artwork for TV Handout",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            _viewModel.ShowAdHocHandoutOnTv(dlg.FileName);
        }
    }

    private void DismissHandout_Click(object sender, RoutedEventArgs e) => _viewModel.DismissHandout();

    private void SetTvRotation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double deg))
        {
            _viewModel.TvProfile.RotationAngle = deg;
        }
    }

    private void SetTvDiagonalPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double diag))
        {
            _viewModel.TvProfile.DiagonalInches = diag;
        }
    }

    private void ApplyRulerCalibration_Click(object sender, RoutedEventArgs e) => _viewModel.ApplyOnTvRulerCalibration();
    private void ResetDiagonalCalibration_Click(object sender, RoutedEventArgs e) => _viewModel.ResetToDiagonalInchesCalibration();

    private void ChooseStandbyImage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose Standby / Splash Screen Image",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp"
        };
        if (dlg.ShowDialog(this) == true)
        {
            _viewModel.SetStandbyImage(dlg.FileName);
        }
    }

    private void ClearStandbyImage_Click(object sender, RoutedEventArgs e) => _viewModel.SetStandbyImage(null);

    #endregion

    #region View, Camera, Focus Mode & Shortcuts Window

    private void ToggleFocusMode_Click(object sender, RoutedEventArgs e) => _viewModel.ToggleFocusMode();

    private void SetPerformanceMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string raw } &&
            Enum.TryParse<Services.PerformanceMode>(raw, ignoreCase: true, out var mode))
        {
            _viewModel.SetPerformanceMode(mode, persist: true);
        }
    }
    private void ToggleRightInspector_Click(object sender, RoutedEventArgs e) => _viewModel.IsRightInspectorExpanded = !_viewModel.IsRightInspectorExpanded;
    private void ToggleSceneStrip_Click(object sender, RoutedEventArgs e) => _viewModel.IsSceneStripExpanded = !_viewModel.IsSceneStripExpanded;

    private void ToggleDmFullscreen_Click(object sender, RoutedEventArgs e) => ToggleDmFullscreen();

    private void ToggleDmFullscreen()
    {
        if (!_isDmFullscreen)
        {
            _prevDmWindowState = WindowState;
            _prevDmWindowStyle = WindowStyle;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
            _isDmFullscreen = true;
        }
        else
        {
            WindowStyle = _prevDmWindowStyle;
            WindowState = _prevDmWindowState;
            _isDmFullscreen = false;
        }
    }

    private void FitMap_Click(object sender, RoutedEventArgs e) => DmViewport.FitDmToCurrentScene();
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => DmViewport.ZoomByStep(1.22);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => DmViewport.ZoomByStep(1.0 / 1.22);
    private void Zoom100_Click(object sender, RoutedEventArgs e) => DmViewport.SetZoomOneToOne();

    private void OpenShortcuts_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ShortcutsWindow { Owner = this };
        dlg.ShowDialog();
    }

    private void OpenPerformanceTips_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ShortcutsWindow(focusPerformanceTips: true) { Owner = this };
        dlg.ShowDialog();
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        await OpenUpdateDialogAndApplyAsync(preloadedRelease: null);
    }

    private async void OpenAvailableUpdate_Click(object sender, RoutedEventArgs e)
    {
        await OpenUpdateDialogAndApplyAsync(preloadedRelease: _viewModel.AvailableUpdateRelease);
    }

    private void OpenGitHubReleases_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(GitHubUpdateService.ReleasesPageUrl) { UseShellExecute = true });
        }
        catch { }
    }

    private async Task OpenUpdateDialogAndApplyAsync(GitHubReleaseInfo? preloadedRelease)
    {
        var dlg = new UpdateDialog(
            includePrereleases: _viewModel.IncludePrereleaseUpdates,
            preloadedRelease: preloadedRelease,
            onIncludeBetaChanged: includeBeta => _viewModel.IncludePrereleaseUpdates = includeBeta)
        {
            Owner = this
        };

        dlg.ShowDialog();

        if (!string.IsNullOrWhiteSpace(dlg.SkippedVersionTag))
        {
            _viewModel.SkipUpdateVersion(dlg.SkippedVersionTag);
            return;
        }

        if (dlg.LastCheckResult?.Status == UpdateCheckStatus.UpdateAvailable)
        {
            _viewModel.AvailableUpdateRelease = dlg.LastCheckResult.AvailableRelease;
        }
        else if (dlg.LastCheckResult?.Status == UpdateCheckStatus.UpToDate)
        {
            _viewModel.AvailableUpdateRelease = null;
        }

        if (dlg.ReadyStagedUpdate is not { } staged)
            return;

        if (GitHubUpdateService.IsRunningFromDevBuildDirectory())
        {
            var devRes = MessageBox.Show(
                this,
                "You appear to be running Dice Chaos Display from a local developer build folder (bin\\Debug or bin\\Release).\n\nOverwrite this build folder with the downloaded GitHub release anyway?",
                "Developer Build Folder Detected",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (devRes != MessageBoxResult.Yes)
                return;
        }

        if (!await ConfirmUnsavedChangesAsync("installing the update and restarting"))
            return;

        try
        {
            GitHubUpdateService.LaunchStagedUpdateInstaller(staged);
            _isExitConfirmed = true;
            Close();
        }
        catch (Win32Exception)
        {
            _viewModel.StatusMessage = "Update installation canceled (administrator permission denied for read-only install folder).";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Could not launch update installer:\n{ex.Message}",
                "Update Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    #endregion

    #region Unified Undo/Redo, Fog, Tactical & Media Handlers

    private void Undo_Click(object sender, RoutedEventArgs e) => _viewModel.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => _viewModel.Redo();
    private void RevealAll_Click(object sender, RoutedEventArgs e) => _viewModel.RevealAllFog();
    private void RevealExteriorFog_Click(object sender, RoutedEventArgs e) => _viewModel.RevealExteriorFog();
    private void HideAll_Click(object sender, RoutedEventArgs e) => _viewModel.HideAllFog();

    private void ClearPencil_Click(object sender, RoutedEventArgs e) => _viewModel.ClearPencilDrawings();
    private void ClearAllAoes_Click(object sender, RoutedEventArgs e) => _viewModel.ClearAllAoes();
    private void ClearAllTokens_Click(object sender, RoutedEventArgs e) => _viewModel.ClearAllTokens();
    private void ClearAllRooms_Click(object sender, RoutedEventArgs e) => _viewModel.ClearAllRooms();
    private void ClearAllDmPins_Click(object sender, RoutedEventArgs e) => _viewModel.ClearAllDmPins();

    private void ActivateRoomPrep_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveTool = DmToolMode.RoomPrep;
        _viewModel.StatusMessage = "Room Prep Mode: Click around a room's corners, then Double-Click, Right-Click, or press Enter to save a 1-click room!";
    }

    private void ToggleRoomItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FogRoomRegion room } && _viewModel.StagedScene is not null)
        {
            _viewModel.StagedScene.ToggleRoomReveal(room, _viewModel.FogFeatherSoftness);
            _viewModel.HasUnsavedChanges = true;
            _viewModel.NotifyUndoRedoChanged();
        }
    }

    private void FocusRoomItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FogRoomRegion room })
        {
            Point c = new(room.Centroid.X, room.Centroid.Y);
            _viewModel.DmCamera = _viewModel.DmCamera with { CenterMapX = c.X, CenterMapY = c.Y };
            _viewModel.CenterTvAtMapPoint(c);
        }
    }

    private void DeleteRoomItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FogRoomRegion room })
        {
            _viewModel.DeleteRoom(room);
        }
    }

    private void SetPencilColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hex })
            _viewModel.PencilColorHex = hex;
    }

    private void ConditionPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string preset })
        {
            _viewModel.ApplyConditionPreset(preset);
            _viewModel.ActiveTool = DmToolMode.PlaceToken;
        }
    }

    private void SetTokenSize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double size))
        {
            _viewModel.NewTokenSizeCells = size;
            if (_viewModel.SelectedToken is not null) _viewModel.SelectedToken.SizeCells = size;
            _viewModel.ActiveTool = DmToolMode.PlaceToken;
        }
    }

    private void SetTokenAura_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double aura))
        {
            _viewModel.NewTokenAuraFeet = aura;
            if (_viewModel.SelectedToken is not null) _viewModel.SelectedToken.AuraRadiusFeet = aura;
        }
    }

    private void SetAoeSize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double ft))
        {
            _viewModel.NewAoeSizeFeet = ft;
            _viewModel.ActiveTool = DmToolMode.PlaceAoe;
        }
    }

    private void SetAoeColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hex })
        {
            _viewModel.NewAoeColorHex = hex;
            if (_viewModel.SelectedAoeTemplate is not null)
            {
                _viewModel.SelectedAoeTemplate.ColorHex = hex;
            }
        }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e) => _viewModel.DeleteSelectedElement();

    private async void DcvttFloorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DcvttFloorRuntime floor })
        {
            await _viewModel.SelectDcvttFloorAsync(floor);
        }
    }

    private void CopyReadAloud_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedDmPin is { HasReadAloud: true } pin)
        {
            Clipboard.SetText(pin.ReadAloud);
            _viewModel.StatusMessage = $"Copied Read-Aloud box text from {pin.Code} '{pin.Title}'.";
        }
    }

    private async void WikiLinkChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WikiLinkChip chip })
        {
            await _viewModel.JumpToWikiLinkTargetAsync(chip.Target);
        }
    }

    private async void WorldLabelJump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DcvttWorldLabel label })
        {
            await _viewModel.JumpToWorldLabelAsync(label);
        }
    }

    private async void WorldSubMapPinJump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DcvttSubMapPin subPin })
        {
            await _viewModel.JumpToWorldSubMapPinAsync(subPin);
        }
    }

    private void UnblackoutTv_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsTvBlackedOut = false;
    }

    private void EnableLosFog_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.StagedScene is { IsDcvttScene: true } scene)
        {
            scene.UseDynamicLosFog = true;
            _viewModel.StatusMessage = "Dynamic Line-of-Sight Fog enabled — lit rooms & open doorways revealed on TV.";
        }
    }

    private void SelectFogBrush_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveTool = DmToolMode.FogBrush;
        _viewModel.FogOperation = FogPaintOperation.Reveal;
        _viewModel.StatusMessage = "Fog Brush active — Left-drag on the map to reveal rooms for Player TV.";
    }

    private void SelectToolTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<DmToolMode>(tag, out var mode))
        {
            _viewModel.ActiveTool = mode;
        }
    }

    private void OpenAllFloorDoors_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.StagedScene is { } scene)
        {
            _viewModel.SetAllFloorPortalsClosed(scene, closed: false);
        }
    }

    private void CloseAllFloorDoors_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.StagedScene is { } scene)
        {
            _viewModel.SetAllFloorPortalsClosed(scene, closed: true);
        }
    }

    private void ToggleFlrRailCollapsed_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsFlrRailCollapsed = !_viewModel.IsFlrRailCollapsed;
    }

    private void JumpToTvCalibrationTab_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsRightInspectorExpanded = true;
        InspectorTabControl.SelectedIndex = 3; // "TV & 1\"" tab
    }

    private void BrushSizeStep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double factor))
        {
            _viewModel.NudgeFogBrushRadius(factor);
        }
    }

    private void RotateAoeStep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double deltaDeg))
        {
            _viewModel.RotateSelectedAoeBy(deltaDeg);
        }
    }

    private void TokenPresetsMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor) return;

        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom
        };

        foreach (var (key, label) in new[]
        {
            ("GlowOnly", "◯ Glow Only (No Label)"),
            ("Concentrating", "● Concentrating (Cyan)"),
            ("Bloodied", "● Bloodied (Crimson)"),
            ("Blessed", "● Blessed (Gold)"),
            ("Hexed", "● Hexed / Hunter's Mark (Purple)"),
            ("Poisoned", "● Poisoned (Emerald)"),
            ("Prone", "● Prone (Amber)"),
            ("Aura10", "◎ 10ft Aura (Gold)"),
            ("Aura15", "◎ 15ft Spirit Aura (Aqua)")
        })
        {
            string captured = key;
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                _viewModel.ApplyConditionPreset(captured);
                _viewModel.ActiveTool = DmToolMode.PlaceToken;
            };
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void SceneCardMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement btn) return;
        DependencyObject? cur = btn;
        while (cur is not null)
        {
            if (cur is FrameworkElement { ContextMenu: { } ctx } card)
            {
                ctx.DataContext = card.DataContext;
                ctx.PlacementTarget = btn;
                ctx.Placement = PlacementMode.Top;
                ctx.IsOpen = true;
                e.Handled = true;
                return;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
    }

    private void FinishPolygonDraft_Click(object sender, RoutedEventArgs e) => _viewModel.TriggerFinishPolygonDraft();
    private void UndoPolygonPoint_Click(object sender, RoutedEventArgs e) => _viewModel.TriggerUndoPolygonDraftPoint();
    private void CancelPolygonDraft_Click(object sender, RoutedEventArgs e) => _viewModel.TriggerCancelPolygonDraft();

    private async void StepFloorUp_Click(object sender, RoutedEventArgs e) => await _viewModel.StepActiveFloorAsync(+1);
    private async void StepFloorDown_Click(object sender, RoutedEventArgs e) => await _viewModel.StepActiveFloorAsync(-1);

    private void Start3x3GridAlign_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveTool = DmToolMode.GridAlign3x3;
        _viewModel.StatusMessage = "3×3 Grid Matcher: Drag the White Top-Left handle to an intersection, then drag the Gold Bottom-Right handle over 3×3 squares!";
    }

    private void DoneGridAlign_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveTool = DmToolMode.PanSelect;
    }

    private void NudgeGridPpc_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.StagedScene is null) return;
        if (sender is FrameworkElement { Tag: string s } && double.TryParse(s, CultureInfo.InvariantCulture, out double delta))
        {
            _viewModel.StagedScene.Grid.PixelsPerCell += delta;
            _viewModel.HasUnsavedChanges = true;
            if (_viewModel.TvProfile.SyncMode == TvSyncMode.PhysicalOneInch)
                _viewModel.UpdateTvCameraSync();
        }
    }

    private void SetGridColor_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.StagedScene is not null && sender is FrameworkElement { Tag: string hex })
        {
            _viewModel.StagedScene.Grid.ColorHex = hex;
            _viewModel.HasUnsavedChanges = true;
        }
    }

    private void ToggleVideoPlayPause_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.StagedScene?.VideoInstance?.TogglePlayPause();
    }

    private void VideoAudioChanged_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.StagedScene?.VideoInstance is { } vid)
        {
            vid.SetAudio(_viewModel.StagedScene.Model.IsVideoMuted, _viewModel.StagedScene.Model.VideoVolume);
        }
    }

    private void VideoVolumeSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_viewModel?.StagedScene?.VideoInstance is { } vid)
        {
            vid.SetAudio(_viewModel.StagedScene.Model.IsVideoMuted, _viewModel.StagedScene.Model.VideoVolume);
        }
    }

    #endregion

    #region Global Keyboard Shortcuts & Exit Prompt

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F12 && Keyboard.Modifiers == ModifierKeys.None)
        {
            TogglePlayerWindow();
            e.Handled = true;
            return;
        }

        // Do not hijack single-key shortcuts while typing in a TextBox!
        if (Keyboard.FocusedElement is TextBox)
        {
            if (e.Key == Key.Escape)
            {
                DmViewport.Focus();
                e.Handled = true;
            }
            return;
        }

        ModifierKeys mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) != 0)
        {
            bool shift = (mods & ModifierKeys.Shift) != 0;
            switch (e.Key)
            {
                case Key.Z:
                    if (shift) _viewModel.Redo();
                    else _viewModel.Undo();
                    e.Handled = true;
                    break;
                case Key.Y:
                    _viewModel.Redo();
                    e.Handled = true;
                    break;
                case Key.S:
                    e.Handled = true;
                    await SaveCampaignInteractiveAsync(forceSaveAs: shift);
                    break;
                case Key.N:
                    e.Handled = true;
                    NewCampaign_Click(this, new RoutedEventArgs());
                    break;
                case Key.O:
                    e.Handled = true;
                    OpenCampaign_Click(this, new RoutedEventArgs());
                    break;
                case Key.I:
                    e.Handled = true;
                    AddScene_Click(this, new RoutedEventArgs());
                    break;
                case Key.Enter:
                    e.Handled = true;
                    PushToTv_Click(this, new RoutedEventArgs());
                    break;
                case Key.D0:
                case Key.NumPad0:
                    e.Handled = true;
                    DmViewport.SetZoomOneToOne();
                    break;
            }
            return;
        }

        if (mods == ModifierKeys.None)
        {
            switch (e.Key)
            {
                case Key.D1: _viewModel.ActiveTool = DmToolMode.PanSelect; e.Handled = true; break;
                case Key.D2: _viewModel.ActiveTool = DmToolMode.FogBrush; e.Handled = true; break;
                case Key.D3: _viewModel.ActiveTool = DmToolMode.FogBox; e.Handled = true; break;
                case Key.D4: _viewModel.ActiveTool = DmToolMode.FogPolygon; e.Handled = true; break;
                case Key.D5: _viewModel.ActiveTool = DmToolMode.RoomPrep; e.Handled = true; break;
                case Key.D6: _viewModel.ActiveTool = DmToolMode.GridAlign3x3; e.Handled = true; break;
                case Key.D7: _viewModel.ActiveTool = DmToolMode.Pencil; e.Handled = true; break;
                case Key.D8: _viewModel.ActiveTool = DmToolMode.Ping; e.Handled = true; break;
                case Key.D9: _viewModel.ActiveTool = DmToolMode.Ruler; e.Handled = true; break;
                case Key.A: _viewModel.ActiveTool = DmToolMode.PlaceAoe; e.Handled = true; break;
                case Key.T: _viewModel.ActiveTool = DmToolMode.PlaceToken; e.Handled = true; break;
                case Key.N: _viewModel.ActiveTool = DmToolMode.PlaceDmPin; e.Handled = true; break;
                case Key.B: _viewModel.IsTvBlackedOut = !_viewModel.IsTvBlackedOut; e.Handled = true; break;
                case Key.C: DmViewport.CenterTvAtCursorOrViewCenter(); e.Handled = true; break;
                case Key.F: DmViewport.FitDmToCurrentScene(); e.Handled = true; break;
                case Key.Tab: _viewModel.ToggleFocusMode(); e.Handled = true; break;
                case Key.F1: OpenShortcuts_Click(this, new RoutedEventArgs()); e.Handled = true; break;
                case Key.F11: ToggleDmFullscreen(); e.Handled = true; break;
                case Key.PageUp:
                    if (_viewModel.StagedScene?.IsMultiFloor == true)
                    {
                        e.Handled = true;
                        await _viewModel.StepActiveFloorAsync(+1);
                    }
                    break;
                case Key.PageDown:
                    if (_viewModel.StagedScene?.IsMultiFloor == true)
                    {
                        e.Handled = true;
                        await _viewModel.StepActiveFloorAsync(-1);
                    }
                    break;
            }
        }
    }

    private async Task<bool> ConfirmUnsavedChangesAsync(string actionDescription)
    {
        if (!_viewModel.HasUnsavedChanges) return true;

        string name = string.IsNullOrWhiteSpace(_viewModel.CampaignName)
            ? "Untitled Campaign"
            : _viewModel.CampaignName;

        var dialog = new CampaignPromptDialog(
            title: "Unsaved Campaign Changes",
            headline: $"Save changes to '{name}'?",
            body: $"You have unsaved campaign changes. Save your campaign before {actionDescription}?",
            showSaveOption: true,
            saveButtonLabel: "💾 Save First",
            discardButtonLabel: "Don't Save",
            cancelButtonLabel: "Cancel")
        {
            Owner = this
        };

        dialog.ShowDialog();

        return dialog.Choice switch
        {
            CampaignPromptChoice.SaveAndContinue => await SaveCampaignInteractiveAsync(forceSaveAs: false),
            CampaignPromptChoice.DiscardAndContinue => true,
            _ => false
        };
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (!_isExitConfirmed)
        {
            string tvSuffix = _viewModel.IsPlayerWindowOpen
                ? " This will also turn off the Player TV display."
                : "";

            CampaignPromptDialog dialog;
            if (_viewModel.HasUnsavedChanges)
            {
                string name = string.IsNullOrWhiteSpace(_viewModel.CampaignName)
                    ? "Untitled Campaign"
                    : _viewModel.CampaignName;

                dialog = new CampaignPromptDialog(
                    title: "Confirm Exit",
                    headline: $"Save changes to '{name}' before exiting?",
                    body: $"You have unsaved campaign changes (fog progress, doors, pins, or scenes).{tvSuffix}",
                    showSaveOption: true,
                    saveButtonLabel: "💾 Save & Exit",
                    discardButtonLabel: "Exit Without Saving",
                    cancelButtonLabel: "Cancel")
                {
                    Owner = this
                };
            }
            else
            {
                dialog = new CampaignPromptDialog(
                    title: "Confirm Exit",
                    headline: "Exit Dice Chaos Display?",
                    body: _viewModel.IsPlayerWindowOpen
                        ? "This will close Dice Chaos Display and turn off the Player TV display."
                        : "Are you sure you want to exit Dice Chaos Display?",
                    showSaveOption: false,
                    discardButtonLabel: "Exit Dice Chaos Display",
                    cancelButtonLabel: "Cancel")
                {
                    Owner = this
                };
            }

            dialog.ShowDialog();

            if (dialog.Choice == CampaignPromptChoice.Cancel)
            {
                e.Cancel = true;
                return;
            }

            if (dialog.Choice == CampaignPromptChoice.SaveAndContinue)
            {
                // Cancel synchronous close, complete async save safely on UI thread, then re-close if saved!
                e.Cancel = true;
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    if (await SaveCampaignInteractiveAsync(forceSaveAs: false))
                    {
                        _isExitConfirmed = true;
                        Close();
                    }
                });
                return;
            }

            _isExitConfirmed = true;
        }

        ClosePlayerWindow();
        _viewModel.Dispose();
        Application.Current.Shutdown();
    }

    #endregion
}
