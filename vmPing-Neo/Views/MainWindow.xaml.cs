using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using vmPing.Configuration;
using vmPing.Controls;
using vmPing.Interop;
using vmPing.Models;
using vmPing.Probes;
using vmPing.Properties;
using vmPing.Services;

namespace vmPing.Views
{
    public partial class MainWindow : Window
    {
        private const int GridMatrixSize = 8;

        private readonly ObservableCollection<Probe> _probes = new ObservableCollection<Probe>();
        private readonly ObservableCollection<Probe> _visibleProbes = new ObservableCollection<Probe>();
        private readonly List<List<Probe>> _pages = new List<List<Probe>>();
        private readonly List<List<CameraFeed>> _cameraPages = new List<List<CameraFeed>>();
        private readonly CameraMonitorService _cameraMonitorService;
        private bool _isManualCameraView;
        private int _manualCameraPageIndex;
        private System.Windows.Forms.NotifyIcon _notifyIcon;
        private bool _isHiddenToTray;
        private TextBox _probeTypeMenuHostname;
        private string _loadedFavoriteTitle;
        private object _dragHandle;
        private Point _dragStartPoint;
        private Probe _draggedProbe;
        private bool _isFullScreen;
        private WindowState _preFullScreenWindowState;
        private WindowStyle _preFullScreenWindowStyle;
        private ResizeMode _preFullScreenResizeMode;
        private Rect _preFullScreenBounds;
        private bool _isUpdatingZoomSlider;
        private bool _isUpdatingGridControls;
        private readonly DispatcherTimer _statusBarTimer;
        private readonly DispatcherTimer _pageRotationTimer;
        private readonly Border[,] _gridMatrixCells = new Border[GridMatrixSize, GridMatrixSize];
        private int _currentPageIndex;
        private int _totalPages = 1;
        private bool _isRotationPausedByUser;
        private int _hoverGridCols;
        private int _hoverGridRows;
        private CancellationTokenSource _favoriteLoadCts;

        public static readonly DependencyProperty IsDownPulseEnabledProperty =
            DependencyProperty.Register(
                nameof(IsDownPulseEnabled),
                typeof(bool),
                typeof(MainWindow),
                new PropertyMetadata(true));

        public bool IsDownPulseEnabled
        {
            get => (bool)GetValue(IsDownPulseEnabledProperty);
            set => SetValue(IsDownPulseEnabledProperty, value);
        }

        public static readonly DependencyProperty UiZoomScaleProperty =
            DependencyProperty.Register(
                nameof(UiZoomScale),
                typeof(double),
                typeof(MainWindow),
                new PropertyMetadata(1.0));

        public double UiZoomScale
        {
            get => (double)GetValue(UiZoomScaleProperty);
            set => SetValue(UiZoomScaleProperty, value);
        }

        public static readonly DependencyProperty IsIndividualStartStopVisibleProperty =
            DependencyProperty.Register(
                nameof(IsIndividualStartStopVisible),
                typeof(bool),
                typeof(MainWindow),
                new PropertyMetadata(false));

        public bool IsIndividualStartStopVisible
        {
            get => (bool)GetValue(IsIndividualStartStopVisibleProperty);
            set => SetValue(IsIndividualStartStopVisibleProperty, value);
        }

        public static readonly DependencyProperty PageGridRowsProperty =
            DependencyProperty.Register(
                nameof(PageGridRows),
                typeof(int),
                typeof(MainWindow),
                new PropertyMetadata(0));

        public int PageGridRows
        {
            get => (int)GetValue(PageGridRowsProperty);
            set => SetValue(PageGridRowsProperty, value);
        }

        public static readonly DependencyProperty CategoryHeaderStyleProperty =
            DependencyProperty.Register(
                nameof(CategoryHeaderStyle),
                typeof(CategoryHeaderStyle),
                typeof(MainWindow),
                new PropertyMetadata(CategoryHeaderStyle.Banner));

        public CategoryHeaderStyle CategoryHeaderStyle
        {
            get => (CategoryHeaderStyle)GetValue(CategoryHeaderStyleProperty);
            set => SetValue(CategoryHeaderStyleProperty, value);
        }

        public static readonly RoutedCommand OptionsCommand = new RoutedCommand();
        public static readonly RoutedCommand StartStopCommand = new RoutedCommand();
        public static readonly RoutedCommand HelpCommand = new RoutedCommand();
        public static readonly RoutedCommand NewInstanceCommand = new RoutedCommand();
        public static readonly RoutedCommand TracerouteCommand = new RoutedCommand();
        public static readonly RoutedCommand FloodHostCommand = new RoutedCommand();
        public static readonly RoutedCommand AddProbeCommand = new RoutedCommand();
        public static readonly RoutedCommand MultiInputCommand = new RoutedCommand();
        public static readonly RoutedCommand StatusHistoryCommand = new RoutedCommand();
        public static readonly RoutedCommand FullScreenCommand = new RoutedCommand();
        public static readonly RoutedCommand SilenceAlarmCommand = new RoutedCommand();
        public static readonly RoutedCommand ZoomInCommand = new RoutedCommand();
        public static readonly RoutedCommand ZoomOutCommand = new RoutedCommand();
        public static readonly RoutedCommand ZoomResetCommand = new RoutedCommand();
        public static readonly RoutedCommand NextPageCommand = new RoutedCommand();
        public static readonly RoutedCommand PrevPageCommand = new RoutedCommand();
        public static readonly RoutedCommand TogglePageRotationCommand = new RoutedCommand();

        public MainWindow()
        {
            InitializeComponent();
            InitializeGridMatrix();
            _cameraMonitorService = new CameraMonitorService(Dispatcher);
            _cameraMonitorService.FeedStatusChanged += CameraMonitorService_FeedStatusChanged;
            ThemeManager.RegisterWindow(this);
            ThemeManager.ThemeChanged += (sender, e) =>
            {
                RefreshProbeColors();
                RefreshProbeSpacing();
                RefreshQuickThemeMenu();
                RefreshAlarmMenu();
                RefreshGridPanelVisuals();
                RefreshPaginationStatusBar();
                RefreshNocStatusBar();
            };
            DownAlertManager.StateChanged += DownAlertManager_StateChanged;
            DownAlertManager.ProbeWentDown += DownAlertManager_ProbeWentDown;
            DownAlertManager.CameraWentDown += DownAlertManager_CameraWentDown;
            ProbeTypeMenu.CustomPopupPlacementCallback = PlaceProbeTypeMenu;

            _statusBarTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _statusBarTimer.Tick += (sender, e) => RefreshNocStatusBar();

            _pageRotationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(15)
            };
            _pageRotationTimer.Tick += PageRotationTimer_Tick;

            InitializeApplication();
            _statusBarTimer.Start();
            RefreshNocStatusBar();
        }

        private void InitializeApplication()
        {
            InitializeCommandBindings();
            ConfigFile.EnsureInitialized(showErrorDialog: false);
            ConfigFile.Load();
            LoadFavorites();
            LoadAliases();
            SyncCamerasFromConfiguration();
            ThemeManager.SetMode(ApplicationOptions.Theme);
            ApplyStartupWindowPlacement();
            RefreshTrayIcon();

            // Set before the window is shown, so it opens minimized instead of appearing first.
            if (CommandLine.HasMinimizedArgument() || ShouldStartMinimized())
            {
                WindowState = WindowState.Minimized;
            }
            RefreshGuiState();

            // Set items source for main GUI ItemsControl (shows either all probes or the active page).
            ProbeItemsControl.ItemsSource = _visibleProbes;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Set initial ColumnCount slider value without triggering premature layout rebuilds.
            SetColumnCountSliderSilently(ApplicationOptions.InitialColumnCount > 0
                ? ApplicationOptions.InitialColumnCount
                : 2);

            // Parse command line arguments. Get any host addresses entered on command line.
            List<string> cliHosts = CommandLine.ParseArguments();

            // Add initial probes.
            if (cliHosts.Count > 0)
            {
                bool showOverlay = cliHosts.Count >= 8;
                await LoadHostListAsync(
                    title: "Carregando hosts...",
                    hostLines: cliHosts,
                    columnCount: (int)ColumnCount.Value,
                    favoriteTitle: null,
                    showOverlay: showOverlay);
            }
            else
            {
                bool startWithFavorite = ApplicationOptions.InitialStartMode == StartMode.Favorite
                    && !string.IsNullOrWhiteSpace(ApplicationOptions.InitialFavorite);

                if (startWithFavorite)
                {
                    await LoadFavoriteAsync(ApplicationOptions.InitialFavorite, showOverlay: true);
                }
                else
                {
                    // No addresses entered on the command line.
                    // Add initial blank probes.
                    AddProbe(
                        (ApplicationOptions.InitialProbeCount > 0)
                            ? ApplicationOptions.InitialProbeCount
                            : 2);

                    if (ApplicationOptions.InitialStartMode == StartMode.MultiInput)
                    {
                        RefreshColumnCount();
                        MultiInputWindowExecute(null, null);
                    }
                    else
                    {
                        RefreshColumnCount();
                        RefreshResponsiveCardLayout();
                    }
                }
            }

            if (CommandLine.HasFullScreenArgument() && WindowState != WindowState.Minimized)
            {
                EnterFullScreen();
            }

            // Started minimized with minimize to tray on: move to the tray now that the window exists.
            if (WindowState == WindowState.Minimized && ApplicationOptions.IsMinimizeToTrayEnabled)
            {
                HideToTray();
            }
        }

        private void SetColumnCountSliderSilently(int value)
        {
            if (ColumnCount == null)
            {
                return;
            }

            double clamped = Math.Max(ColumnCount.Minimum, Math.Min(ColumnCount.Maximum, value));
            _isUpdatingGridControls = true;
            try
            {
                ColumnCount.Value = clamped;
            }
            finally
            {
                _isUpdatingGridControls = false;
            }
        }

        private Storyboard GetLoadingRadarStoryboard()
        {
            return StartupLoadingOverlay?.Resources["LoadingRadarStoryboard"] as Storyboard;
        }

        private void ShowLoadingOverlay(string title, string subtitle, string counterText, double percent = 0)
        {
            if (StartupLoadingOverlay == null)
            {
                return;
            }

            StartupLoadingOverlay.BeginAnimation(OpacityProperty, null);
            LoadingCardScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            LoadingCardScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            LoadingCardTranslateTransform.BeginAnimation(TranslateTransform.YProperty, null);
            LoadingProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);

            LoadingOverlayTitle.Text = title;
            LoadingOverlaySubtitle.Text = subtitle;
            LoadingOverlayCounterText.Text = counterText;
            double clamped = Math.Max(0, Math.Min(100, percent));
            LoadingProgressScale.ScaleX = clamped / 100.0;
            LoadingOverlayPercentText.Text = $"{(int)Math.Round(clamped)}%";

            StartupLoadingOverlay.Visibility = Visibility.Visible;

            // Smooth entrance: backdrop fades in while card glides gently up and scales to 1.0.
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            StartupLoadingOverlay.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            LoadingCardScaleTransform.BeginAnimation(
                ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            LoadingCardScaleTransform.BeginAnimation(
                ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            LoadingCardTranslateTransform.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });

