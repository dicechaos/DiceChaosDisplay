using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using DiceChaosDisplay.Services;
using DiceChaosDisplay.ViewModels;

namespace DiceChaosDisplay;

public partial class PlayerWindow : Window
{
    private readonly MainViewModel _viewModel;
    private Window? _dmOwnerWindow;

    public PlayerWindow(MainViewModel viewModel, Window? dmOwnerWindow = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _dmOwnerWindow = dmOwnerWindow;
        DataContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ConfigureInitialChromeBeforeShow();
        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) =>
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            TvViewport.DetachViewModel();
            DataContext = null;
        };
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.PlayerPreviewWindowTitle) && _viewModel.IsPlayerWindowPreviewMode)
        {
            Title = _viewModel.PlayerPreviewWindowTitle;
        }
    }

    private MonitorDescriptor? ResolveTargetMonitor() =>
        _viewModel.SelectedTvMonitor
        ?? DisplayCalibrationService.SelectTargetTvMonitor(_viewModel.TvProfile.PreferredMonitorDeviceName);

    private bool ShouldUseFloatingPreview(MonitorDescriptor? target) =>
        !_viewModel.ForceFullscreenOnSameMonitor
        && DisplayCalibrationService.IsSameMonitorAsWindow(_dmOwnerWindow, target);

    private void ConfigureInitialChromeBeforeShow()
    {
        var target = ResolveTargetMonitor();
        bool preview = ShouldUseFloatingPreview(target);
        _viewModel.IsPlayerWindowPreviewMode = preview;

        if (preview)
        {
            ShowActivated = true;
            ShowInTaskbar = true;
            Title = _viewModel.PlayerPreviewWindowTitle;
            DisplayCalibrationService.PositionFloatingPreviewWindowOnMonitor(this, target);
        }
        else
        {
            // Keep keyboard focus on MainWindow when launching borderless on a secondary TV!
            ShowActivated = false;
            ShowInTaskbar = false;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Title = "Dice Chaos Display — Player TV";
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ApplyDisplayPlacement(_dmOwnerWindow);
    }

    public void MoveToTargetMonitor() => ApplyDisplayPlacement(_dmOwnerWindow);

    public void ApplyDisplayPlacement(Window? dmOwnerWindow)
    {
        if (dmOwnerWindow is not null)
            _dmOwnerWindow = dmOwnerWindow;

        var target = ResolveTargetMonitor();
        bool preview = ShouldUseFloatingPreview(target);
        _viewModel.IsPlayerWindowPreviewMode = preview;

        if (preview)
        {
            Title = _viewModel.PlayerPreviewWindowTitle;
            if (!ShowInTaskbar)
                ShowInTaskbar = true;

            DisplayCalibrationService.PositionFloatingPreviewWindowOnMonitor(this, target);
        }
        else
        {
            Title = "Dice Chaos Display — Player TV";
            if (ShowInTaskbar)
                ShowInTaskbar = false;

            if (target is not null)
            {
                DisplayCalibrationService.PositionBorderlessWindowOnMonitor(this, target);
            }
            else
            {
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F12)
        {
            e.Handled = true;
            var ownerToFocus = _dmOwnerWindow;
            Close();
            ownerToFocus?.Activate();
            return;
        }

        if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _viewModel.IsTvBlackedOut = !_viewModel.IsTvBlackedOut;
        }
    }
}