            GetLoadingRadarStoryboard()?.Begin(this, isControllable: true);
        }

        private void UpdateLoadingOverlay(string subtitle, string counterText, double percent)
        {
            if (StartupLoadingOverlay == null || StartupLoadingOverlay.Visibility != Visibility.Visible)
            {
                return;
            }

            LoadingOverlaySubtitle.Text = subtitle;
            LoadingOverlayCounterText.Text = counterText;

            double clamped = Math.Max(0, Math.Min(100, percent));
            LoadingOverlayPercentText.Text = $"{(int)Math.Round(clamped)}%";

            var barAnim = new DoubleAnimation(clamped / 100.0, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            LoadingProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, barAnim);
        }

        private async Task HideLoadingOverlayAsync()
        {
            if (StartupLoadingOverlay == null || StartupLoadingOverlay.Visibility != Visibility.Visible)
            {
                RestoreProbeGridOpacity();
                return;
            }

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var fadeOut = new DoubleAnimation(StartupLoadingOverlay.Opacity, 0, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = ease
            };
            var cardLift = new DoubleAnimation(0, -10, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = ease
            };
            var cardShrinkX = new DoubleAnimation(1.0, 0.97, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = ease
            };
            var cardShrinkY = new DoubleAnimation(1.0, 0.97, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = ease
            };

            // Cross-fade the mounted grid smoothly into full visibility as the overlay lifts.
            if (ProbeItemsControl != null && ProbeItemsControl.Opacity < 0.99)
            {
                var gridFadeIn = new DoubleAnimation(ProbeItemsControl.Opacity, 1.0, TimeSpan.FromMilliseconds(280))
                {
                    EasingFunction = ease
                };
                ProbeItemsControl.BeginAnimation(OpacityProperty, gridFadeIn);
            }

            var tcs = new TaskCompletionSource<bool>();
            fadeOut.Completed += (s, args) => tcs.TrySetResult(true);
            StartupLoadingOverlay.BeginAnimation(OpacityProperty, fadeOut);
            LoadingCardTranslateTransform.BeginAnimation(TranslateTransform.YProperty, cardLift);
            LoadingCardScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, cardShrinkX);
            LoadingCardScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, cardShrinkY);
            await tcs.Task;

            GetLoadingRadarStoryboard()?.Stop(this);
            StartupLoadingOverlay.Visibility = Visibility.Collapsed;
            StartupLoadingOverlay.BeginAnimation(OpacityProperty, null);
            StartupLoadingOverlay.Opacity = 0;
            RestoreProbeGridOpacity();
        }

        private void RestoreProbeGridOpacity()
        {
            if (ProbeItemsControl != null)
            {
                ProbeItemsControl.BeginAnimation(OpacityProperty, null);
                ProbeItemsControl.Opacity = 1.0;
            }
        }

        private async Task LoadHostListAsync(
            string title,
            IReadOnlyList<string> hostLines,
            int columnCount,
            string favoriteTitle,
            bool showOverlay,
            CancellationToken token = default)
        {
            int totalItems = hostLines.Count;
            int hostCount = hostLines.Count(h => !string.IsNullOrWhiteSpace(h) && !h.TrimStart().StartsWith("#"));
            int displayTotal = hostCount > 0 ? hostCount : totalItems;

            if (showOverlay && StartupLoadingOverlay?.Visibility != Visibility.Visible)
            {
                ShowLoadingOverlay(
                    title,
                    "Preparando monitoramento...",
                    displayTotal > 0 ? $"0 / {displayTotal} hosts" : "Preparando...",
                    6);
                await Dispatcher.Yield(DispatcherPriority.Render);
            }

            try
            {
                RemoveAllProbes();

                if (showOverlay && ProbeItemsControl != null)
                {
                    ProbeItemsControl.BeginAnimation(OpacityProperty, null);
                    ProbeItemsControl.Opacity = 0.25;
                }

                if (totalItems < 1)
                {
                    _probes.Add(new Probe());
                }
                else
                {
                    // Phase 1 (10% -> 28%): Build Probe models in batches without flooding WPF visuals.
                    const int ModelBatchSize = 35;
                    for (int i = 0; i < totalItems; i += ModelBatchSize)
                    {
                        token.ThrowIfCancellationRequested();

                        int end = Math.Min(i + ModelBatchSize, totalItems);
                        for (int j = i; j < end; ++j)
                        {
                            _probes.Add(new Probe { HostLine = hostLines[j] });
                        }

                        if (showOverlay)
                        {
                            double ratio = end / (double)totalItems;
                            double percent = 10.0 + (ratio * 18.0);
                            int shownCount = (int)Math.Round(displayTotal * ratio);
                            UpdateLoadingOverlay(
                                "Organizando hosts...",
                                $"{shownCount} / {displayTotal} hosts",
                                percent);
                            await Dispatcher.Yield(DispatcherPriority.Background);
                        }
                    }
                }

                token.ThrowIfCancellationRequested();

                // Compute final columns, pages and responsive sizing BEFORE mounting any visual cards
                // so every card is instantiated once at its exact final dimensions (zero re-layout hitch).
                SetColumnCountSliderSilently(columnCount > 0 ? columnCount : (int)ColumnCount.Value);
                ComputePaginationLayout();
                LoadedFavoriteTitle = favoriteTitle;

                List<Probe> pageItems = _pages.Count > 0 && _currentPageIndex >= 0 && _currentPageIndex < _pages.Count
                    ? _pages[_currentPageIndex]
                    : new List<Probe>();

                RefreshGridPanelVisuals();
                RefreshCameraMenuState();
                RefreshPaginationStatusBar();
                RefreshResponsiveCardLayout(pageItems);
                UpdatePageRotationTimer();

                if (IsCurrentPageCameraPage && _cameraPages.Count > 0)
                {
                    SyncActivePageContent(animate: false, direction: 0);
                }
                else
                {
                    if (CameraPageContainer != null)
                    {
                        CameraPageContainer.Visibility = Visibility.Collapsed;
                    }
                    if (ProbeItemsControl != null)
                    {
                        ProbeItemsControl.Visibility = Visibility.Visible;
                    }
                    UpdateVisibleCamerasForCurrentPage();

                    // Phase 2 (30% -> 88%): Stream visible visual cards in small chunks so each frame
                    // stays short (~8-14ms) and the radar/shimmer/progress animations stay silky smooth.
                    _visibleProbes.Clear();
                    int visualTotal = pageItems.Count;
                    const int VisualBatchSize = 6;

                    for (int i = 0; i < visualTotal; i += VisualBatchSize)
                    {
                        token.ThrowIfCancellationRequested();

                        int end = Math.Min(i + VisualBatchSize, visualTotal);
                        for (int j = i; j < end; ++j)
                        {
                            _visibleProbes.Add(pageItems[j]);
                        }

                        if (showOverlay && visualTotal > 0)
                        {
                            double ratio = end / (double)visualTotal;
                            double percent = 30.0 + (ratio * 58.0);
                            int shownCount = (int)Math.Round(displayTotal * ratio);
                            string label = visualTotal < totalItems
                                ? $"Montando painel ({end}/{visualTotal} visíveis)..."
                                : "Montando cartões no painel...";
                            UpdateLoadingOverlay(
                                label,
                                $"{shownCount} / {displayTotal} hosts",
                                percent);
                            await Dispatcher.Yield(DispatcherPriority.Background);
                        }
                    }

                    InvalidateProbeGridLayout();
                }

                // Phase 3 (88% -> 100%): Start ICMP/TCP probing in staggered batches after visuals are built
                // so ping replies don't contend with WPF DataTemplate creation.
                if (totalItems > 0)
                {
                    const int StartBatchSize = 18;
                    for (int i = 0; i < _probes.Count; i += StartBatchSize)
                    {
                        token.ThrowIfCancellationRequested();

                        int end = Math.Min(i + StartBatchSize, _probes.Count);
                        for (int j = i; j < end; ++j)
                        {
                            _probes[j].StartStop();
                        }

                        if (showOverlay)
                        {
                            double percent = 88.0 + (end * 12.0 / _probes.Count);
                            UpdateLoadingOverlay(
                                "Iniciando monitoramento...",
                                $"{displayTotal} / {displayTotal} hosts",
                                percent);
                            await Dispatcher.Yield(DispatcherPriority.Background);
                        }
                    }
                }

                if (showOverlay)
                {
                    UpdateLoadingOverlay(
                        "Painel pronto",
                        $"{displayTotal} hosts prontos",
                        100);
                    // Let the progress bar finish its smooth glide to 100% before lifting the overlay.
                    await Task.Delay(150, token);
                    await HideLoadingOverlayAsync();
                }
            }
            catch (OperationCanceledException)
            {
                // Another favorite load superseded this one; leave the new load in control of the overlay.
            }
            catch
            {
                if (showOverlay)
                {
                    await HideLoadingOverlayAsync();
                }
                throw;
            }
        }

        private void RefreshGuiState()
        {
            // Set popup option on menu bar.
            PopupAlways.IsChecked = false;
            PopupNever.IsChecked = false;
            PopupWhenMinimized.IsChecked = false;

            switch (ApplicationOptions.PopupOption)
            {
                case PopupNotificationOption.Always:
                    PopupAlways.IsChecked = true;
                    break;
                case PopupNotificationOption.Never:
                    PopupNever.IsChecked = true;
                    break;
                case PopupNotificationOption.WhenMinimized:
                    PopupWhenMinimized.IsChecked = true;
                    break;
            }

            RefreshProbeSpacing();
            RefreshViewModes();
            RefreshQuickThemeMenu();
            RefreshAlarmMenu();
            RefreshNocStatusBar();

            // Set always on top state.
            Topmost = ApplicationOptions.IsAlwaysOnTopEnabled;
            if (Probe.StatusHistoryWindow != null && Probe.StatusHistoryWindow.IsLoaded)
            {
                Probe.StatusHistoryWindow.Topmost = ApplicationOptions.IsAlwaysOnTopEnabled;
            }
            if (HelpWindow.OpenWindow != null)
            {
                HelpWindow.OpenWindow.Topmost = ApplicationOptions.IsAlwaysOnTopEnabled;
            }
            foreach (Probe probe in _probes)
            {
                if (probe.IsolatedWindow != null && probe.IsolatedWindow.IsLoaded)
                {
                    probe.IsolatedWindow.Topmost = ApplicationOptions.IsAlwaysOnTopEnabled;
                }
            }
        }

        private void RefreshProbeSpacing()
        {
            bool isSpaced = ApplicationOptions.IsProbeSpacingEnabled;
            bool isCompact = ApplicationOptions.IsCompactModeEnabled;
            double pad = isSpaced ? (isCompact ? 3 : 6) : 0;
            double margin = isSpaced ? (isCompact ? 2 : 4) : 0;
            double radius = isSpaced ? (isCompact ? 6 : 8) : 0;
            double innerRadius = Math.Max(0, radius - 1);

            Resources["Probes.Padding"] = new Thickness(pad);
            Resources["Probes.Margin"] = isSpaced ? new Thickness(0) : new Thickness(0, 0, -2, -2);
            Resources["Probes.BorderBrush"] = FindResource(isSpaced ? "Theme.Panel.Border" : "Theme.Probe.Divider");
            Resources["Probe.Margin"] = new Thickness(margin);
            Resources["Probe.BorderThickness"] = isSpaced ? new Thickness(1) : new Thickness(0, 0, 2, 2);
            // Looked up again when the theme changes, since the brush comes from the theme.
            Resources["Probe.BorderBrush"] = FindResource(isSpaced ? "Theme.Card.Border" : "Theme.Probe.Divider");
            Resources["Probe.CornerRadius"] = new CornerRadius(radius);
            Resources["Probe.TopCornerRadius"] = isSpaced ? new CornerRadius(innerRadius, innerRadius, 0, 0) : new CornerRadius(0);
            Resources["Probe.BottomCornerRadius"] = isSpaced ? new CornerRadius(0, 0, innerRadius, innerRadius) : new CornerRadius(0);
        }

        private void RefreshViewModes()
        {
            ToggleFullScreenMenu.IsChecked = _isFullScreen;
            ToggleChartsMenu.IsChecked = ApplicationOptions.IsChartVisible;
            TogglePingLogMenu.IsChecked = ApplicationOptions.IsPingLogVisible;
            ToggleHostIpMenu.IsChecked = ApplicationOptions.IsHostIpVisible;
            CategoryStyleBannerMenu.IsChecked = ApplicationOptions.CategoryHeaderStyle == CategoryHeaderStyle.Banner;
            CategoryStyleBoldLineMenu.IsChecked = ApplicationOptions.CategoryHeaderStyle == CategoryHeaderStyle.BoldLine;
            CategoryStyleMinimalMenu.IsChecked = ApplicationOptions.CategoryHeaderStyle == CategoryHeaderStyle.Minimal;
            ToggleOneCategoryPerPageMenu.IsChecked = ApplicationOptions.IsOneCategoryPerPageEnabled;
            ToggleCompactMenu.IsChecked = ApplicationOptions.IsCompactModeEnabled;
            ToggleModernCardsMenu.IsChecked = ApplicationOptions.IsModernCardStyleEnabled;
            ToggleDownPulseMenu.IsChecked = ApplicationOptions.IsDownPulseAnimationEnabled;
            ToggleStatusBarMenu.IsChecked = ApplicationOptions.IsStatusBarVisible;
            ToggleIndividualStartStopMenu.IsChecked = ApplicationOptions.IsIndividualStartStopVisible;
            IsDownPulseEnabled = ApplicationOptions.IsDownPulseAnimationEnabled;
            IsIndividualStartStopVisible = ApplicationOptions.IsIndividualStartStopVisible;
            CategoryHeaderStyle = ApplicationOptions.CategoryHeaderStyle;
            if (CategoryStyleSubmenu != null)
            {
                CategoryStyleSubmenu.InputGestureText = ApplicationOptions.CategoryHeaderStyle switch
                {
                    CategoryHeaderStyle.Banner => "Banner",
                    CategoryHeaderStyle.BoldLine => "Bold",
                    CategoryHeaderStyle.Minimal => "Minimal",
                    _ => string.Empty
                };
            }

            int zoomPercent = Math.Clamp(ApplicationOptions.UiZoomPercent, 75, 180);
            ApplicationOptions.UiZoomPercent = zoomPercent;
            UiZoomScale = zoomPercent / 100.0;

            _isUpdatingZoomSlider = true;
            try
            {
                if (ZoomSlider != null)
                {
                    ZoomSlider.Value = zoomPercent;
                }
                if (ZoomMenuValueText != null)
                {
                    ZoomMenuValueText.Text = $"{zoomPercent}%";
                }
                if (QuickZoomMenu != null)
                {
                    QuickZoomMenu.InputGestureText = $"{zoomPercent}%";
                }
            }
            finally
            {
                _isUpdatingZoomSlider = false;
            }

            if (NocStatusBar != null)
            {
                NocStatusBar.Visibility = ApplicationOptions.IsStatusBarVisible
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            Resources["Probe.ModernChromeVisibility"] = ApplicationOptions.IsModernCardStyleEnabled
                ? Visibility.Visible
                : Visibility.Collapsed;

            RefreshPagination(animate: false);
        }

        private void ProbeItemsControl_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RefreshResponsiveCardLayout();
        }

        private void ProbeItemsControl_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_isFullScreen && MainMenuBar.Visibility == Visibility.Visible)
            {
                MainMenuBar.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>
        /// Dynamically scales card padding, typography, chart height, and optional sections
        /// based on each card's actual cell dimensions so text and stats never clip.
        /// </summary>
        private void RefreshResponsiveCardLayout(IList<Probe> layoutItemsOverride = null)
        {
            if (ProbeItemsControl == null)
            {
                return;
            }

            IList<Probe> layoutItems = layoutItemsOverride ?? _visibleProbes;
            int columns = ColumnCount?.Tag is int tagCols && tagCols > 0
                ? tagCols
                : Math.Max(1, Math.Min(Math.Max(1, layoutItems.Count), (int)(ColumnCount?.Value ?? 2)));
            ProbeGrid.AnalyzeLayout(layoutItems, columns, out int visibleCardRows, out int visibleHeaders, out _);
            int rows = PageGridRows > 0
                ? Math.Max(PageGridRows, visibleCardRows)
                : Math.Max(1, visibleCardRows);

            double availableWidth = ProbeItemsControl.ActualWidth;
            double availableHeight = ProbeItemsControl.ActualHeight;
            if (availableWidth <= 0 || availableHeight <= 0)
            {
                // Fallback before first layout pass.
                availableWidth = Math.Max(360, ActualWidth > 0 ? ActualWidth : Width);
                availableHeight = Math.Max(200, (ActualHeight > 0 ? ActualHeight : Height) - 60);
            }

            bool isCompact = ApplicationOptions.IsCompactModeEnabled;
            bool chartsEnabled = ApplicationOptions.IsChartVisible;
            bool pingLogEnabled = ApplicationOptions.IsPingLogVisible;
            bool hostIpEnabled = ApplicationOptions.IsHostIpVisible;
            double zoom = Math.Clamp(ApplicationOptions.UiZoomPercent, 75, 180) / 100.0;

            CategoryHeaderStyle headerStyle = ApplicationOptions.CategoryHeaderStyle;
            double headerZoom = Math.Clamp(zoom, 0.85, 1.55);
            double estimatedHeaderHeight = headerStyle == CategoryHeaderStyle.Banner
                ? Math.Round((isCompact ? 38.0 : 48.0) * headerZoom)
                : (headerStyle == CategoryHeaderStyle.BoldLine
                    ? Math.Round((isCompact ? 32.0 : 40.0) * headerZoom)
                    : Math.Round((isCompact ? 24.0 : 30.0) * headerZoom));
            double estimatedSectionGap = headerStyle == CategoryHeaderStyle.Minimal
                ? Math.Round((isCompact ? 5.0 : 8.0) * Math.Clamp(zoom, 0.85, 1.4))
                : Math.Round((isCompact ? 12.0 : 20.0) * Math.Clamp(zoom, 0.85, 1.4));
            double totalEstimatedHeaders = (visibleHeaders * estimatedHeaderHeight)
                + (Math.Max(0, visibleHeaders - 1) * estimatedSectionGap);
            double cardsAreaHeight = Math.Max(48.0, availableHeight - totalEstimatedHeaders);

            double cellWidth = availableWidth / columns;
            double cellHeight = cardsAreaHeight / rows;
            double effectiveCellHeight = cellHeight / Math.Max(1.0, zoom * 0.85);

            // Show the full scrolling ping log only when enabled in View and cards have enough room.
            bool showPingLog = pingLogEnabled && (!chartsEnabled
                ? effectiveCellHeight >= 105
                : effectiveCellHeight >= (isCompact ? 148 : 162));

            // Auto-hide the chart only when the card is too short to fit header + chart + stats + footer cleanly.
            bool showChart = chartsEnabled && effectiveCellHeight >= 74;
            bool showStats = effectiveCellHeight >= 54;
            bool showAvgLatency = cellWidth >= (160 * Math.Min(zoom, 1.35));

            bool isUltraDense = cellHeight < 98;
            bool isDense = isCompact || cellHeight < 138;

            double baseBadgeFont = isUltraDense ? 8.5 : (isDense ? 9.5 : 10.0);
            double baseLatencyFont = isUltraDense ? 10.0 : (isDense ? 11.0 : 12.0);
            double baseAvgFont = isDense ? 9.5 : 10.5;
            double baseStatsFont = isUltraDense ? 9.5 : (isDense ? 10.5 : 11.5);
            double baseFooterIcon = isUltraDense ? 11.0 : (isDense ? 12.0 : 14.0);
            double baseFooterGlyph = isUltraDense ? 11.0 : (isDense ? 12.0 : 13.0);

            double textCap = Math.Max(11.0, cellHeight * 0.28);

            Resources["Probe.AccentHeight"] = Math.Round((isDense ? 2.0 : 3.0) * Math.Clamp(zoom, 0.9, 1.4), 1);
            Resources["Probe.BadgeMargin"] = isUltraDense
                ? new Thickness(3, 1, 3, 1)
                : (isDense ? new Thickness(3, 2, 3, 2) : new Thickness(4, 4, 4, 4));
            Resources["Probe.BadgePadding"] = isDense
                ? new Thickness(Math.Round(5 * Math.Min(zoom, 1.25)), 1, Math.Round(5 * Math.Min(zoom, 1.25)), 1)
                : new Thickness(Math.Round(7 * Math.Min(zoom, 1.25)), 2, Math.Round(7 * Math.Min(zoom, 1.25)), 2);
            Resources["Probe.BadgeDotSize"] = Math.Clamp(Math.Round(6.0 * zoom, 1), 5.0, 10.0);
            Resources["Probe.BadgeFontSize"] = Math.Min(textCap, Math.Round(baseBadgeFont * zoom * 2.0) / 2.0);

            Resources["Probe.LatencyFontSize"] = Math.Min(textCap, Math.Round(baseLatencyFont * zoom * 2.0) / 2.0);
            Resources["Probe.AvgLatencyFontSize"] = Math.Min(textCap, Math.Round(baseAvgFont * zoom * 2.0) / 2.0);
            Resources["Probe.AvgLatencyVisibility"] = showAvgLatency ? Visibility.Visible : Visibility.Collapsed;

            Resources["Probe.ChartVisibility"] = showChart ? Visibility.Visible : Visibility.Collapsed;
            Resources["Probe.OutputLogVisibility"] = showPingLog ? Visibility.Visible : Visibility.Collapsed;
            Resources["Probe.OutputFontSize"] = Math.Round(ApplicationOptions.ProbeFontSize * zoom * 2.0) / 2.0;
            Resources["Probe.ToolFontSize"] = Math.Round(ApplicationOptions.ToolFontSize * zoom * 2.0) / 2.0;

            // When the ping log is hidden, let the sparkline span both middle rows and stretch smoothly to fit.
            // When the card is reasonably tall and both chart + ping log are visible, split the middle area 50/50.
            bool splitChartAndLogHalf = showChart && showPingLog && effectiveCellHeight >= 195;

            if (showChart && !showPingLog)
            {
                Resources["Probe.ChartRowSpan"] = 2;
                Resources["Probe.ChartRowHeight"] = GridLength.Auto;
                Resources["Probe.ChartHeight"] = double.NaN;
                Resources["Probe.SparklineMargin"] = isUltraDense
                    ? new Thickness(5, 0, 5, 1)
                    : (isDense ? new Thickness(6, 1, 6, 2) : new Thickness(8, 2, 8, 5));
            }
            else if (splitChartAndLogHalf)
            {
                Resources["Probe.ChartRowSpan"] = 1;
                Resources["Probe.ChartRowHeight"] = new GridLength(1, GridUnitType.Star);
                Resources["Probe.ChartHeight"] = double.NaN;
                Resources["Probe.SparklineMargin"] = isCompact
                    ? new Thickness(6, 0, 6, 3)
                    : new Thickness(8, 0, 8, 5);
            }
            else
            {
                Resources["Probe.ChartRowSpan"] = 1;
                Resources["Probe.ChartRowHeight"] = GridLength.Auto;
                Resources["Probe.ChartHeight"] = isCompact ? 28.0 : 42.0;
                Resources["Probe.SparklineMargin"] = isCompact
                    ? new Thickness(6, 0, 6, 2)
                    : new Thickness(8, 0, 8, 4);
            }

            Resources["Probe.StatsVisibility"] = showStats ? Visibility.Visible : Visibility.Collapsed;
            Resources["Probe.StatsFontSize"] = Math.Min(textCap, Math.Round(baseStatsFont * zoom * 2.0) / 2.0);
            Resources["Probe.StatsMargin"] = isUltraDense
                ? new Thickness(5, 1, 5, 1)
                : (isDense ? new Thickness(6, 1.5, 6, 2) : new Thickness(8, 3, 8, 3));

            Resources["Probe.FooterButtonMargin"] = isUltraDense
                ? new Thickness(2, 1, 2, 1)
                : (isDense ? new Thickness(3, 2, 3, 2) : new Thickness(4, 3, 4, 3));
            Resources["Probe.FooterButtonPadding"] = isUltraDense
                ? new Thickness(5, 0, 5, 0)
                : (isDense ? new Thickness(7, 0, 7, 0) : new Thickness(10, 0, 10, 0));
            Resources["Probe.FooterButtonFontSize"] = Math.Min(textCap, Math.Round(12.5 * zoom * 2.0) / 2.0);
            Resources["Probe.FooterIconSize"] = Math.Clamp(Math.Round(baseFooterIcon * zoom, 1), 10.0, 22.0);
            Resources["Probe.FooterIconMargin"] = isUltraDense
                ? new Thickness(0, 2, 0, 2)
                : (isDense ? new Thickness(0, 3, 0, 3) : new Thickness(0, 5, 0, 5));
            Resources["Probe.FooterGlyphSize"] = Math.Clamp(Math.Round(baseFooterGlyph * zoom, 1), 10.0, 22.0);
            Resources["Probe.IpSubtitleVisibility"] = hostIpEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (headerStyle == CategoryHeaderStyle.Banner)
            {
                double baseCatFont = isUltraDense ? 15.0 : (isDense ? 19.0 : 23.0);
                Resources["Category.TitleFontSize"] = Math.Round(baseCatFont * headerZoom * 2.0) / 2.0;
                Resources["Category.HeaderMargin"] = isUltraDense
                    ? new Thickness(3, 2, 3, 4)
                    : (isDense ? new Thickness(3, 2, 3, 5) : new Thickness(4, 3, 4, 7));
                Resources["Category.SectionGap"] = Math.Round((isUltraDense ? 10.0 : (isDense ? 15.0 : 22.0)) * Math.Clamp(zoom, 0.85, 1.4));
            }
            else if (headerStyle == CategoryHeaderStyle.BoldLine)
            {
                double baseCatFont = isUltraDense ? 15.0 : (isDense ? 19.0 : 23.0);
                Resources["Category.TitleFontSize"] = Math.Round(baseCatFont * headerZoom * 2.0) / 2.0;
                Resources["Category.HeaderMargin"] = isUltraDense
                    ? new Thickness(3, 2, 3, 3)
                    : (isDense ? new Thickness(3, 2, 3, 5) : new Thickness(4, 3, 4, 6));
                Resources["Category.SectionGap"] = Math.Round((isUltraDense ? 10.0 : (isDense ? 14.0 : 20.0)) * Math.Clamp(zoom, 0.85, 1.4));
            }
            else
            {
                Resources["Category.TitleFontSize"] = Math.Round((isUltraDense ? 11.5 : (isDense ? 12.5 : 13.5)) * headerZoom * 2.0) / 2.0;
                Resources["Category.HeaderMargin"] = isUltraDense
                    ? new Thickness(3, 2, 3, 1)
                    : (isDense ? new Thickness(3, 3, 3, 2) : new Thickness(4, 4, 4, 3));
                Resources["Category.SectionGap"] = Math.Round((isUltraDense ? 4.0 : (isDense ? 6.0 : 8.0)) * Math.Clamp(zoom, 0.85, 1.4));
            }

            // Scale Grafana-style bottom status bar harmoniously with zoom while keeping a strictly fixed single-row height.
            double barZoom = Math.Clamp(zoom, 0.85, 1.45);
            double effectiveBarWidth = availableWidth / barZoom;
            bool hasPager = IsPagedMode && _totalPages > 1;
            double pagerExtra = (hasPager ? 160.0 : 0.0) + (HasActiveCameras ? 78.0 : 0.0);

            Resources["StatusBar.Height"] = Math.Round(38.0 * barZoom);
            Resources["StatusBar.ChipHeight"] = Math.Round(26.0 * barZoom);
            Resources["StatusBar.LabelFontSize"] = Math.Round(10.5 * barZoom * 2.0) / 2.0;
            Resources["StatusBar.ValueFontSize"] = Math.Round(12.0 * barZoom * 2.0) / 2.0;
            Resources["StatusBar.ClockFontSize"] = Math.Round(12.5 * barZoom * 2.0) / 2.0;
            Resources["StatusBar.DotSize"] = Math.Clamp(Math.Round(7.0 * barZoom, 1), 6.0, 11.0);
            Resources["StatusBar.PageCounterMaxWidth"] = Math.Round((effectiveBarWidth >= 1120.0 ? 180.0 : 135.0) * barZoom);

            Resources["StatusBar.LastEventVisibility"] = effectiveBarWidth >= (980.0 + pagerExtra)
                ? Visibility.Visible
                : Visibility.Collapsed;
            Resources["StatusBar.PageDotsVisibility"] = effectiveBarWidth >= 1040.0
                ? Visibility.Visible
                : Visibility.Collapsed;
            Resources["StatusBar.DateVisibility"] = effectiveBarWidth >= (820.0 + pagerExtra * 0.6)
                ? Visibility.Visible
                : Visibility.Collapsed;
            Resources["StatusBar.LossChipVisibility"] = effectiveBarWidth >= (740.0 + pagerExtra * 0.6)
                ? Visibility.Visible
                : Visibility.Collapsed;
            Resources["StatusBar.HealthBarTrackVisibility"] = effectiveBarWidth >= (660.0 + pagerExtra * 0.6)
                ? Visibility.Visible
                : Visibility.Collapsed;
            Resources["StatusBar.LatencyChipVisibility"] = effectiveBarWidth >= (580.0 + pagerExtra * 0.6)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void ToggleFullScreen_Click(object sender, RoutedEventArgs e)
        {
            ToggleFullScreen();
        }

        private void FullScreenExecute(object sender, ExecutedRoutedEventArgs e)
        {
            ToggleFullScreen();
        }

        private void ToggleFullScreen()
        {
            if (_isFullScreen)
            {
                ExitFullScreen();
            }
            else
            {
                EnterFullScreen();
            }
        }

        private void EnterFullScreen()
        {
            if (_isFullScreen)
            {
                return;
            }

            _preFullScreenWindowState = WindowState;
            _preFullScreenWindowStyle = WindowStyle;
            _preFullScreenResizeMode = ResizeMode;
            _preFullScreenBounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, ActualWidth, ActualHeight)
                : RestoreBounds;

            _isFullScreen = true;

            // Reset to Normal first when already Maximized so WPF covers the taskbar on the active monitor.
            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;

            // Float the menu bar as an auto-hiding overlay in Full Screen so probes use 100% of the display.
            Grid.SetRow(MainMenuBar, 1);
            MainMenuBar.VerticalAlignment = VerticalAlignment.Top;
            MainMenuBar.Visibility = Visibility.Collapsed;
            FullScreenHoverTrigger.Visibility = Visibility.Visible;
            ExitFullScreenMenu.Visibility = Visibility.Visible;
            ToggleFullScreenMenu.IsChecked = true;

            RefreshResponsiveCardLayout();
        }

        private void ExitFullScreen()
        {
            if (!_isFullScreen)
            {
                return;
            }

            _isFullScreen = false;

            FullScreenHoverTrigger.Visibility = Visibility.Collapsed;
            ExitFullScreenMenu.Visibility = Visibility.Collapsed;
            Grid.SetRow(MainMenuBar, 0);
            MainMenuBar.VerticalAlignment = VerticalAlignment.Stretch;
            MainMenuBar.Visibility = Visibility.Visible;
            ToggleFullScreenMenu.IsChecked = false;

            WindowState = WindowState.Normal;
            WindowStyle = _preFullScreenWindowStyle;
            ResizeMode = _preFullScreenResizeMode;
            if (!_preFullScreenBounds.IsEmpty && _preFullScreenBounds.Width > 0 && _preFullScreenBounds.Height > 0)
            {
                Left = _preFullScreenBounds.Left;
                Top = _preFullScreenBounds.Top;
                Width = _preFullScreenBounds.Width;
                Height = _preFullScreenBounds.Height;
            }
            WindowState = _preFullScreenWindowState;

            RefreshResponsiveCardLayout();
        }

        private void FullScreenHoverTrigger_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_isFullScreen)
            {
                MainMenuBar.Visibility = Visibility.Visible;
            }
        }

        private void MainMenuBar_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!_isFullScreen)
            {
                return;
            }

            // Keep the menu bar visible while any top-level dropdown is open.
            bool anySubmenuOpen = MainMenuBar.Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen);
            if (!anySubmenuOpen)
            {
                MainMenuBar.Visibility = Visibility.Collapsed;
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_isFullScreen && e.Key == Key.Escape && !ProbeTypeMenu.IsOpen)
            {
                ExitFullScreen();
                e.Handled = true;
            }
        }

        private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                int delta = e.Delta > 0 ? 5 : -5;
                SetUiZoomPercent(ApplicationOptions.UiZoomPercent + delta);
                e.Handled = true;
            }
        }

        private void RefreshQuickThemeMenu()
        {
            bool isBuiltIn = string.IsNullOrEmpty(ApplicationOptions.CustomThemeName);
            ThemeSystemMenu.IsChecked = isBuiltIn && ApplicationOptions.Theme == Configuration.ThemeMode.System;
            ThemeLightMenu.IsChecked = isBuiltIn && ApplicationOptions.Theme == Configuration.ThemeMode.Light;
            ThemeDarkMenu.IsChecked = isBuiltIn && ApplicationOptions.Theme == Configuration.ThemeMode.Dark;
            ThemeNocSlateMenu.IsChecked = isBuiltIn && ApplicationOptions.Theme == Configuration.ThemeMode.NocSlate;
            ThemeNordMenu.IsChecked = isBuiltIn && ApplicationOptions.Theme == Configuration.ThemeMode.Nord;
            ThemeEmeraldMenu.IsChecked = isBuiltIn && ApplicationOptions.Theme == Configuration.ThemeMode.Emerald;
            ThemeHighContrastMenu.IsChecked = isBuiltIn && ApplicationOptions.Theme == Configuration.ThemeMode.HighContrast;

            if (QuickThemeMenu != null)
            {
                QuickThemeMenu.InputGestureText = !isBuiltIn
                    ? ApplicationOptions.CustomThemeName
                    : ApplicationOptions.Theme switch
                    {
                        Configuration.ThemeMode.System => "System",
                        Configuration.ThemeMode.Light => "Clean Light",
                        Configuration.ThemeMode.Dark => "Modern Dark",
                        Configuration.ThemeMode.NocSlate => "NOC Slate",
                        Configuration.ThemeMode.Nord => "Nord",
                        Configuration.ThemeMode.Emerald => "Emerald",
                        Configuration.ThemeMode.HighContrast => "High Contrast",
                        _ => string.Empty
                    };
            }
        }

        private void ToggleCharts_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsChartVisible = ToggleChartsMenu.IsChecked;
            RefreshViewModes();
            TrySaveVisualPreferences();
        }

        private void TogglePingLog_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsPingLogVisible = TogglePingLogMenu.IsChecked;
            RefreshViewModes();
            TrySaveVisualPreferences();
        }

        private void ToggleHostIp_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsHostIpVisible = ToggleHostIpMenu.IsChecked;
            RefreshViewModes();
            TrySaveVisualPreferences();
        }

        private void CategoryStyleMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item
                && item.Tag is string tag
                && Enum.TryParse(tag, out CategoryHeaderStyle style))
            {
                ApplicationOptions.CategoryHeaderStyle = style;
                RefreshViewModes();
                InvalidateProbeGridLayout();
                TrySaveVisualPreferences();
            }
        }

        private void ToggleOneCategoryPerPage_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsOneCategoryPerPageEnabled = ToggleOneCategoryPerPageMenu.IsChecked;
            _currentPageIndex = 0;
            _isRotationPausedByUser = false;
            RefreshViewModes();
            RefreshPagination(animate: false);
            TrySaveVisualPreferences();
        }

        private void ToggleCompact_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsCompactModeEnabled = ToggleCompactMenu.IsChecked;
            RefreshProbeSpacing();
            RefreshViewModes();
            TrySaveVisualPreferences();
        }

        private void ToggleModernCards_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsModernCardStyleEnabled = ToggleModernCardsMenu.IsChecked;
            RefreshViewModes();
            RefreshProbeColors();
            TrySaveVisualPreferences();
        }

        private void ToggleDownPulse_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsDownPulseAnimationEnabled = ToggleDownPulseMenu.IsChecked;
            RefreshViewModes();
            TrySaveVisualPreferences();
        }

        private void ToggleStatusBar_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsStatusBarVisible = ToggleStatusBarMenu.IsChecked;
            RefreshViewModes();
            RefreshNocStatusBar();
            TrySaveVisualPreferences();
        }

        private void ToggleIndividualStartStop_Click(object sender, RoutedEventArgs e)
        {
            ApplicationOptions.IsIndividualStartStopVisible = ToggleIndividualStartStopMenu.IsChecked;
            RefreshViewModes();
            TrySaveVisualPreferences();
        }

        private bool HasCategoryHeaders()
        {
            return _probes.Any(ProbeGrid.IsCategoryProbe);
        }

        private bool HasActiveCameras =>
            _cameraMonitorService != null && _cameraMonitorService.ActiveFeeds.Count > 0;

        private bool HasRotatingCameraPages =>
            ApplicationOptions.IsCameraPagesInRotationEnabled && HasActiveCameras;

        private bool IsCurrentPageCameraPage =>
            _isManualCameraView
            || (_cameraPages.Count > 0
                && HasRotatingCameraPages
                && _currentPageIndex >= _pages.Count
                && _currentPageIndex < _pages.Count + _cameraPages.Count);

        private bool IsPagedMode =>
            ApplicationOptions.PageRows > 0
            || (ApplicationOptions.IsOneCategoryPerPageEnabled && HasCategoryHeaders())
            || HasRotatingCameraPages;

        private int GetConfiguredColumns()
        {
            int cols = ColumnCount != null ? (int)Math.Round(ColumnCount.Value) : ApplicationOptions.InitialColumnCount;
            return Math.Clamp(cols, 1, 10);
        }

        private int GetPageSize()
        {
            if (!IsPagedMode)
            {
                return Math.Max(1, _probes.Count);
            }

            return Math.Max(1, GetConfiguredColumns() * Math.Clamp(ApplicationOptions.PageRows, 1, 10));
        }

        private void InitializeGridMatrix()
        {
            if (GridMatrixPanel == null)
            {
                return;
            }

            GridMatrixPanel.Children.Clear();
            for (int r = 1; r <= GridMatrixSize; r++)
            {
                for (int c = 1; c <= GridMatrixSize; c++)
                {
                    int cols = c;
                    int rows = r;
                    Border cell = new Border
                    {
                        Height = 20,
                        Margin = new Thickness(1.5),
                        CornerRadius = new CornerRadius(3),
                        BorderThickness = new Thickness(1),
                        Cursor = Cursors.Hand,
                        Tag = Tuple.Create(cols, rows)
                    };
                    cell.MouseEnter += (s, e) =>
                    {
                        _hoverGridCols = cols;
                        _hoverGridRows = rows;
                        RefreshGridMatrixHighlight();
                    };
                    cell.MouseLeftButtonUp += (s, e) =>
                    {
                        ApplyGridSelection(cols, rows, closeMenu: true);
                        e.Handled = true;
                    };
                    _gridMatrixCells[r - 1, c - 1] = cell;
                    GridMatrixPanel.Children.Add(cell);
                }
            }
        }

        private void GridMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            _hoverGridCols = 0;
            _hoverGridRows = 0;
            RefreshGridPanelVisuals();
        }

        private void GridMatrixPanel_MouseLeave(object sender, MouseEventArgs e)
        {
            _hoverGridCols = 0;
            _hoverGridRows = 0;
            RefreshGridMatrixHighlight();
        }

        private void ApplyGridSelection(int cols, int rows, bool closeMenu)
        {
            int clampedCols = Math.Clamp(cols, 1, 10);
            int clampedRows = Math.Clamp(rows, 0, 10);

            _isUpdatingGridControls = true;
            try
            {
                if (ColumnCount != null)
                {
                    ColumnCount.Value = clampedCols;
                }
            }
            finally
            {
                _isUpdatingGridControls = false;
            }

            ApplicationOptions.InitialColumnCount = clampedCols;
            ApplicationOptions.PageRows = clampedRows;
            _currentPageIndex = 0;
            _isRotationPausedByUser = false;

            RefreshPagination(animate: false);
            TrySaveVisualPreferences();

            if (closeMenu && GridMenu != null)
            {
                GridMenu.IsSubmenuOpen = false;
            }
        }

        private void GridAllOnOne_Click(object sender, RoutedEventArgs e)
        {
            ApplyGridSelection(GetConfiguredColumns(), 0, closeMenu: true);
        }

        private void GridPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                string[] parts = tag.Split('x');
                if (parts.Length == 2
                    && int.TryParse(parts[0], out int cols)
                    && int.TryParse(parts[1], out int rows))
                {
                    ApplyGridSelection(cols, rows, closeMenu: true);
                }
            }
        }

        private void GridOneCategoryPerPage_Click(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingGridControls)
            {
                return;
            }

            ApplicationOptions.IsOneCategoryPerPageEnabled = GridOneCategoryPerPageCheckBox.IsChecked == true;
            _currentPageIndex = 0;
            _isRotationPausedByUser = false;
            RefreshViewModes();
            RefreshPagination(animate: false);
            TrySaveVisualPreferences();
        }

        private void GridAutoRotate_Click(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingGridControls)
            {
                return;
            }

            ApplicationOptions.IsPageRotationEnabled = GridAutoRotateCheckBox.IsChecked == true;
            _isRotationPausedByUser = false;
            UpdatePageRotationTimer();
            RefreshPaginationStatusBar();
            TrySaveVisualPreferences();
        }

        private void GridRotationPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag && int.TryParse(tag, out int seconds))
            {
                ApplicationOptions.PageRotationIntervalSeconds = Math.Clamp(seconds, 3, 3600);
                ApplicationOptions.IsPageRotationEnabled = true;
                _isRotationPausedByUser = false;
                UpdatePageRotationTimer();
                RefreshGridPanelVisuals();
                RefreshPaginationStatusBar();
                TrySaveVisualPreferences();
            }
        }

        private void GridJumpToDown_Click(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingGridControls)
            {
                return;
            }

            ApplicationOptions.IsJumpToDownPageEnabled = GridJumpToDownCheckBox.IsChecked == true;
            TrySaveVisualPreferences();
        }

        private void RefreshGridPanelVisuals()
        {
            int cols = GetConfiguredColumns();
            int rows = Math.Clamp(ApplicationOptions.PageRows, 0, 10);

            bool oneCatPerPage = ApplicationOptions.IsOneCategoryPerPageEnabled;
            if (GridMenuHeaderText != null)
            {
                GridMenuHeaderText.Text = "Grid";
            }
            if (GridMenu != null)
            {
                string layoutDesc = rows > 0 ? $"{cols}×{rows}" : $"{cols} cols";
                if (oneCatPerPage)
                {
                    layoutDesc += " · 1 cat/page";
                }
                if (ApplicationOptions.IsPageRotationEnabled)
                {
                    layoutDesc += $" · Auto-rotate {ApplicationOptions.PageRotationIntervalSeconds}s";
                }
                GridMenu.ToolTip = $"Grid: {layoutDesc}";
            }

            _isUpdatingGridControls = true;
            try
            {
                if (GridOneCategoryPerPageCheckBox != null)
                {
                    GridOneCategoryPerPageCheckBox.IsChecked = oneCatPerPage;
                }
                if (GridAutoRotateCheckBox != null)
                {
                    GridAutoRotateCheckBox.IsChecked = ApplicationOptions.IsPageRotationEnabled;
                    GridAutoRotateCheckBox.Content = $"Auto-rotate pages ({ApplicationOptions.PageRotationIntervalSeconds}s)";
                }
                if (GridJumpToDownCheckBox != null)
                {
                    GridJumpToDownCheckBox.IsChecked = ApplicationOptions.IsJumpToDownPageEnabled;
                }
            }
            finally
            {
                _isUpdatingGridControls = false;
            }

            RefreshGridMatrixHighlight();
            RefreshGridCameraControls();
        }

        private void RefreshGridCameraControls()
        {
            if (GridCamerasSection == null)
            {
                return;
            }

            bool hasConfiguredCameras = ApplicationOptions.Cameras.Count > 0;
            GridCamerasSection.Visibility = hasConfiguredCameras ? Visibility.Visible : Visibility.Collapsed;
            if (!hasConfiguredCameras)
            {
                return;
            }

            _isUpdatingGridControls = true;
            try
            {
                if (GridCamerasInRotationCheckBox != null)
                {
                    GridCamerasInRotationCheckBox.IsChecked = ApplicationOptions.IsCameraPagesInRotationEnabled;
                }
            }
            finally
            {
                _isUpdatingGridControls = false;
            }

            if (GridCameraPresetsPanel != null)
            {
                string activeTag = $"{Math.Clamp(ApplicationOptions.CameraGridColumns, 1, 4)}x{Math.Clamp(ApplicationOptions.CameraGridRows, 1, 4)}";
                Brush accentBrush = (Brush)FindResource("Theme.Accent");
                Brush upBadgeBg = (Brush)FindResource("Theme.Status.Badge.Up.Background");

                foreach (Button btn in GridCameraPresetsPanel.Children.OfType<Button>())
                {
                    bool isActive = string.Equals(btn.Tag as string, activeTag, StringComparison.OrdinalIgnoreCase);
                    if (isActive)
                    {
                        btn.BorderBrush = accentBrush;
                        btn.Background = upBadgeBg;
                        btn.FontWeight = FontWeights.SemiBold;
                    }
                    else
                    {
                        btn.ClearValue(Button.BorderBrushProperty);
                        btn.ClearValue(Button.BackgroundProperty);
                        btn.ClearValue(Button.FontWeightProperty);
                    }
                }
            }
        }

        private void RefreshGridMatrixHighlight()
        {
            if (GridMatrixPanel == null || _gridMatrixCells[0, 0] == null)
            {
                return;
            }

            int activeCols = GetConfiguredColumns();
            int activeRows = Math.Clamp(ApplicationOptions.PageRows, 0, 10);
            bool isHovering = _hoverGridCols > 0 && _hoverGridRows > 0;

            int previewCols = isHovering ? _hoverGridCols : activeCols;
            int previewRows = isHovering ? _hoverGridRows : activeRows;

            Brush accentBrush = (Brush)FindResource("Theme.Accent");
            Brush cardBorder = (Brush)FindResource("Theme.Card.Border");
            Brush panelBg = (Brush)FindResource("Theme.Panel.Background");
            Brush upBadgeBg = (Brush)FindResource("Theme.Status.Badge.Up.Background");

            for (int r = 1; r <= GridMatrixSize; r++)
            {
                for (int c = 1; c <= GridMatrixSize; c++)
                {
                    Border cell = _gridMatrixCells[r - 1, c - 1];
                    bool inHover = isHovering && c <= _hoverGridCols && r <= _hoverGridRows;
                    bool inActive = activeRows > 0 && c <= activeCols && r <= activeRows;

                    if (inHover)
                    {
                        cell.Background = accentBrush;
                        cell.BorderBrush = accentBrush;
                        cell.Opacity = 0.88;
                    }
                    else if (inActive)
                    {
                        cell.Background = upBadgeBg;
                        cell.BorderBrush = accentBrush;
                        cell.Opacity = 1.0;
                    }
                    else
                    {
                        cell.Background = panelBg;
                        cell.BorderBrush = cardBorder;
                        cell.Opacity = 0.85;
                    }
                }
            }

            if (GridMatrixPreviewText != null)
            {
                bool oneCatPerPage = ApplicationOptions.IsOneCategoryPerPageEnabled;
                if (previewRows <= 0)
                {
                    if (oneCatPerPage && HasCategoryHeaders())
                    {
                        int pages = BuildCategoryPages(_probes, previewCols, 0, oneCategoryPerPage: true).Count;
                        GridMatrixPreviewText.Text = $"{previewCols} cols · 1 cat/pág ({pages}p)";
                    }
                    else
                    {
                        GridMatrixPreviewText.Text = $"{previewCols} cols · All on 1 page";
                    }
                }
                else
                {
                    int perPage = previewCols * previewRows;
                    int pages = BuildCategoryPages(_probes, previewCols, previewRows, oneCatPerPage).Count;
                    GridMatrixPreviewText.Text = oneCatPerPage
                        ? $"{previewCols}×{previewRows} · 1 cat ({pages}p)"
                        : $"{previewCols}×{previewRows} · {perPage}/pág ({pages}p)";
                }
            }
        }

        private static List<List<Probe>> BuildCategoryPages(
            IList<Probe> probes,
            int columns,
            int rowsPerPage,
            bool oneCategoryPerPage)
        {
            List<List<Probe>> pages = new List<List<Probe>>();
            int safeCols = Math.Max(1, columns);

            if (probes == null || probes.Count == 0)
            {
                pages.Add(new List<Probe>());
                return pages;
            }

            // Group probes into sections led by category headers (# Name).
            List<(Probe Header, List<Probe> Cards)> sections = new List<(Probe, List<Probe>)>();
            Probe currentHeader = null;
            List<Probe> currentCards = new List<Probe>();

            foreach (Probe probe in probes)
            {
                if (ProbeGrid.IsCategoryProbe(probe))
                {
                    if (currentHeader != null || currentCards.Count > 0)
                    {
                        sections.Add((currentHeader, currentCards));
                    }
                    currentHeader = probe;
                    currentCards = new List<Probe>();
                }
                else
                {
                    currentCards.Add(probe);
                }
            }

            if (currentHeader != null || currentCards.Count > 0)
            {
                sections.Add((currentHeader, currentCards));
            }

            if (oneCategoryPerPage)
            {
                foreach (var section in sections)
                {
                    if (section.Cards.Count == 0)
                    {
                        if (section.Header != null)
                        {
                            pages.Add(new List<Probe> { section.Header });
                        }
                        continue;
                    }

                    if (rowsPerPage <= 0)
                    {
                        List<Probe> page = new List<Probe>();
                        if (section.Header != null)
                        {
                            page.Add(section.Header);
                        }
                        page.AddRange(section.Cards);
                        pages.Add(page);
                    }
                    else
                    {
                        int maxCardsPerPage = Math.Max(1, rowsPerPage) * safeCols;
                        for (int cardOffset = 0; cardOffset < section.Cards.Count; cardOffset += maxCardsPerPage)
                        {
                            List<Probe> page = new List<Probe>();
                            if (section.Header != null)
                            {
                                page.Add(section.Header);
                            }

                            int take = Math.Min(maxCardsPerPage, section.Cards.Count - cardOffset);
                            for (int i = 0; i < take; i++)
                            {
                                page.Add(section.Cards[cardOffset + i]);
                            }
                            pages.Add(page);
                        }
                    }
                }

                if (pages.Count == 0)
                {
                    pages.Add(new List<Probe>());
                }
                return pages;
            }

            int safeRows = Math.Max(1, rowsPerPage);
            List<Probe> currentPage = new List<Probe>();
            int rowsUsedOnPage = 0;

            foreach (var section in sections)
            {
                if (section.Cards.Count == 0)
                {
                    if (section.Header != null)
                    {
                        if (rowsUsedOnPage >= safeRows && currentPage.Count > 0)
                        {
                            pages.Add(currentPage);
                            currentPage = new List<Probe>();
                            rowsUsedOnPage = 0;
                        }
                        currentPage.Add(section.Header);
                    }
                    continue;
                }

                int cardOffset = 0;
                while (cardOffset < section.Cards.Count)
                {
                    int remainingRows = safeRows - rowsUsedOnPage;
                    if (remainingRows <= 0)
                    {
                        pages.Add(currentPage);
                        currentPage = new List<Probe>();
                        rowsUsedOnPage = 0;
                        remainingRows = safeRows;
                    }

                    if (section.Header != null)
                    {
                        currentPage.Add(section.Header);
                    }

                    int maxCardsForPage = remainingRows * safeCols;
                    int take = Math.Min(maxCardsForPage, section.Cards.Count - cardOffset);
                    for (int i = 0; i < take; i++)
                    {
                        currentPage.Add(section.Cards[cardOffset + i]);
                    }

                    rowsUsedOnPage += (take + safeCols - 1) / safeCols;
                    cardOffset += take;
                }
            }

            if (currentPage.Count > 0 || pages.Count == 0)
            {
                pages.Add(currentPage);
            }

            return pages;
        }

        private List<List<CameraFeed>> BuildCameraPages()
        {
            List<List<CameraFeed>> pages = new List<List<CameraFeed>>();
            if (!HasActiveCameras)
            {
                return pages;
            }

            int cols = Math.Clamp(ApplicationOptions.CameraGridColumns, 1, 4);
            int rows = Math.Clamp(ApplicationOptions.CameraGridRows, 1, 4);
            int perPage = Math.Max(1, cols * rows);

            List<CameraFeed> feeds = _cameraMonitorService.ActiveFeeds.ToList();
            for (int i = 0; i < feeds.Count; i += perPage)
            {
                pages.Add(feeds.Skip(i).Take(perPage).ToList());
            }

            return pages;
        }

        private void ComputePaginationLayout()
        {
            int configuredCols = GetConfiguredColumns();
            int configuredRows = Math.Clamp(ApplicationOptions.PageRows, 0, 10);
            bool oneCategoryPerPage = ApplicationOptions.IsOneCategoryPerPageEnabled && HasCategoryHeaders();

            _pages.Clear();
            if ((configuredRows > 0 || oneCategoryPerPage) && _probes.Count > 0)
            {
                _pages.AddRange(BuildCategoryPages(_probes, configuredCols, configuredRows, oneCategoryPerPage));

                ProbeGrid.AnalyzeLayout(_probes, configuredCols, out _, out _, out int maxSectionCards);
                ColumnCount.Tag = _pages.Count > 1
                    ? configuredCols
                    : Math.Min(configuredCols, Math.Max(1, maxSectionCards));
                PageGridRows = _pages.Count > 1 && configuredRows > 0 ? configuredRows : 0;
            }
            else
            {
                _pages.Add(_probes.ToList());

                ProbeGrid.AnalyzeLayout(_probes, configuredCols, out _, out _, out int maxSectionCards);
                ColumnCount.Tag = Math.Min(configuredCols, Math.Max(1, maxSectionCards));
                PageGridRows = 0;
            }

            _cameraPages.Clear();
            _cameraPages.AddRange(BuildCameraPages());

            if (HasRotatingCameraPages)
            {
                _isManualCameraView = false;
                _totalPages = Math.Max(1, _pages.Count + _cameraPages.Count);
                _currentPageIndex = Math.Clamp(_currentPageIndex, 0, _totalPages - 1);
            }
            else
            {
                if (!HasActiveCameras)
                {
                    _isManualCameraView = false;
                }
                _totalPages = Math.Max(1, _pages.Count);
                _currentPageIndex = Math.Clamp(_currentPageIndex, 0, _totalPages - 1);
            }
        }

        private void RefreshPagination(bool animate, int direction = 0)
        {
            ComputePaginationLayout();
            SyncActivePageContent(animate, direction);
            InvalidateProbeGridLayout();
            UpdatePageRotationTimer();
            RefreshGridPanelVisuals();
            RefreshCameraMenuState();
            RefreshPaginationStatusBar();
            RefreshResponsiveCardLayout();
        }

        private void SyncActivePageContent(bool animate, int direction)
        {
            if (IsCurrentPageCameraPage && _cameraPages.Count > 0)
            {
                int camPageIndex = _isManualCameraView
                    ? Math.Clamp(_manualCameraPageIndex, 0, _cameraPages.Count - 1)
                    : Math.Clamp(_currentPageIndex - _pages.Count, 0, _cameraPages.Count - 1);
                List<CameraFeed> camFeeds = _cameraPages[camPageIndex];

                ProbeItemsControl.Visibility = Visibility.Collapsed;
                CameraPageContainer.Visibility = Visibility.Visible;

                RenderCameraPage(camFeeds, camPageIndex);
                UpdateVisibleCamerasForCurrentPage();

                if (animate && direction != 0 && CameraPageTranslateTransform != null)
                {
                    AnimateLateralCameraSlide(direction);
                }
            }
            else
            {
                if (CameraPageContainer != null)
                {
                    CameraPageContainer.Visibility = Visibility.Collapsed;
                }
                if (ProbeItemsControl != null)
                {
                    ProbeItemsControl.Visibility = Visibility.Visible;
                }

                UpdateVisibleCamerasForCurrentPage();
                SyncVisibleProbes(animate, direction);
            }
        }

        private void UpdateVisibleCamerasForCurrentPage()
        {
            if (_cameraMonitorService == null)
            {
                return;
            }

            bool windowShowing = IsVisible && !_isHiddenToTray && WindowState != WindowState.Minimized;
            if (windowShowing && IsCurrentPageCameraPage && _cameraPages.Count > 0)
            {
                int camPageIndex = _isManualCameraView
                    ? Math.Clamp(_manualCameraPageIndex, 0, _cameraPages.Count - 1)
                    : Math.Clamp(_currentPageIndex - _pages.Count, 0, _cameraPages.Count - 1);
                _cameraMonitorService.SetVisibleCameras(_cameraPages[camPageIndex].Select(f => f.Id));
            }
            else
            {
                _cameraMonitorService.SetVisibleCameras(Array.Empty<string>());
            }
        }

        private void RenderCameraPage(List<CameraFeed> feeds, int camPageIndex)
        {
            if (CameraCardsGrid == null)
            {
                return;
            }

            int configCols = Math.Clamp(ApplicationOptions.CameraGridColumns, 1, 4);
            int configRows = Math.Clamp(ApplicationOptions.CameraGridRows, 1, 4);
            int count = feeds.Count;

            int effectiveCols;
            int effectiveRows;
            if (count <= 1)
            {
                effectiveCols = 1;
                effectiveRows = 1;
            }
            else if (ActualHeight > ActualWidth && count == 2 && configRows >= 2)
            {
                // On vertical TVs, stack 2 cameras vertically for a much larger 16:9 image.
                effectiveCols = 1;
                effectiveRows = 2;
            }
            else
            {
                effectiveCols = Math.Min(configCols, count);
                effectiveRows = Math.Min(configRows, (count + effectiveCols - 1) / effectiveCols);
            }

            int targetCols = Math.Max(1, effectiveCols);
            int targetRows = Math.Max(1, effectiveRows);
            CameraCardsGrid.Columns = targetCols;
            CameraCardsGrid.Rows = targetRows;

            bool sameCards = CameraCardsGrid.Children.Count == feeds.Count;
            if (sameCards)
            {
                for (int i = 0; i < feeds.Count; i++)
                {
                    if (!(CameraCardsGrid.Children[i] is CameraCardControl existing) || !ReferenceEquals(existing.DataContext, feeds[i]))
                    {
                        sameCards = false;
                        break;
                    }
                }
            }

            if (!sameCards)
            {
                CameraCardsGrid.Children.Clear();

                foreach (CameraFeed feed in feeds)
                {
                    CameraCardControl card = new CameraCardControl
                    {
                        DataContext = feed
                    };
                    card.SetBinding(
                        CameraCardControl.IsDownPulseEnabledProperty,
                        new Binding(nameof(IsDownPulseEnabled)) { Source = this });
                    card.CameraClicked += CameraCard_CameraClicked;
                    card.RefreshRequested += CameraCard_RefreshRequested;
                    CameraCardsGrid.Children.Add(card);
                }
            }

            if (CameraPageHeaderTitle != null)
            {
                CameraPageHeaderTitle.Text = _cameraPages.Count > 1
                    ? $"Cameras ({camPageIndex + 1}/{_cameraPages.Count})"
                    : "Cameras";
            }
            if (CameraPageHeaderSubtitle != null)
            {
                int online = feeds.Count(f => f.Status == ProbeStatus.Up);
                CameraPageHeaderSubtitle.Text = $"{online}/{feeds.Count} online";
            }
        }

        private void AnimateLateralCameraSlide(int direction)
        {
            double startX = direction > 0 ? 52.0 : -52.0;
            DoubleAnimation slide = new DoubleAnimation
            {
                From = startX,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(220),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            DoubleAnimation fade = new DoubleAnimation
            {
                From = 0.78,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            CameraPageTranslateTransform.BeginAnimation(TranslateTransform.XProperty, slide);
            CameraPageContainer.BeginAnimation(OpacityProperty, fade);
        }

        private void CameraCard_CameraClicked(object sender, CameraFeed feed)
        {
            if (feed == null)
            {
                return;
            }

            CameraZoomWindow zoomWnd = new CameraZoomWindow(feed, _cameraMonitorService)
            {
                Owner = this
            };
            zoomWnd.ShowDialog();
        }

        private void CameraCard_RefreshRequested(object sender, CameraFeed feed)
        {
            if (feed != null)
            {
                _cameraMonitorService.TriggerRefresh(feed.Id);
            }
        }

        private void CameraMonitorService_FeedStatusChanged(object sender, CameraFeedStatusChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsCurrentPageCameraPage && CameraPageHeaderSubtitle != null && _cameraPages.Count > 0)
                {
                    int camPageIndex = _isManualCameraView
                        ? Math.Clamp(_manualCameraPageIndex, 0, _cameraPages.Count - 1)
                        : Math.Clamp(_currentPageIndex - _pages.Count, 0, _cameraPages.Count - 1);
                    List<CameraFeed> feeds = _cameraPages[camPageIndex];
                    int online = feeds.Count(f => f.Status == ProbeStatus.Up);
                    CameraPageHeaderSubtitle.Text = $"{online}/{feeds.Count} online";
                }

                RefreshPaginationStatusBar();
                RefreshNocStatusBar();
            }));
        }

        private void SyncCamerasFromConfiguration()
        {
            _cameraMonitorService?.SyncWithConfiguration(ApplicationOptions.Cameras);
            RefreshCameraMenuState();
            if (IsLoaded)
            {
                RefreshPagination(animate: false);
            }
        }

        private void RefreshCameraMenuState()
        {
            int enabledCount = _cameraMonitorService?.ActiveFeeds.Count ?? 0;
            int totalCount = ApplicationOptions.Cameras.Count;
            string badgeText = enabledCount > 0
                ? enabledCount.ToString()
                : (totalCount > 0 ? $"0/{totalCount}" : string.Empty);

            if (ManageCamerasMenu != null)
            {
                ManageCamerasMenu.InputGestureText = badgeText;
            }
            if (OverflowManageCamerasMenu != null)
            {
                OverflowManageCamerasMenu.InputGestureText = badgeText;
            }
            if (GoToCameraPageMenu != null)
            {
                GoToCameraPageMenu.Visibility = enabledCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                GoToCameraPageMenu.InputGestureText = enabledCount > 0 ? enabledCount.ToString() : string.Empty;
            }

            RefreshGridCameraControls();
        }

        private void AddMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            RefreshCameraMenuState();
        }

        private void ViewMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            RefreshCameraMenuState();
            RefreshQuickThemeMenu();
        }

        private void MainOverflowMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            RefreshCameraMenuState();
        }

        private void ManageCameras_Click(object sender, RoutedEventArgs e)
        {
            ManageCamerasWindow wnd = new ManageCamerasWindow
            {
                Owner = this
            };
            wnd.ShowDialog();
            if (wnd.CamerasChanged)
            {
                SyncCamerasFromConfiguration();
            }
        }

        private void AddCameraQuick_Click(object sender, RoutedEventArgs e)
        {
            CameraEditWindow editWnd = new CameraEditWindow
            {
                Owner = this
            };
            if (editWnd.ShowDialog() == true && editWnd.ResultCamera != null)
            {
                ApplicationOptions.Cameras.Add(editWnd.ResultCamera);
                ConfigFile.SaveCameras();
                SyncCamerasFromConfiguration();

                if (editWnd.ResultCamera.IsEnabled)
                {
                    JumpToFirstCameraPage();
                }
            }
        }

        private void GoToCameraPage_Click(object sender, RoutedEventArgs e)
        {
            JumpToFirstCameraPage();
        }

        private void JumpToFirstCameraPage()
        {
            if (!HasActiveCameras || _cameraPages.Count == 0)
            {
                return;
            }

            if (HasRotatingCameraPages)
            {
                _isManualCameraView = false;
                int target = _pages.Count;
                if (target != _currentPageIndex)
                {
                    int dir = target >= _currentPageIndex ? 1 : -1;
                    GoToPage(target, dir, resetTimer: true);
                }
            }
            else
            {
                _isManualCameraView = true;
                _manualCameraPageIndex = 0;
                SyncActivePageContent(animate: true, direction: 1);
                UpdatePageRotationTimer();
                RefreshPaginationStatusBar();
            }
        }

        private void BackToHostsPage_Click(object sender, RoutedEventArgs e)
        {
            if (_isManualCameraView)
            {
                _isManualCameraView = false;
                SyncActivePageContent(animate: true, direction: -1);
                UpdatePageRotationTimer();
                RefreshPaginationStatusBar();
            }
            else if (_currentPageIndex >= _pages.Count)
            {
                GoToPage(0, direction: -1, resetTimer: true);
            }
        }

        private void GridCamerasInRotation_Click(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingGridControls)
            {
                return;
            }

            ApplicationOptions.IsCameraPagesInRotationEnabled = GridCamerasInRotationCheckBox.IsChecked == true;
            _isManualCameraView = false;
            ConfigFile.SaveCameras();
            RefreshPagination(animate: false);
        }

        private void GridCameraPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                string[] parts = tag.Split('x');
                if (parts.Length == 2
                    && int.TryParse(parts[0], out int cols)
                    && int.TryParse(parts[1], out int rows))
                {
                    ApplicationOptions.CameraGridColumns = Math.Clamp(cols, 1, 4);
                    ApplicationOptions.CameraGridRows = Math.Clamp(rows, 1, 4);
                    ConfigFile.SaveCameras();
                    RefreshPagination(animate: false);
                }
            }
        }

        private void SyncVisibleProbes(bool animate, int direction)
        {
            List<Probe> pageItems = _pages.Count > 0 && _currentPageIndex >= 0 && _currentPageIndex < _pages.Count
                ? _pages[_currentPageIndex]
                : new List<Probe>();

            bool differs = _visibleProbes.Count != pageItems.Count;
            if (!differs)
            {
                for (int i = 0; i < pageItems.Count; i++)
                {
                    if (!ReferenceEquals(_visibleProbes[i], pageItems[i]))
                    {
                        differs = true;
                        break;
                    }
                }
            }

            if (differs)
            {
                _visibleProbes.Clear();
                foreach (Probe item in pageItems)
                {
                    _visibleProbes.Add(item);
                }

                if (animate && direction != 0 && ProbePageTranslateTransform != null)
                {
                    AnimateLateralPageSlide(direction);
                }
            }
        }

        private void InvalidateProbeGridLayout()
        {
            ProbeGrid grid = FindVisualChild<ProbeGrid>(ProbeItemsControl);
            grid?.InvalidateMeasure();
        }

        private void AnimateLateralPageSlide(int direction)
        {
            double startX = direction > 0 ? 52.0 : -52.0;
            DoubleAnimation slide = new DoubleAnimation
            {
                From = startX,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(220),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            DoubleAnimation fade = new DoubleAnimation
            {
                From = 0.72,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            ProbePageTranslateTransform.BeginAnimation(TranslateTransform.XProperty, slide);
            ProbeItemsControl.BeginAnimation(OpacityProperty, fade);
        }

        private void GoToPage(int targetPage, int direction, bool resetTimer)
        {
            if (_totalPages <= 1)
            {
                return;
            }

            _isManualCameraView = false;
            int wrapped = ((targetPage % _totalPages) + _totalPages) % _totalPages;
            if (wrapped == _currentPageIndex)
            {
                return;
            }

            _currentPageIndex = wrapped;
            SyncActivePageContent(animate: true, direction: direction);
            UpdatePageRotationTimer();
            RefreshPaginationStatusBar();
            RefreshResponsiveCardLayout();

            if (resetTimer && _pageRotationTimer.IsEnabled)
            {
                _pageRotationTimer.Stop();
                _pageRotationTimer.Start();
            }
        }

        private void UpdatePageRotationTimer()
        {
            if (_pageRotationTimer == null)
            {
                return;
            }

            int baseSec = Math.Clamp(ApplicationOptions.PageRotationIntervalSeconds, 3, 3600);
            int camSec = ApplicationOptions.CameraPageRotationIntervalSeconds;
            int intervalSec = (IsCurrentPageCameraPage && camSec >= 3)
                ? Math.Clamp(camSec, 3, 3600)
                : baseSec;

            TimeSpan interval = TimeSpan.FromSeconds(intervalSec);
            if (_pageRotationTimer.Interval != interval)
            {
                _pageRotationTimer.Interval = interval;
            }

            bool shouldRun = IsPagedMode
                && _totalPages > 1
                && !_isManualCameraView
                && ApplicationOptions.IsPageRotationEnabled
                && !_isRotationPausedByUser;

            if (shouldRun)
            {
                if (!_pageRotationTimer.IsEnabled)
                {
                    _pageRotationTimer.Start();
                }
            }
            else
            {
                if (_pageRotationTimer.IsEnabled)
                {
                    _pageRotationTimer.Stop();
                }
            }
        }

        private void PageRotationTimer_Tick(object sender, EventArgs e)
        {
            // Pause briefly if the user is dragging a card or interacting with any top-bar menu.
            if (_draggedProbe != null
                || (MainMenuBar != null && MainMenuBar.Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen)))
            {
                return;
            }

            if (IsPagedMode && _totalPages > 1 && !_isManualCameraView)
            {
                GoToPage(_currentPageIndex + 1, direction: 1, resetTimer: false);
            }
        }

        private int CountDownOnPage(int pageIndex)
        {
            if (pageIndex < 0)
            {
                return 0;
            }

            if (pageIndex < _pages.Count)
            {
                int down = 0;
                foreach (Probe p in _pages[pageIndex])
                {
                    if (p != null && !p.IsComment && (p.Status == ProbeStatus.Down || p.Status == ProbeStatus.Error))
                    {
                        down++;
                    }
                }
                return down;
            }

            int camIdx = pageIndex - _pages.Count;
            if (camIdx >= 0 && camIdx < _cameraPages.Count)
            {
                return _cameraPages[camIdx].Count(c => c.Status == ProbeStatus.Down || c.Status == ProbeStatus.Error);
            }

            return 0;
        }

        private string GetPageCategoryLabel(int pageIndex)
        {
            if (pageIndex < 0)
            {
                return string.Empty;
            }

            if (pageIndex >= _pages.Count)
            {
                int camIdx = pageIndex - _pages.Count;
                if (camIdx >= 0 && camIdx < _cameraPages.Count)
                {
                    return _cameraPages.Count > 1
                        ? $"Cameras {camIdx + 1}/{_cameraPages.Count}"
                        : "Cameras";
                }
                return string.Empty;
            }

            List<string> headers = _pages[pageIndex]
                .Where(ProbeGrid.IsCategoryProbe)
                .Select(p => p.CommentText)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (headers.Count != 1)
            {
                return string.Empty;
            }

            string label = headers[0].Trim();
            return label.Length > 24 ? label.Substring(0, 23) + "…" : label;
        }

        private void RefreshPaginationStatusBar()
        {
            if (StatusBarPaginationChip == null)
            {
                return;
            }

            bool showPager = IsPagedMode && _totalPages > 1 && !_isManualCameraView;
            StatusBarPaginationChip.Visibility = showPager ? Visibility.Visible : Visibility.Collapsed;
            if (!showPager)
            {
                return;
            }

            string activeCategoryLabel = GetPageCategoryLabel(_currentPageIndex);
            bool showSuffix = !string.IsNullOrEmpty(activeCategoryLabel)
                && (ApplicationOptions.IsOneCategoryPerPageEnabled || IsCurrentPageCameraPage);
            string fullCounterText = showSuffix
                ? $"{_currentPageIndex + 1}/{_totalPages} · {activeCategoryLabel}"
                : $"{_currentPageIndex + 1}/{_totalPages}";
            StatusBarPageCounterText.Text = fullCounterText;
            StatusBarPageCounterText.ToolTip = $"Página {fullCounterText}";

            Brush accentBrush = (Brush)FindResource("Theme.Accent");
            Brush downBrush = (Brush)FindResource("Theme.Status.Accent.Down");
            Brush idleBrush = (Brush)FindResource("Theme.Status.Accent.Inactive");
            Brush textSecondary = (Brush)FindResource("Theme.Text.Secondary");

            StatusBarPageDotsPanel.Children.Clear();
            if (_totalPages <= 10)
            {
                for (int i = 0; i < _totalPages; i++)
                {
                    int pageIndex = i;
                    bool isCurrent = pageIndex == _currentPageIndex;
                    int downOnPage = CountDownOnPage(pageIndex);
                    string pageCat = GetPageCategoryLabel(pageIndex);
                    string pageTitle = string.IsNullOrEmpty(pageCat)
                        ? $"Página {pageIndex + 1}"
                        : $"Página {pageIndex + 1} · {pageCat}";

                    Border dot = new Border
                    {
                        Width = isCurrent ? 14 : 7,
                        Height = 7,
                        CornerRadius = new CornerRadius(3.5),
                        Margin = new Thickness(2, 0, 2, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Cursor = Cursors.Hand,
                        Background = downOnPage > 0
                            ? downBrush
                            : (isCurrent ? accentBrush : idleBrush),
                        Opacity = isCurrent || downOnPage > 0 ? 1.0 : 0.65,
                        ToolTip = downOnPage > 0
                            ? $"{pageTitle} ({downOnPage} offline)"
                            : pageTitle
                    };
                    dot.MouseLeftButtonUp += (s, e) =>
                    {
                        int dir = pageIndex >= _currentPageIndex ? 1 : -1;
                        GoToPage(pageIndex, dir, resetTimer: true);
                        e.Handled = true;
                    };
                    StatusBarPageDotsPanel.Children.Add(dot);
                }
            }

            bool isRotating = ApplicationOptions.IsPageRotationEnabled && !_isRotationPausedByUser;
            StatusBarRotateToggleButton.Content = isRotating ? "❚❚" : "►";
            StatusBarRotateToggleButton.Foreground = isRotating ? accentBrush : textSecondary;
            StatusBarRotateToggleButton.ToolTip = isRotating
                ? $"Pausar rotação automática ({ApplicationOptions.PageRotationIntervalSeconds}s) - Ctrl+P"
                : $"Retomar rotação automática ({ApplicationOptions.PageRotationIntervalSeconds}s) - Ctrl+P";
        }

        private void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            GoToPage(_currentPageIndex - 1, direction: -1, resetTimer: true);
        }

        private void NextPage_Click(object sender, RoutedEventArgs e)
        {
            GoToPage(_currentPageIndex + 1, direction: 1, resetTimer: true);
        }

        private void NextPageExecute(object sender, ExecutedRoutedEventArgs e)
        {
            GoToPage(_currentPageIndex + 1, direction: 1, resetTimer: true);
        }

        private void PrevPageExecute(object sender, ExecutedRoutedEventArgs e)
        {
            GoToPage(_currentPageIndex - 1, direction: -1, resetTimer: true);
        }

        private void TogglePageRotation_Click(object sender, RoutedEventArgs e)
        {
            TogglePageRotation();
        }

        private void TogglePageRotationExecute(object sender, ExecutedRoutedEventArgs e)
        {
            TogglePageRotation();
        }

        private void TogglePageRotation()
        {
            if (!IsPagedMode || _totalPages <= 1)
            {
                return;
            }

            if (!ApplicationOptions.IsPageRotationEnabled)
            {
                ApplicationOptions.IsPageRotationEnabled = true;
                _isRotationPausedByUser = false;
                TrySaveVisualPreferences();
            }
            else
            {
                _isRotationPausedByUser = !_isRotationPausedByUser;
            }

            UpdatePageRotationTimer();
            RefreshGridPanelVisuals();
            RefreshPaginationStatusBar();
        }

        private void DownAlertManager_ProbeWentDown(object sender, Probe probe)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshPaginationStatusBar();
                if (!ApplicationOptions.IsJumpToDownPageEnabled || !IsPagedMode || _totalPages <= 1)
                {
                    return;
                }

                int targetPage = _pages.FindIndex(pg => pg.Contains(probe));
                if (targetPage != _currentPageIndex && targetPage >= 0 && targetPage < _totalPages)
                {
                    int direction = targetPage > _currentPageIndex ? 1 : -1;
                    GoToPage(targetPage, direction, resetTimer: true);
                }
            }));
        }

        private void DownAlertManager_CameraWentDown(object sender, CameraFeed feed)
        {
            if (feed == null)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshPaginationStatusBar();
                RefreshNocStatusBar();

                if (!ApplicationOptions.IsJumpToDownPageEnabled || _cameraPages.Count == 0)
                {
                    return;
                }

                int camIdx = _cameraPages.FindIndex(pg =>
                    pg.Any(f => string.Equals(f.Id, feed.Id, StringComparison.OrdinalIgnoreCase)));
                if (camIdx < 0)
                {
                    return;
                }

                if (HasRotatingCameraPages && IsPagedMode && _totalPages > 1)
                {
                    int targetPage = _pages.Count + camIdx;
                    if (targetPage != _currentPageIndex && targetPage >= 0 && targetPage < _totalPages)
                    {
                        int direction = targetPage > _currentPageIndex ? 1 : -1;
                        GoToPage(targetPage, direction, resetTimer: true);
                    }
                }
                else if (_isManualCameraView && camIdx != _manualCameraPageIndex)
                {
                    int direction = camIdx > _manualCameraPageIndex ? 1 : -1;
                    _manualCameraPageIndex = camIdx;
                    SyncActivePageContent(animate: true, direction: direction);
                    RefreshPaginationStatusBar();
                }
            }));
        }

        private void StatusBarCamerasChip_Click(object sender, RoutedEventArgs e)
        {
            if (!HasActiveCameras || _cameraPages.Count == 0)
            {
                return;
            }

            // If currently on a camera page, jump back to hosts; otherwise jump to an offline camera page (or first camera page).
            if (IsCurrentPageCameraPage)
            {
                BackToHostsPage_Click(sender, e);
                return;
            }

            int downCamPage = _cameraPages.FindIndex(pg => pg.Any(f => f.IsOffline));
            int targetCamIdx = downCamPage >= 0 ? downCamPage : 0;

            if (HasRotatingCameraPages)
            {
                _isManualCameraView = false;
                int targetPage = _pages.Count + targetCamIdx;
                if (targetPage != _currentPageIndex)
                {
                    int dir = targetPage >= _currentPageIndex ? 1 : -1;
                    GoToPage(targetPage, dir, resetTimer: true);
                }
            }
            else
            {
                _isManualCameraView = true;
                _manualCameraPageIndex = targetCamIdx;
                SyncActivePageContent(animate: true, direction: 1);
                UpdatePageRotationTimer();
                RefreshPaginationStatusBar();
            }
        }

        private void SetUiZoomPercent(int zoomPercent)
        {
            int clamped = Math.Clamp(zoomPercent, 75, 180);
            if (clamped == ApplicationOptions.UiZoomPercent)
            {
                return;
            }

            ApplicationOptions.UiZoomPercent = clamped;
            RefreshViewModes();
            TrySaveVisualPreferences();
        }

        private void ZoomInExecute(object sender, ExecutedRoutedEventArgs e)
        {
            SetUiZoomPercent(ApplicationOptions.UiZoomPercent + 10);
        }

        private void ZoomOutExecute(object sender, ExecutedRoutedEventArgs e)
        {
            SetUiZoomPercent(ApplicationOptions.UiZoomPercent - 10);
        }

        private void ZoomResetExecute(object sender, ExecutedRoutedEventArgs e)
        {
            SetUiZoomPercent(100);
        }

        private void ZoomSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingZoomSlider || !IsLoaded)
            {
                return;
            }

            SetUiZoomPercent((int)Math.Round(e.NewValue));
        }

        private void ZoomPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag && int.TryParse(tag, out int percent))
            {
                SetUiZoomPercent(percent);
            }
        }

        private void StatusBarLastEvent_Click(object sender, RoutedEventArgs e)
        {
            StatusHistoryExecute(null, null);
        }

        private void RefreshNocStatusBar()
        {
            if (NocStatusBar == null || !ApplicationOptions.IsStatusBarVisible)
            {
                return;
            }

            DateTime now = DateTime.Now;
            StatusBarClockText.Text = now.ToString("HH:mm:ss");
            StatusBarDateText.Text = now.ToString("dd/MM");

            int totalMonitored = 0;
            int upCount = 0;
            int downCount = 0;
            int warnCount = 0;
            int idleCount = 0;

            double latencySum = 0;
            int latencySamples = 0;
            long peakLatency = 0;
            ulong totalSent = 0;
            ulong totalLost = 0;

            foreach (Probe probe in _probes)
            {
                if (probe == null || probe.IsComment || string.IsNullOrWhiteSpace(probe.Hostname))
                {
                    continue;
                }

                totalMonitored++;
                switch (probe.Status)
                {
                    case ProbeStatus.Up:
                        upCount++;
                        break;
                    case ProbeStatus.Down:
                    case ProbeStatus.Error:
                        downCount++;
                        break;
                    case ProbeStatus.Indeterminate:
                    case ProbeStatus.LatencyHigh:
                        warnCount++;
                        break;
                    default:
                        idleCount++;
                        break;
                }

                if (probe.Type == ProbeType.Ping && probe.Statistics != null)
                {
                    totalSent += probe.Statistics.Sent;
                    totalLost += probe.Statistics.Lost;

                    if (probe.Statistics.LastLatency.HasValue && !probe.Statistics.LastWasTimeout)
                    {
                        long last = probe.Statistics.LastLatency.Value;
                        latencySum += last;
                        latencySamples++;
                        if (last > peakLatency)
                        {
                            peakLatency = last;
                        }
                    }
                }
            }

            int camTotal = 0;
            int camUp = 0;
            int camDown = 0;
            int camWarn = 0;

            if (_cameraMonitorService != null)
            {
                foreach (CameraFeed feed in _cameraMonitorService.ActiveFeeds)
                {
                    if (feed == null)
                    {
                        continue;
                    }

                    camTotal++;
                    totalMonitored++;
                    switch (feed.Status)
                    {
                        case ProbeStatus.Up:
                            camUp++;
                            upCount++;
                            break;
                        case ProbeStatus.Down:
                        case ProbeStatus.Error:
                            camDown++;
                            downCount++;
                            break;
                        case ProbeStatus.Indeterminate:
                            camWarn++;
                            warnCount++;
                            break;
                        default:
                            idleCount++;
                            break;
                    }
                }
            }

            // Availability / health gauge.
            int activeTracked = upCount + downCount + warnCount;
            double healthRatio = activeTracked > 0 ? (double)(upCount + warnCount) / activeTracked : 0.0;
            double healthPercent = activeTracked > 0 ? healthRatio * 100.0 : 0.0;

            System.Windows.Media.Brush accentUp = (System.Windows.Media.Brush)FindResource("Theme.Status.Accent.Up");
            System.Windows.Media.Brush accentDown = (System.Windows.Media.Brush)FindResource("Theme.Status.Accent.Down");
            System.Windows.Media.Brush accentWarn = (System.Windows.Media.Brush)FindResource("Theme.Status.Accent.Indeterminate");
            System.Windows.Media.Brush accentIdle = (System.Windows.Media.Brush)FindResource("Theme.Status.Accent.Inactive");
            System.Windows.Media.Brush textPrimary = (System.Windows.Media.Brush)FindResource("Theme.Text");
            System.Windows.Media.Brush textSecondary = (System.Windows.Media.Brush)FindResource("Theme.Text.Secondary");
            System.Windows.Media.Brush cardBg = (System.Windows.Media.Brush)FindResource("Theme.Card.Background");
            System.Windows.Media.Brush cardBorder = (System.Windows.Media.Brush)FindResource("Theme.Card.Border");
            System.Windows.Media.Brush downBadgeBg = (System.Windows.Media.Brush)FindResource("Theme.Status.Badge.Down.Background");

            System.Windows.Media.Brush healthBrush = activeTracked == 0
                ? accentIdle
                : (downCount > 0 ? accentDown : (warnCount > 0 ? accentWarn : accentUp));

            StatusBarHealthDot.Fill = healthBrush;
            StatusBarHealthPercentText.Foreground = healthBrush;
            StatusBarHealthPercentText.Text = activeTracked > 0
                ? (healthPercent >= 99.95 ? "100%" : $"{healthPercent:0.0}%")
                : "--";
            StatusBarHealthBarFill.Background = healthBrush;
            StatusBarHealthBarFill.Width = Math.Round(StatusBarHealthBarTrack.Width * healthRatio, 1);
            StatusBarHealthRatioText.Text = $"{upCount}/{totalMonitored}";

            // Status stat panels.
            StatusBarUpCountText.Text = upCount.ToString();
            StatusBarDownCountText.Text = downCount.ToString();
            if (downCount > 0)
            {
                StatusBarDownChip.Background = downBadgeBg;
                StatusBarDownChip.BorderBrush = accentDown;
                StatusBarDownCountText.Foreground = accentDown;
                StatusBarDownLabelText.Foreground = accentDown;
            }
            else
            {
                StatusBarDownChip.Background = cardBg;
                StatusBarDownChip.BorderBrush = cardBorder;
                StatusBarDownCountText.Foreground = textSecondary;
                StatusBarDownLabelText.Foreground = textSecondary;
            }

            StatusBarWarnCountText.Text = warnCount.ToString();
            StatusBarWarnChip.Visibility = warnCount > 0 ? Visibility.Visible : Visibility.Collapsed;

            StatusBarIdleCountText.Text = idleCount.ToString();
            StatusBarIdleChip.Visibility = idleCount > 0 ? Visibility.Visible : Visibility.Collapsed;

            // Dedicated clickable Cameras summary chip.
            if (StatusBarCamerasChip != null)
            {
                if (camTotal > 0)
                {
                    StatusBarCamerasChip.Visibility = Visibility.Visible;
                    StatusBarCamerasCountText.Text = $"{camUp}/{camTotal}";
                    if (camDown > 0)
                    {
                        StatusBarCamerasChip.Background = downBadgeBg;
                        StatusBarCamerasChip.BorderBrush = accentDown;
                        StatusBarCamerasDot.Fill = accentDown;
                        StatusBarCamerasCountText.Foreground = accentDown;
                        StatusBarCamerasLabelText.Foreground = accentDown;
                    }
                    else if (camWarn > 0)
                    {
                        StatusBarCamerasChip.Background = cardBg;
                        StatusBarCamerasChip.BorderBrush = accentWarn;
                        StatusBarCamerasDot.Fill = accentWarn;
                        StatusBarCamerasCountText.Foreground = accentWarn;
                        StatusBarCamerasLabelText.Foreground = textSecondary;
                    }
                    else
                    {
                        StatusBarCamerasChip.Background = cardBg;
                        StatusBarCamerasChip.BorderBrush = cardBorder;
                        StatusBarCamerasDot.Fill = accentUp;
                        StatusBarCamerasCountText.Foreground = accentUp;
                        StatusBarCamerasLabelText.Foreground = textSecondary;
                    }

                    StatusBarCamerasChip.ToolTip = camDown > 0
                        ? $"Cameras: {camUp}/{camTotal} online ({camDown} offline)\nClick to jump to Cameras"
                        : $"Cameras: {camUp}/{camTotal} online\nClick to toggle Cameras page";
                }
                else
                {
                    StatusBarCamerasChip.Visibility = Visibility.Collapsed;
                }
            }

            // Latency telemetry.
            if (latencySamples > 0)
            {
                double avgMs = latencySum / latencySamples;
                StatusBarAvgLatencyText.Text = avgMs < 1.0 ? "<1 ms" : $"{avgMs:0} ms";
                StatusBarMaxLatencyText.Text = peakLatency < 1 ? "<1 ms" : $"{peakLatency} ms";
            }
            else
            {
                StatusBarAvgLatencyText.Text = "--";
                StatusBarMaxLatencyText.Text = "--";
            }

            // Packet loss telemetry.
            if (totalSent > 0)
            {
                double lossPct = (double)totalLost * 100.0 / totalSent;
                StatusBarLossText.Text = lossPct == 0 ? "0.0%" : $"{lossPct:0.0}%";
                StatusBarLossText.Foreground = lossPct >= 5.0 ? accentDown : (lossPct > 0.0 ? accentWarn : textPrimary);
            }
            else
            {
                StatusBarLossText.Text = "0.0%";
                StatusBarLossText.Foreground = textSecondary;
            }

            // Latest alert event from status log.
            Models.StatusChange latestAlert = null;
            for (int i = Probe.StatusChangeLog.Count - 1; i >= 0; i--)
            {
                Models.StatusChange entry = Probe.StatusChangeLog[i];
                if (entry.Status == ProbeStatus.Down
                    || entry.Status == ProbeStatus.Up
                    || entry.Status == ProbeStatus.LatencyHigh
                    || entry.Status == ProbeStatus.LatencyNormal)
                {
                    if (!entry.HasStatusBeenCleared || entry.Status == ProbeStatus.Down || entry.Status == ProbeStatus.LatencyHigh)
                    {
                        latestAlert = entry;
                        break;
                    }
                    if (latestAlert == null)
                    {
                        latestAlert = entry;
                    }
                }
            }

            if (latestAlert != null)
            {
                string hostName = !string.IsNullOrWhiteSpace(latestAlert.Alias)
                    ? latestAlert.Alias
                    : latestAlert.Hostname;
                string statusText = latestAlert.Status == ProbeStatus.Down ? "OFFLINE"
                    : latestAlert.Status == ProbeStatus.Up ? "ONLINE"
                    : latestAlert.Status == ProbeStatus.LatencyHigh ? "HIGH MS"
                    : "NORMAL";
                StatusBarLastEventDot.Fill = latestAlert.Status == ProbeStatus.Down ? accentDown
                    : latestAlert.Status == ProbeStatus.Up ? accentUp
                    : accentWarn;
                StatusBarLastEventText.Text = $"{latestAlert.Timestamp:HH:mm} · {hostName} ({statusText})";
                StatusBarLastEventText.Foreground = latestAlert.Status == ProbeStatus.Down ? accentDown : textPrimary;
                StatusBarLastEventButton.ToolTip = $"Ultimo evento: {latestAlert.Timestamp:HH:mm:ss} - {hostName} ({statusText})\nClique para abrir o Historico (F12)";
            }
            else
            {
                StatusBarLastEventDot.Fill = accentIdle;
                StatusBarLastEventText.Text = "Sem alertas";
                StatusBarLastEventText.Foreground = textSecondary;
                StatusBarLastEventButton.ToolTip = "Clique para abrir o Historico de Status (F12)";
            }

            RefreshPaginationStatusBar();
        }

        private void DownAlertManager_StateChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshAlarmMenu();
                RefreshNocStatusBar();
            }));
        }

        private void RefreshAlarmMenu()
        {
            if (StatusBarSilenceButton == null)
            {
                return;
            }

            if (!DownAlertManager.IsRepeatAlarmActive)
            {
                StatusBarSilenceButton.Visibility = Visibility.Collapsed;
                return;
            }

            int downCount = DownAlertManager.DownCount;
            bool isSilenced = DownAlertManager.IsSilenced;
            System.Windows.Media.Brush activeBrush = (System.Windows.Media.Brush)FindResource(
                isSilenced ? "Theme.Text.Secondary" : "Theme.Status.Accent.Down");

            StatusBarSilenceButton.Visibility = Visibility.Visible;
            StatusBarSilenceText.Text = isSilenced
                ? $"Silenciado ({downCount})"
                : $"Silenciar ({downCount})";
            StatusBarSilenceText.Foreground = activeBrush;
            StatusBarSilenceDot.Fill = activeBrush;
            StatusBarSilenceButton.Background = (System.Windows.Media.Brush)FindResource(
                isSilenced ? "Theme.Card.Background" : "Theme.Status.Badge.Down.Background");
            StatusBarSilenceButton.BorderBrush = (System.Windows.Media.Brush)FindResource(
                isSilenced ? "Theme.Card.Border" : "Theme.Status.Accent.Down");
        }

        private void SilenceAlarm_Click(object sender, RoutedEventArgs e)
        {
            DownAlertManager.ToggleSilence();
        }

        private void SilenceAlarmExecute(object sender, ExecutedRoutedEventArgs e)
        {
            DownAlertManager.ToggleSilence();
        }

        private void QuickTheme_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.Tag is string tag && Enum.TryParse(tag, out Configuration.ThemeMode mode))
            {
                ApplicationOptions.CustomThemeName = string.Empty;
                ApplicationOptions.Theme = mode;
                ThemeManager.SetMode(mode);
                RefreshQuickThemeMenu();
                RefreshProbeColors();
                RefreshProbeSpacing();
                TrySaveVisualPreferences();
            }
        }

        private static void TrySaveVisualPreferences()
        {
            try
            {
                if (ConfigFile.Exists())
                {
                    ConfigFile.Save();
                }
            }
            catch
            {
                // Ignore save errors when toggling quick visual options.
            }
        }

        private void RefreshColumnCount()
        {
            RefreshPagination(animate: false);
        }

        private void InitializeCommandBindings()
        {
            CommandBindings.Add(new CommandBinding(OptionsCommand, OptionsExecute));
            CommandBindings.Add(new CommandBinding(StartStopCommand, StartStopExecute));
            CommandBindings.Add(new CommandBinding(HelpCommand, HelpExecute));
            CommandBindings.Add(new CommandBinding(NewInstanceCommand, NewInstanceExecute));
            CommandBindings.Add(new CommandBinding(TracerouteCommand, TracerouteExecute));
            CommandBindings.Add(new CommandBinding(FloodHostCommand, FloodHostExecute));
            CommandBindings.Add(new CommandBinding(AddProbeCommand, AddProbeExecute));
            CommandBindings.Add(new CommandBinding(MultiInputCommand, MultiInputWindowExecute));
            CommandBindings.Add(new CommandBinding(StatusHistoryCommand, StatusHistoryExecute));
            CommandBindings.Add(new CommandBinding(FullScreenCommand, FullScreenExecute));
            CommandBindings.Add(new CommandBinding(SilenceAlarmCommand, SilenceAlarmExecute));
            CommandBindings.Add(new CommandBinding(ZoomInCommand, ZoomInExecute));
            CommandBindings.Add(new CommandBinding(ZoomOutCommand, ZoomOutExecute));
            CommandBindings.Add(new CommandBinding(ZoomResetCommand, ZoomResetExecute));
            CommandBindings.Add(new CommandBinding(NextPageCommand, NextPageExecute));
            CommandBindings.Add(new CommandBinding(PrevPageCommand, PrevPageExecute));
            CommandBindings.Add(new CommandBinding(TogglePageRotationCommand, TogglePageRotationExecute));
            
            InputBindings.Add(new InputBinding(
                OptionsCommand,
                new KeyGesture(Key.F10)));
            InputBindings.Add(new InputBinding(
                FullScreenCommand,
                new KeyGesture(Key.F11)));
            InputBindings.Add(new InputBinding(
                SilenceAlarmCommand,
                new KeyGesture(Key.M, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                NextPageCommand,
                new KeyGesture(Key.PageDown)));
            InputBindings.Add(new InputBinding(
                NextPageCommand,
                new KeyGesture(Key.Right, ModifierKeys.Alt)));
            InputBindings.Add(new InputBinding(
                PrevPageCommand,
                new KeyGesture(Key.PageUp)));
            InputBindings.Add(new InputBinding(
                PrevPageCommand,
                new KeyGesture(Key.Left, ModifierKeys.Alt)));
            InputBindings.Add(new InputBinding(
                TogglePageRotationCommand,
                new KeyGesture(Key.P, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                ZoomInCommand,
                new KeyGesture(Key.OemPlus, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                ZoomInCommand,
                new KeyGesture(Key.Add, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                ZoomOutCommand,
                new KeyGesture(Key.OemMinus, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                ZoomOutCommand,
                new KeyGesture(Key.Subtract, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                ZoomResetCommand,
                new KeyGesture(Key.D0, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                ZoomResetCommand,
                new KeyGesture(Key.NumPad0, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                StartStopCommand,
                new KeyGesture(Key.F5)));
            InputBindings.Add(new InputBinding(
                HelpCommand,
                new KeyGesture(Constants.HelpKeyBinding)));
            InputBindings.Add(new InputBinding(
                NewInstanceCommand,
                new KeyGesture(Key.N, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                TracerouteCommand,
                new KeyGesture(Key.T, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                FloodHostCommand,
                new KeyGesture(Key.F, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                AddProbeCommand,
                new KeyGesture(Key.A, ModifierKeys.Control)));
            InputBindings.Add(new InputBinding(
                MultiInputCommand,
                new KeyGesture(Key.F2)));
            InputBindings.Add(new InputBinding(
                StatusHistoryCommand,
                new KeyGesture(Constants.StatusHistoryKeyBinding)));

            OptionsMenu.Command = OptionsCommand;
            StartStopMenu.Command = StartStopCommand;
            HelpMenu.Command = HelpCommand;
            NewInstanceMenu.Command = NewInstanceCommand;
            TracerouteMenu.Command = TracerouteCommand;
            FloodHostMenu.Command = FloodHostCommand;
            AddProbeMenu.Command = AddProbeCommand;
            MultiInputMenu.Command = MultiInputCommand;
            StatusHistoryMenu.Command = StatusHistoryCommand;
        }

        public void AddProbe(int numberOfProbes = 1)
        {
            bool singleAdd = numberOfProbes == 1;
            Probe lastAdded = null;
            for (; numberOfProbes > 0; --numberOfProbes)
            {
                lastAdded = new Probe();
                _probes.Add(lastAdded);
            }

            // Probes fill the columns of a row before starting a new row.
            RefreshColumnCount();

            if (singleAdd && IsPagedMode && lastAdded != null)
            {
                int targetPage = _pages.FindIndex(pg => pg.Contains(lastAdded));
                if (targetPage >= 0 && targetPage != _currentPageIndex)
                {
                    _currentPageIndex = targetPage;
                    SyncVisibleProbes(animate: true, direction: 1);
                    RefreshPaginationStatusBar();
                    RefreshResponsiveCardLayout();
                }
            }
        }

        private string PromptCategoryName(string initialName, string windowTitle, string headerText)
        {
            RenameGroupWindow wnd = new RenameGroupWindow(
                groupName: initialName,
                windowTitle: windowTitle,
                headerText: headerText,
                emptyErrorMessage: "Please enter a name for the category.")
            {
                Owner = this
            };

            return wnd.ShowDialog() == true ? wnd.NewName : null;
        }

        private void AddCategory_Click(object sender, RoutedEventArgs e)
        {
            string name = PromptCategoryName(
                initialName: string.Empty,
                windowTitle: "New category",
                headerText: "Enter a name for the category");
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            Probe categoryProbe = new Probe { HostLine = $"# {name}" };
            _probes.Add(categoryProbe);
            RefreshPagination(animate: false);

            if (IsPagedMode)
            {
                int targetPage = _pages.FindIndex(pg => pg.Contains(categoryProbe));
                if (targetPage >= 0 && targetPage != _currentPageIndex)
                {
                    GoToPage(targetPage, targetPage > _currentPageIndex ? 1 : -1, resetTimer: true);
                }
            }
        }

        private void AddCategoryAbove_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Probe targetProbe))
            {
                return;
            }

            string name = PromptCategoryName(
                initialName: string.Empty,
                windowTitle: "New category",
                headerText: "Enter a name for the category");
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            int index = _probes.IndexOf(targetProbe);
            Probe categoryProbe = new Probe { HostLine = $"# {name}" };
            if (index >= 0)
            {
                _probes.Insert(index, categoryProbe);
            }
            else
            {
                _probes.Add(categoryProbe);
            }

            RefreshPagination(animate: false);
        }

        private void AddHostInCategory_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Probe categoryProbe))
            {
                return;
            }

            int catIndex = _probes.IndexOf(categoryProbe);
            if (catIndex < 0)
            {
                return;
            }

            int insertIndex = catIndex + 1;
            while (insertIndex < _probes.Count && !_probes[insertIndex].IsComment)
            {
                insertIndex++;
            }

            Probe newHost = new Probe();
            _probes.Insert(insertIndex, newHost);
            RefreshPagination(animate: false);

            if (IsPagedMode)
            {
                int targetPage = _pages.FindIndex(pg => pg.Contains(newHost));
                if (targetPage >= 0 && targetPage != _currentPageIndex)
                {
                    int direction = targetPage > _currentPageIndex ? 1 : -1;
                    _currentPageIndex = targetPage;
                    SyncVisibleProbes(animate: true, direction: direction);
                    RefreshPaginationStatusBar();
                    RefreshResponsiveCardLayout();
                }
            }

            Dispatcher.BeginInvoke(new Action(() => FocusProbeHostname(newHost)), DispatcherPriority.Loaded);
        }

        private void RenameCategory_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Probe categoryProbe && categoryProbe.IsComment)
            {
                RenameCategory(categoryProbe);
            }
        }

        private void CategoryHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is Probe categoryProbe && categoryProbe.IsComment)
            {
                RenameCategory(categoryProbe);
                e.Handled = true;
            }
        }

        private void RenameCategory(Probe categoryProbe)
        {
            string newName = PromptCategoryName(
                initialName: categoryProbe.CommentText,
                windowTitle: "Rename category",
                headerText: "Enter a new name for the category");
            if (string.IsNullOrWhiteSpace(newName))
            {
                return;
            }

            categoryProbe.HostLine = $"# {newName}";
        }

        private void FocusProbeHostname(Probe probe)
        {
            if (probe == null || probe.IsComment)
            {
                return;
            }

            if (ProbeItemsControl.ItemContainerGenerator.ContainerFromItem(probe) is ContentPresenter cp)
            {
                TextBox tb = FindVisualChild<TextBox>(cp, "Hostname");
                tb?.Focus();
            }
        }

        private static T FindVisualChild<T>(DependencyObject parent, string name = null) where T : FrameworkElement
        {
            if (parent == null)
            {
                return null;
            }

            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T fe && (name == null || fe.Name == name))
                {
                    return fe;
                }

                T nested = FindVisualChild<T>(child, name);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        public void ProbeStartStop_Click(object sender, EventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Probe probe)
            {
                probe.StartStop();
            }
        }

        private void ProbeContextStartStop_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Probe probe && !probe.IsComment)
            {
                probe.StartStop();
            }
        }

        private void ColumnCount_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingGridControls || !IsInitialized)
            {
                return;
            }

            // When the ColumnCount slider value is changed, refresh grid columns and pagination.
            RefreshColumnCount();
        }

        private void Hostname_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                Probe probe = (sender as TextBox).DataContext as Probe;
                if (probe == null)
                {
                    return;
                }

                if (probe.IsComment)
                {
                    probe.IsEditingHostLine = false;
                    probe.TidyHostLine();
                    RefreshPagination(animate: false);
                }
                else
                {
                    probe.StartStop();
                }

                int visibleIndex = _visibleProbes.IndexOf(probe);
                for (int next = visibleIndex + 1; visibleIndex >= 0 && next < _visibleProbes.Count; next++)
                {
                    if (!_visibleProbes[next].IsComment)
                    {
                        FocusProbeHostname(_visibleProbes[next]);
                        break;
                    }
                }
            }
        }

        private void Hostname_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            TextBox hostname = (TextBox)sender;

            if (ProbeTypeMenu.IsOpen)
            {
                // Typing a probe type's shortcut key selects it.
                ListBoxItem item = ProbeTypeList.Items.Cast<ListBoxItem>()
                    .FirstOrDefault(x => string.Equals(TextSearch.GetText(x), e.Text, StringComparison.OrdinalIgnoreCase));
                if (item != null)
                {
                    e.Handled = true;
                    SelectProbeType((ProbeType)item.Tag);
                    return;
                }

                // Any other key closes the menu and is typed as usual.
                ProbeTypeMenu.IsOpen = false;
            }

            // Typing / opens the probe type menu when the hostname box is empty or all its text is selected.
            // The hostname is kept, so the same host can be switched to another probe type.
            if (e.Text == "/" && hostname.SelectionLength == hostname.Text.Length)
            {
                e.Handled = true;
                OpenProbeTypeMenu(hostname);
            }
        }

        private void Hostname_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            TextBox hostname = (TextBox)sender;

            if (ProbeTypeMenu.IsOpen)
            {
                switch (e.Key)
                {
                    case Key.Up:
                    case Key.Down:
                        int count = ProbeTypeList.Items.Count;
                        int step = e.Key == Key.Down ? 1 : count - 1;
                        ProbeTypeList.SelectedIndex = (ProbeTypeList.SelectedIndex + step) % count;
                        e.Handled = true;
                        return;
                    case Key.Enter:
                        SelectProbeType((ProbeType)((ListBoxItem)ProbeTypeList.SelectedItem).Tag);
                        e.Handled = true;
                        return;
                    case Key.Escape:
                        ProbeTypeMenu.IsOpen = false;
                        e.Handled = true;
                        return;
                    case Key.Back:
                        ProbeTypeMenu.IsOpen = false;
                        e.Handled = true;
                        return;
                }
            }

            // Backspace in an empty hostname box switches back to ping.
            Probe probe = (Probe)hostname.DataContext;
            if (e.Key == Key.Back && hostname.Text.Length == 0 && probe.Type != ProbeType.Ping)
            {
                probe.Type = ProbeType.Ping;
                e.Handled = true;
            }
        }

        private void ProbeTypeLabel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            Label label = (Label)sender;
            if (((Probe)label.DataContext).IsActive)
            {
                return;
            }

            // The label and the hostname box are in the same grid.
            TextBox hostname = ((Grid)label.Parent).Children.OfType<TextBox>().First();
            OpenProbeTypeMenu(hostname);
        }

        private void ProbeTypeList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (ItemsControl.ContainerFromElement(ProbeTypeList, (DependencyObject)e.OriginalSource) is ListBoxItem item)
            {
                SelectProbeType((ProbeType)item.Tag);
            }
        }

        private void OpenProbeTypeMenu(TextBox hostname)
        {
            // Keyboard focus stays in the hostname box. Its key handlers control the menu.
            _probeTypeMenuHostname = hostname;
            ProbeType currentType = ((Probe)hostname.DataContext).Type;
            ProbeTypeList.SelectedItem = ProbeTypeList.Items.Cast<ListBoxItem>().First(x => (ProbeType)x.Tag == currentType);
            ProbeTypeMenu.PlacementTarget = hostname;
            ProbeTypeMenu.IsOpen = true;
            hostname.Focus();
        }

        // Opens the menu below the hostname box, lined up with its left edge, or above it if there's no room.
        // Placement="Bottom" can line up with the right edge instead, depending on a Windows handedness setting.
        private static CustomPopupPlacement[] PlaceProbeTypeMenu(Size popupSize, Size targetSize, Point offset)
        {
            return new[]
            {
                new CustomPopupPlacement(new Point(0, targetSize.Height), PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(0, -popupSize.Height), PopupPrimaryAxis.Horizontal)
            };
        }

        private void SelectProbeType(ProbeType type)
        {
            ProbeTypeMenu.IsOpen = false;
            ((Probe)_probeTypeMenuHostname.DataContext).Type = type;
            _probeTypeMenuHostname.Focus();
        }

        private void RemoveProbe_Click(object sender, RoutedEventArgs e)
        {
            if (_probes.Count <= 1)
            {
                return;
            }

            if (!((sender as FrameworkElement)?.DataContext is Probe probe))
            {
                return;
            }

            if (probe.IsActive)
            {
                // Stop/cancel active probe.
                probe.StartStop();
            }
            DownAlertManager.UnregisterProbe(probe);
            _probes.Remove(probe);
            RefreshColumnCount();
        }

        private void MultiInputWindowExecute(object sender, ExecutedRoutedEventArgs e)
        {
            // Get list of current addresses to send to multi-input window.
            List<string> addresses = new List<string>();
            for (int i = 0; i < _probes.Count; ++i)
            {
                if (!string.IsNullOrWhiteSpace(_probes[i].Hostname))
                {
                    addresses.Add(_probes[i].HostLine);
                }
            }

            MultiInputWindow wnd = new MultiInputWindow(addresses)
            {
                Owner = this
            };
            if (wnd.ShowDialog() == true)
            {
                RemoveAllProbes();

                if (wnd.Addresses.Count < 1)
                {
                    AddProbe();
                }
                else
                {
                    AddProbe(numberOfProbes: wnd.Addresses.Count);
                    for (int i = 0; i < wnd.Addresses.Count; ++i)
                    {
                        _probes[i].HostLine = wnd.Addresses[i];
                        _probes[i].StartStop();
                    }
                }

                // Trigger refresh on ColumnCount and rebuild category pages.
                double count = ColumnCount.Value;
                ColumnCount.Value = 1;
                ColumnCount.Value = count;
                RefreshPagination(animate: false);
            }
        }

        private void StartStopExecute(object sender, ExecutedRoutedEventArgs e)
        {
            bool shouldStop = Probe.ActiveCount > 0;

            foreach (Probe probe in _probes)
            {
                if (shouldStop && probe.IsActive)
                {
                    probe.StartStop();
                }
                else if (!shouldStop && !probe.IsActive)
                {
                    probe.StartStop();
                }
            }
        }

        private void HelpExecute(object sender, ExecutedRoutedEventArgs e)
        {
            if (HelpWindow.OpenWindow == null)
            {
                new HelpWindow().Show();
            }
            else
            {
                HelpWindow.OpenWindow.Activate();
            }
        }

        private void NewInstanceExecute(object sender, ExecutedRoutedEventArgs e)
        {
            try
            {
                string executablePath = Environment.ProcessPath
                    ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrEmpty(executablePath))
                {
                    throw new InvalidOperationException("Unable to determine the vmPing-Neo executable path.");
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = executablePath,
                    UseShellExecute = true
                });
            }

            catch (Exception ex)
            {
                DialogWindow errorWindow = DialogWindow.ErrorWindow($"{Strings.Error_FailedToLaunch} {ex.Message}");
                errorWindow.Owner = this;
                errorWindow.ShowDialog();
            }
        }

        private void TracerouteExecute(object sender, ExecutedRoutedEventArgs e)
        {
            new TracerouteWindow().Show();
        }

        private void FloodHostExecute(object sender, ExecutedRoutedEventArgs e)
        {
            new FloodHostWindow().Show();
        }

        private void AddProbeExecute(object sender, ExecutedRoutedEventArgs e)
        {
            AddProbe();
        }

        private void OptionsExecute(object sender, ExecutedRoutedEventArgs e)
        {
            // Open the options window.
            OptionsWindow optionsWnd = new OptionsWindow
            {
                Owner = this
            };
            bool? result = optionsWnd.ShowDialog();
            if (result == true || optionsWnd.ConfigurationReloaded)
            {
                if (optionsWnd.ConfigurationReloaded)
                {
                    LoadFavorites();
                    LoadAliases();
                    ReloadActiveFavoriteIfChanged();
                }
                SyncCamerasFromConfiguration();
                RefreshGuiState();
                RefreshProbeColors();
                RefreshTrayIcon();
                DownAlertManager.RefreshSettings();
            }
        }

        private void RefreshProbeColors()
        {
            for (int i = 0; i < _probes.Count; ++i)
            {
                _probes[i].RefreshColors();
            }
        }

        private void RemoveAllProbes()
        {
            foreach (Probe probe in _probes)
            {
                if (probe.IsActive)
                {
                    probe.StartStop();
                }
            }
            _probes.Clear();
            _visibleProbes.Clear();
            _pages.Clear();
            _currentPageIndex = 0;
            Probe.ActiveCount = 0;
            DownAlertManager.Clear();
        }

        private void LoadFavorites()
        {
            // Clear existing favorites menu.
            for (int i = FavoritesMenu.Items.Count - 1; i > 2; --i)
            {
                FavoritesMenu.Items.RemoveAt(i);
            }

            // Load favorites. Grouped favorites come first, each group in its own submenu.
            MenuItem groupMenu = null;
            foreach (Favorite favorite in Favorite.GetAll())
            {
                MenuItem menuItem = new MenuItem
                {
                    Header = GetMenuText(favorite.Title),
                    Tag = favorite.Title
                };
                menuItem.Click += (s, r) =>
                {
                    LoadFavorite((string)((MenuItem)s).Tag);
                };

                if (favorite.Group.Length == 0)
                {
                    // Separate the ungrouped favorites from the groups above them.
                    if (groupMenu != null)
                    {
                        FavoritesMenu.Items.Add(new Separator());
                        groupMenu = null;
                    }
                    FavoritesMenu.Items.Add(menuItem);
                    continue;
                }

                if ((string)groupMenu?.Tag != favorite.Group)
                {
                    groupMenu = new MenuItem
                    {
                        Header = GetMenuText(favorite.Group),
                        Tag = favorite.Group
                    };
                    FavoritesMenu.Items.Add(groupMenu);
                }
                groupMenu.Items.Add(menuItem);
            }
        }

        // Underscores mark access keys in menus, so double them to show them as typed.
        private static string GetMenuText(string text)
        {
            return text.Replace("_", "__");
        }

        public void LoadFavorite(string favoriteTitle)
        {
            _ = LoadFavoriteAsync(favoriteTitle, showOverlay: true);
        }

        public async Task LoadFavoriteAsync(string favoriteTitle, bool showOverlay)
        {
            _favoriteLoadCts?.Cancel();
            _favoriteLoadCts?.Dispose();
            var cts = new CancellationTokenSource();
            _favoriteLoadCts = cts;
            CancellationToken token = cts.Token;

            if (showOverlay)
            {
                ShowLoadingOverlay(
                    title: favoriteTitle,
                    subtitle: "Lendo configuração...",
                    counterText: "Preparando lista...",
                    percent: 5);
                await Dispatcher.Yield(DispatcherPriority.Render);
            }

            Favorite favorite;
            try
            {
                favorite = await Task.Run(() => Favorite.Load(favoriteTitle), token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            await LoadHostListAsync(
                title: favoriteTitle,
                hostLines: favorite.Hostnames,
                columnCount: favorite.ColumnCount,
                favoriteTitle: favoriteTitle,
                showOverlay: showOverlay,
                token: token);
        }

        private void ReloadActiveFavoriteIfChanged()
        {
            if (string.IsNullOrWhiteSpace(LoadedFavoriteTitle) || !Favorite.TitleExists(LoadedFavoriteTitle))
            {
                return;
            }

            Favorite updatedFavorite = Favorite.Load(LoadedFavoriteTitle);
            List<string> currentHostLines = _probes
                .Select(p => p.HostLine?.Trim() ?? string.Empty)
                .Where(line => line.Length > 0)
                .ToList();

            bool hostsChanged = !currentHostLines.SequenceEqual(updatedFavorite.Hostnames, StringComparer.Ordinal);
            int targetColumns = updatedFavorite.ColumnCount > 0
                ? Math.Max((int)ColumnCount.Minimum, Math.Min((int)ColumnCount.Maximum, updatedFavorite.ColumnCount))
                : (int)ColumnCount.Value;
            bool columnsChanged = (int)ColumnCount.Value != targetColumns;

            if (hostsChanged || columnsChanged)
            {
                LoadFavorite(LoadedFavoriteTitle);
            }
        }

        // The title of the loaded favorite, shown as the window title. Null if no favorite is loaded.
        public string LoadedFavoriteTitle
        {
            get => _loadedFavoriteTitle;
            set
            {
                _loadedFavoriteTitle = value;
                Title = string.IsNullOrWhiteSpace(value) ? "vmPing-Neo" : value;
            }
        }

        private void LoadAliases()
        {
            List<KeyValuePair<string, string>> aliasList = Alias.Load().ToList();
            aliasList.Sort((pair1, pair2) => pair1.Value.CompareTo(pair2.Value));

            // Clear existing aliases menu.
            for (int i = AliasesMenu.Items.Count - 1; i > 1; --i)
            {
                AliasesMenu.Items.RemoveAt(i);
            }

            // Load aliases.
            foreach (KeyValuePair<string, string> alias in aliasList)
            {
                AliasesMenu.Items.Add(BuildAliasMenuItem(alias));
            }

            foreach (Probe probe in _probes)
            {
                probe.RefreshAlias();
            }
        }

        private MenuItem BuildAliasMenuItem(KeyValuePair<string, string> alias)
        {
            MenuItem menuItem = new MenuItem
            {
                Header = alias.Value,
                Tag = alias.Key
            };

            menuItem.Click += (s, r) =>
            {
                // Use the first empty probe, or add a new one.
                Probe probe = _probes.FirstOrDefault(x => string.IsNullOrWhiteSpace(x.Hostname));
                if (probe == null)
                {
                    AddProbe();
                    probe = _probes[_probes.Count - 1];
                }

                probe.HostLine = alias.Key;
                probe.StartStop();
            };

            return menuItem;
        }

        private void CreateFavorite_Click(object sender, RoutedEventArgs e)
        {
            // Display new favorite window => Pass in current addresses and column count.
            // If a favorite is loaded, pass its title to the new window.
            NewFavoriteWindow newFavoriteWindow = new NewFavoriteWindow(
                hostList: _probes.Select(x => x.HostLine).ToList(),
                columnCount: (int)ColumnCount.Value,
                title: LoadedFavoriteTitle ?? string.Empty);
            newFavoriteWindow.Owner = this;
            if (newFavoriteWindow.ShowDialog() == true)
            {
                LoadedFavoriteTitle = newFavoriteWindow.SavedTitle;
                LoadFavorites();
            }
        }

        private void ManageFavorites_Click(object sender, RoutedEventArgs e)
        {
            // Open the favorites window.
            ManageFavoritesWindow manageFavoritesWindow = new ManageFavoritesWindow
            {
                Owner = this
            };
            manageFavoritesWindow.ShowDialog();
            LoadFavorites();
        }

        private void ManageAliases_Click(object sender, RoutedEventArgs e)
        {
            // Open the aliases window.
            ManageAliasesWindow manageAliasesWindow = new ManageAliasesWindow
            {
                Owner = this
            };
            manageAliasesWindow.ShowDialog();

            foreach (ManageAliasesWindow.AliasChange change in manageAliasesWindow.AppliedChanges)
            {
                ApplyAliasChangeToProbes(
                    editedProbe: null,
                    oldHost: change.OriginalHost,
                    oldAlias: change.OriginalAlias,
                    newHost: change.NewHost,
                    newAlias: change.NewAlias,
                    wasRemoved: change.WasRemoved);
            }

            LoadAliases();
            if (manageAliasesWindow.AppliedChanges.Count > 0)
            {
                LoadFavorites();
            }
        }

        private void PopupAlways_Click(object sender, RoutedEventArgs e)
        {
            PopupAlways.IsChecked = true;
            PopupNever.IsChecked = false;
            PopupWhenMinimized.IsChecked = false;
            ApplicationOptions.PopupOption = PopupNotificationOption.Always;
        }

        private void PopupNever_Click(object sender, RoutedEventArgs e)
        {
            PopupAlways.IsChecked = false;
            PopupNever.IsChecked = true;
            PopupWhenMinimized.IsChecked = false;
            ApplicationOptions.PopupOption = PopupNotificationOption.Never;
        }

        private void PopupWhenMinimized_Click(object sender, RoutedEventArgs e)
        {
            PopupAlways.IsChecked = false;
            PopupNever.IsChecked = false;
            PopupWhenMinimized.IsChecked = true;
            ApplicationOptions.PopupOption = PopupNotificationOption.WhenMinimized;
        }

        private void IsolatedView_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Probe probe))
            {
                return;
            }

            if (probe.IsolatedWindow == null || !probe.IsolatedWindow.IsLoaded)
            {
                new IsolatedPingWindow(probe).Show();
            }
            else if (probe.IsolatedWindow.IsLoaded)
            {
                probe.IsolatedWindow.Focus();
            }
        }

        private void EditAlias_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Probe probe))
            {
                return;
            }

            if (string.IsNullOrEmpty(probe.Hostname) || probe.IsComment)
            {
                return;
            }

            probe.RefreshAlias();

            string oldHost = probe.Hostname;
            string oldDisplayAlias = probe.DisplayAlias;

            AliasWindow wnd = new AliasWindow(oldHost, oldDisplayAlias)
            {
                Owner = this
            };

            if (wnd.ShowDialog() == true)
            {
                string newHost = string.IsNullOrWhiteSpace(wnd.SavedHost) ? oldHost : wnd.SavedHost;
                string newAlias = wnd.SavedAlias;

                Favorite.UpdateHostReferences(
                    oldHost: oldHost,
                    oldAlias: oldDisplayAlias,
                    newHost: newHost,
                    newAlias: newAlias,
                    removeInlineLabel: wnd.WasRemoved);

                ApplyAliasChangeToProbes(
                    editedProbe: probe,
                    oldHost: oldHost,
                    oldAlias: oldDisplayAlias,
                    newHost: newHost,
                    newAlias: newAlias,
                    wasRemoved: wnd.WasRemoved);

                LoadAliases();
                LoadFavorites();
            }
            Focus();
        }

        private void ApplyAliasChangeToProbes(
            Probe editedProbe,
            string oldHost,
            string oldAlias,
            string newHost,
            string newAlias,
            bool wasRemoved)
        {
            if (string.IsNullOrWhiteSpace(oldHost))
            {
                return;
            }

            string normalizedOldHost = oldHost.Trim();
            string normalizedOldAlias = (oldAlias ?? string.Empty).Trim();
            string normalizedNewHost = string.IsNullOrWhiteSpace(newHost) ? normalizedOldHost : newHost.Trim();
            string normalizedNewAlias = (newAlias ?? string.Empty).Trim();

            foreach (Probe target in _probes)
            {
                if (target == null || target.IsComment || string.IsNullOrWhiteSpace(target.Hostname))
                {
                    continue;
                }

                bool isEditedProbe = ReferenceEquals(target, editedProbe);
                if (!isEditedProbe)
                {
                    if (!string.Equals(target.Hostname, normalizedOldHost, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Preserve distinct devices that happen to share the same IP with a different inline label.
                    if (!string.IsNullOrWhiteSpace(target.Label)
                        && !string.IsNullOrEmpty(normalizedOldAlias)
                        && !string.Equals(target.Label, normalizedOldAlias, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                bool hostChanged = !string.Equals(target.Hostname, normalizedNewHost, StringComparison.OrdinalIgnoreCase);
                bool hadInlineLabel = !string.IsNullOrWhiteSpace(target.Label);

                if (wasRemoved)
                {
                    if (hadInlineLabel)
                    {
                        target.HostLine = target.Hostname;
                    }
                    continue;
                }

                if (hadInlineLabel && !string.IsNullOrEmpty(normalizedNewAlias))
                {
                    target.HostLine = $"{normalizedNewHost} # {normalizedNewAlias}";
                }
                else if (hostChanged)
                {
                    target.HostLine = normalizedNewHost;
                }

                if (hostChanged)
                {
                    if (target.IsActive)
                    {
                        target.Restart();
                    }
                    else
                    {
                        target.ResetInactiveState();
                    }
                }
            }
        }

        private void StatusHistoryExecute(object sender, ExecutedRoutedEventArgs e)
        {
            if (Probe.StatusHistoryWindow == null || !Probe.StatusHistoryWindow.IsLoaded)
            {
                StatusHistoryWindow wnd = new StatusHistoryWindow(Probe.StatusChangeLog);
                Probe.StatusHistoryWindow = wnd;
                wnd.Show();
            }
            else if (Probe.StatusHistoryWindow.IsLoaded)
            {
                Probe.StatusHistoryWindow.Focus();
            }
        }

        private void Hostname_Loaded(object sender, RoutedEventArgs e)
        {
            if (!(sender is TextBox tb) || !(tb.DataContext is Probe loadedProbe) || !string.IsNullOrEmpty(loadedProbe.Hostname))
            {
                return;
            }

            // Set focus to textbox on newly added monitors. If the hostname field is blank for any earlier monitor, do not change focus.
            int loadedIndex = _probes.IndexOf(loadedProbe);
            for (int i = 0; i < loadedIndex; ++i)
            {
                if (string.IsNullOrEmpty(_probes[i].Hostname))
                {
                    return;
                }
            }
            tb.Focus();
        }

        private void Comment_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            // Comments are edited in the probe's hostname box.
            if (((FrameworkElement)sender).FindName("Hostname") is TextBox hostname)
            {
                // Allow focus until the box loses it again.
                hostname.Focusable = true;
                hostname.Focus();
                hostname.CaretIndex = hostname.Text.Length;
            }
        }

        private void Hostname_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is TextBox hostname && hostname.DataContext is Probe probe)
            {
                probe.IsEditingHostLine = true;
            }
        }

        private void Hostname_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            TextBox hostname = (TextBox)sender;

            // Undo the focus allowed when a comment was clicked, so the style decides again.
            hostname.ClearValue(FocusableProperty);

            // Done editing, so remove extra spaces from what was typed.
            if (hostname.DataContext is Probe probe)
            {
                bool wasEditing = probe.IsEditingHostLine;
                probe.IsEditingHostLine = false;
                probe.TidyHostLine();
                if (wasEditing && probe.IsComment)
                {
                    RefreshPagination(animate: false);
                }
            }
        }

        private void Window_ContentRendered(object sender, EventArgs e)
        {
            // Set initial focus on the first non-category text box.
            Probe firstHost = _visibleProbes.FirstOrDefault(p => !p.IsComment);
            if (firstHost != null)
            {
                FocusProbeHostname(firstHost);
            }
        }

        // A probe is moved by dragging its title bar. It moves live as it's dragged over
        // other probes, so dropping it just leaves it where it is.

        private void ProbeTitle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragHandle = sender;
            _dragStartPoint = e.GetPosition(this);
        }

        private void ProbeTitle_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || sender != _dragHandle)
            {
                return;
            }

            // Only start once the mouse has moved a few pixels, so a click doesn't start a drag.
            Vector moved = e.GetPosition(this) - _dragStartPoint;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _dragHandle = null;
            _draggedProbe = (Probe)((FrameworkElement)sender).DataContext;
            int startIndex = _probes.IndexOf(_draggedProbe);
            SetProbeOpacity(_draggedProbe, 0.4);

            DataObject data = new DataObject();
            data.SetData("Source", _draggedProbe);
            DragDropEffects result = DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move);

            // Dropped outside the probes, or cancelled with Escape: put the probe back.
            if (result == DragDropEffects.None)
            {
                int index = _probes.IndexOf(_draggedProbe);
                if (index != startIndex)
                {
                    _probes.Move(index, startIndex);
                }
            }

            SetProbeOpacity(_draggedProbe, 1.0);
            _draggedProbe = null;
            RefreshPagination(animate: false);
            e.Handled = true;
        }

        private void Probe_DragEnter(object sender, DragEventArgs e)
        {
            Probe target = ((FrameworkElement)sender).DataContext as Probe;
            if (_draggedProbe == null || target == null || target == _draggedProbe)
            {
                return;
            }

            // Do not swap past a repeated continuation category header on subsequent pages.
            if (target.IsComment && _currentPageIndex > 0 && _visibleProbes.Count > 1
                && ReferenceEquals(target, _visibleProbes[0]))
            {
                int headerIdx = _probes.IndexOf(target);
                int firstCardIdx = _probes.IndexOf(_visibleProbes[1]);
                if (headerIdx >= 0 && firstCardIdx >= 0 && firstCardIdx > headerIdx + 1)
                {
                    return;
                }
            }

            int oldIndex = _probes.IndexOf(_draggedProbe);
            int newIndex = _probes.IndexOf(target);
            if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
            {
                _probes.Move(oldIndex, newIndex);
            }

            int oldVisibleIndex = _visibleProbes.IndexOf(_draggedProbe);
            int newVisibleIndex = _visibleProbes.IndexOf(target);
            if (oldVisibleIndex >= 0 && newVisibleIndex >= 0 && oldVisibleIndex != newVisibleIndex)
            {
                _visibleProbes.Move(oldVisibleIndex, newVisibleIndex);
            }
            InvalidateProbeGridLayout();

            // The move can give the probe a new container, so fade it again once the layout is updated.
            Probe draggedProbe = _draggedProbe;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_draggedProbe == draggedProbe)
                {
                    SetProbeOpacity(draggedProbe, 0.4);
                }
            }), DispatcherPriority.Loaded);
        }

        private void Probe_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = _draggedProbe != null ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }

        private void Probe_Drop(object sender, DragEventArgs e)
        {
            // The probe was already moved while dragging.
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private void SetProbeOpacity(Probe probe, double opacity)
        {
            if (ProbeItemsControl.ItemContainerGenerator.ContainerFromItem(probe) is UIElement container)
            {
                container.Opacity = opacity;
            }
        }

        private void HideToTray()
        {
            try
            {
                CreateTrayIcon();
                _notifyIcon.Visible = true;
            }
            catch
            {
                // Without a tray icon there'd be no way back to the window, so keep it shown.
                return;
            }

            Visibility = Visibility.Hidden;
            WindowState = WindowState.Minimized;
            _isHiddenToTray = true;
            UpdateVisibleCamerasForCurrentPage();
        }

        private void RestoreFromTray()
        {
            _isHiddenToTray = false;
            WindowState = WindowState.Minimized;
            Visibility = Visibility.Visible;
            Show();
            WindowState = WindowState.Normal;
            RefreshTrayIcon();
            UpdateVisibleCamerasForCurrentPage();
        }

        // Shows the tray icon if it's set to always show or the window is hidden to the tray. Otherwise hides it.
        private void RefreshTrayIcon()
        {
            bool shouldShow = ApplicationOptions.IsAlwaysShowTrayIconEnabled || _isHiddenToTray;
            if (shouldShow)
            {
                try
                {
                    CreateTrayIcon();
                }
                catch
                {
                    return;
                }
            }

            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = shouldShow;
            }
        }

        private void CreateTrayIcon()
        {
            if (_notifyIcon != null)
            {
                return;
            }

            // Build context menu for tray icon.
            System.Windows.Forms.ContextMenuStrip menuStrip = new System.Windows.Forms.ContextMenuStrip();
            System.Windows.Forms.ToolStripMenuItem menuOptions = new System.Windows.Forms.ToolStripMenuItem("Options");
            menuOptions.Click += (s, args) => OptionsExecute(null, null);
            System.Windows.Forms.ToolStripMenuItem menuStatusHistory = new System.Windows.Forms.ToolStripMenuItem("Status history");
            menuStatusHistory.Click += (s, args) => StatusHistoryExecute(null, null);
            System.Windows.Forms.ToolStripMenuItem menuExit = new System.Windows.Forms.ToolStripMenuItem("Exit vmPing-Neo");
            menuExit.Click += (s, args) =>
            {
                _statusBarTimer.Stop();
                _pageRotationTimer.Stop();
                _cameraMonitorService?.Dispose();
                LibVlcEngine.Shutdown();
                DownAlertManager.StateChanged -= DownAlertManager_StateChanged;
                DownAlertManager.ProbeWentDown -= DownAlertManager_ProbeWentDown;
                DownAlertManager.CameraWentDown -= DownAlertManager_CameraWentDown;
                DownAlertManager.Clear();
                SaveWindowPlacement();
                _notifyIcon.Dispose();
                Application.Current.Shutdown();
            };

            menuStrip.Items.Add(menuOptions);
            menuStrip.Items.Add(menuStatusHistory);
            menuStrip.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menuStrip.Items.Add(menuExit);

            // Create tray icon.
            _notifyIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = new System.Drawing.Icon(
                    Application.GetResourceStream(new Uri("pack://application:,,,/vmPing-Neo.ico")).Stream,
                    System.Windows.Forms.SystemInformation.SmallIconSize),
                Text = "vmPing-Neo",
                ContextMenuStrip = menuStrip
            };
            _notifyIcon.MouseUp += NotifyIcon_MouseUp;
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (WindowState == WindowState.Minimized && ApplicationOptions.IsMinimizeToTrayEnabled)
            {
                HideToTray();
                return;
            }

            UpdateVisibleCamerasForCurrentPage();
        }

        private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            // Handles a popup alert showing the window while it's hidden to the tray.
            if (IsVisible && _isHiddenToTray)
            {
                RestoreFromTray();
            }
        }

        private void NotifyIcon_MouseUp(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                // Left click. Restore the window, or bring it to the front if it's already shown.
                if (_isHiddenToTray)
                {
                    RestoreFromTray();
                }
                else
                {
                    if (WindowState == WindowState.Minimized)
                    {
                        WindowState = WindowState.Normal;
                    }
                    Activate();
                }
            }
            else if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                // Right click. Display context menu.
                System.Reflection.MethodInfo mi = typeof(System.Windows.Forms.NotifyIcon)
                    .GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                mi.Invoke(_notifyIcon, null);
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (ApplicationOptions.IsExitToTrayEnabled)
            {
                HideToTray();
                e.Cancel = true;
            }
            else
            {
                _favoriteLoadCts?.Cancel();
                _favoriteLoadCts?.Dispose();
                _favoriteLoadCts = null;
                _statusBarTimer.Stop();
                _pageRotationTimer.Stop();
                _cameraMonitorService?.Dispose();
                LibVlcEngine.Shutdown();
                DownAlertManager.StateChanged -= DownAlertManager_StateChanged;
                DownAlertManager.ProbeWentDown -= DownAlertManager_ProbeWentDown;
                DownAlertManager.CameraWentDown -= DownAlertManager_CameraWentDown;
                DownAlertManager.Clear();
                SaveWindowPlacement();
                _notifyIcon?.Dispose();
            }
        }

        // The start minimized option only applies when no other vmPing-Neo is running in this Windows session.
        // Otherwise the new copy opens normally, so starting vmPing-Neo again always shows a window.
        // The -minimized argument isn't affected.
        private static bool ShouldStartMinimized()
        {
            if (!ApplicationOptions.IsStartMinimizedEnabled)
            {
                return false;
            }

            using (Process current = Process.GetCurrentProcess())
            {
                Process[] others = Process.GetProcessesByName(current.ProcessName);
                bool isOtherRunning = others.Any(x => x.Id != current.Id && x.SessionId == current.SessionId);
                foreach (Process process in others)
                {
                    process.Dispose();
                }
                return !isOtherRunning;
            }
        }

        // Applies the size and position options before the window is shown.
        private void ApplyStartupWindowPlacement()
        {
            Width = ApplicationOptions.WindowWidth;
            Height = ApplicationOptions.WindowHeight;

            if (ApplicationOptions.WindowPositionOption != WindowStartupOption.Default)
            {
                Left = ApplicationOptions.WindowLeft;
                Top = ApplicationOptions.WindowTop;
            }

            // Set after the position, so it maximizes on the right monitor.
            if (ApplicationOptions.WindowSizeOption == WindowStartupOption.Remember && ApplicationOptions.IsWindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // The window has a handle now, so its monitor is known. Never start partly or fully off screen:
            // fit it inside the work area of the nearest monitor. A saved position may be on a monitor
            // that's no longer connected.
            Rect workArea = NativeMethods.GetWorkArea(this);
            Width = Math.Min(Width, workArea.Width);
            Height = Math.Min(Height, workArea.Height);
            if (!double.IsNaN(Left) && !double.IsNaN(Top))
            {
                Left = Math.Max(workArea.Left, Math.Min(Left, workArea.Right - Width));
                Top = Math.Max(workArea.Top, Math.Min(Top, workArea.Bottom - Height));
            }
        }

        private void SaveWindowPlacement()
        {
            bool saveSize = ApplicationOptions.WindowSizeOption == WindowStartupOption.Remember;
            bool savePosition = ApplicationOptions.WindowPositionOption == WindowStartupOption.Remember;
            if (!saveSize && !savePosition)
            {
                return;
            }

            // When in Full Screen, preserve the window bounds from before entering Full Screen.
            Rect bounds = _isFullScreen
                ? _preFullScreenBounds
                : (WindowState == WindowState.Normal
                    ? new Rect(Left, Top, ActualWidth, ActualHeight)
                    : RestoreBounds);
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            ApplicationOptions.WindowWidth = (int)bounds.Width;
            ApplicationOptions.WindowHeight = (int)bounds.Height;
            ApplicationOptions.IsWindowMaximized = _isFullScreen
                ? _preFullScreenWindowState == WindowState.Maximized
                : WindowState == WindowState.Maximized;
            ApplicationOptions.WindowLeft = (int)bounds.Left;
            ApplicationOptions.WindowTop = (int)bounds.Top;
            ConfigFile.SaveWindowPlacement(saveSize, savePosition);
        }
    }
}
