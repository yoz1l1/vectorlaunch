using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Media;
using System.Text;
using System.Text.Json;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using Microsoft.Win32;
using Vector.Launcher.Models;
using Vector.Launcher.Services;
using Vector.Launcher.Dialogs;

namespace Vector.Launcher;

public partial class MainWindow : Window
{
    private static readonly (int Width, int Height)[] ResolutionPresets =
    [
        (854, 480),
        (1280, 720),
        (1366, 768),
        (1600, 900),
        (1920, 1080),
        (2560, 1440)
    ];

    private readonly ObservableCollection<MinecraftVersion> _releaseVersions = [];
    private readonly ObservableCollection<LocalModpack> _localModpacks = [];
    private readonly ObservableCollection<LauncherProfile> _launcherProfiles = [];
    private readonly ObservableCollection<MinecraftVersion> _instanceVersions = [];
    private readonly ObservableCollection<LocalModpack> _visibleModpacks = [];
    private readonly ObservableCollection<PublicModpack> _communityModpacks = [];
    private readonly ObservableCollection<AiChatMessage> _aiChatMessages = [];
    private bool _isAiChatOpen;
    private PublicModpack? _selectedCommunityModpack;
    private double _communityCatalogScrollOffset;
    private LocalModpack? _editingBuild;
    private string _buildEditorMode = "Create";
    private bool _buildEditorReturnToCatalog;
    private readonly Dictionary<FrameworkElement, MagneticButtonState> _magneticStates = [];
    private readonly HashSet<Button> _buttonAudioAttached = [];
    private readonly HashSet<MagneticButtonState> _movingMagneticStates = [];
    private readonly Dictionary<ScrollViewer, double> _smoothScrollTargets = [];
    private bool _smoothScrollSubscribed;
    private TimeSpan _smoothScrollLastRenderingTime;

    private readonly MinecraftVersionService _versionService = new();
    private readonly ProfileService _profileService = new();
    private readonly MinecraftGameService _gameService = new();
    private readonly SettingsService _settingsService = new();
    private readonly LocalModpackService _modpackService = new();
    private readonly SupabaseCommunityService _communityService = new();
    private readonly VectorAssistantService _assistantService = new();
    private readonly QwenAgentService _qwenAgent = new();
    private ButtonSoundService? _buttonSoundService;

    private LauncherSettings _settings = new();
    private string _draftThemePreset = "Graphite";
    private string _draftWallpaperPath = string.Empty;
    private string _draftButtonSoundPreset = "SoftTouch";
    private string _draftSelectedVersionId = string.Empty;
    private string _draftSelectedLoader = "Vanilla";
    private string _draftSelectedModpackId = string.Empty;
    private string _draftPlayerNickname = "VectorPlayer";
    private readonly List<Color> _draftAccentGradientStops =
    [
        Color.FromRgb(228, 228, 228),
        Color.FromRgb(228, 228, 228)
    ];
    private int _selectedAccentGradientStop;
    private double _accentHue;
    private double _accentSaturation;
    private double _accentValue = 0.894d;
    private bool _isAccentSpectrumDragging;
    private bool _isAccentHueDragging;
    private bool _accentPickerRefreshPending;
    private bool _accentPickerRenderingSubscribed;
    private bool _appearanceHasUnsavedChanges;
    private bool _isApplyingSettings;
    private bool _isDrawerOpen;
    private bool _isInstallingProfile;
    private bool _isLaunchingGame;
    private Process? _activeGameProcess;
    private bool _isLauncherHiddenForGame;
    private bool _renderSubscribed;
    private string _activeDrawerPage = "Profile";
    private string _topNavigationActivePage = string.Empty;
    private Color _accentColor = Color.FromRgb(228, 228, 228);
    private FrameworkElement? _activeDrawerPanel;
    private bool _isDrawerAnimating;
    private bool _quickModpackPickerClosing;
    private Button? _drawerSourceButton;
    private ContentPresenter? _drawerSourcePresenter;
    private double _drawerSourceButtonOpacity = 1;
    private double _drawerSourcePresenterOpacity = 1;
    private bool _drawerMorphRenderingSubscribed;
    private bool _drawerMorphClosing;
    private TimeSpan _drawerMorphStartTime;
    private TimeSpan _drawerMorphDuration;
    private Point _drawerSourceCenter;
    private Point _drawerTargetCenter;
    private Size _drawerSourceSize;
    private Size _drawerLiquidDropSize;
    private const double DrawerOpenSpeedFactor = 1.08d;
    private const double DrawerCloseSpeedFactor = 1.0d;

    private Size _drawerTargetSize;
    private Point _drawerMorphFromCenter;
    private Point _drawerMorphToCenter;
    private Size _drawerMorphFromSize;
    private Size _drawerMorphToSize;
    private double _drawerMorphFromRotation;
    private double _drawerMorphToRotation;
    private TimeSpan _lastRenderingTime;
    private BitmapSource? _wallpaperOriginalBitmap;
    private DispatcherTimer? _wallpaperPreviewTimer;
    private DispatcherTimer? _saveNotificationTimer;
    private int _wallpaperPreviewVersion;
    private bool _wallpaperPreviewProcessing;
    private bool _wallpaperPreviewPending;
    private bool _wallpaperPreviewFullQualityPending;
    private bool _isSyncingVersionSelection;
    private bool _isShuttingDown;
    private long _cursorLastMoveTimestamp;
    private SoundPlayer? _shutdownSoundPlayer;
    private MemoryStream? _shutdownSoundStream;
    private bool _cursorGlowNeedsRendering;
    private const int CursorTrailHistoryCapacity = 72;
    private const int CursorTrailVisualSegmentCount = 16;
    private const double DrawerDropMorphPhase = 0.26d;
    private const double CursorTrailRibbonLength = 58d;
    private const double CursorTrailIdleFadeSpeed = 300d;

    private Point _cursorGlowLastPosition;
    private bool _cursorGlowHasLastPosition;
    private bool _cursorGlowEnabled = true;
    private readonly Point[] _cursorTrailHistory = new Point[CursorTrailHistoryCapacity];
    private readonly System.Windows.Media.LineGeometry[] _cursorTrailGlowGeometries =
        new System.Windows.Media.LineGeometry[CursorTrailVisualSegmentCount];
    private readonly System.Windows.Media.LineGeometry[] _cursorTrailCoreGeometries =
        new System.Windows.Media.LineGeometry[CursorTrailVisualSegmentCount];
    private readonly System.Windows.Shapes.Path[] _cursorTrailGlowPaths =
        new System.Windows.Shapes.Path[CursorTrailVisualSegmentCount];
    private readonly System.Windows.Shapes.Path[] _cursorTrailCorePaths =
        new System.Windows.Shapes.Path[CursorTrailVisualSegmentCount];
    private int _cursorTrailHistoryStart;
    private int _cursorTrailHistoryCount;
    private double _cursorTrailVisibleLength;
    private readonly PathGeometry _drawerLiquidGeometry = new();
    private readonly PathFigure _drawerLiquidFigure = new();
    private readonly BezierSegment[] _drawerLiquidSegments = new BezierSegment[8];
    private readonly List<MagneticButtonState> _settledMagneticStates = [];
    private readonly ScaleTransform _drawerHostScale = new(1d, 1d);
    private readonly TranslateTransform _drawerHostTranslation = new();
    private readonly TransformGroup _drawerHostTransform = new();

    private readonly BlurEffect _mainScreenBlur = new() { Radius = 0d };
    private double _drawerSourceScaleX = 0.18d;
    private double _drawerSourceScaleY = 0.06d;


    // Drawing mode owns a separate Ink Serialized Format file. It never writes launcher settings.
    private readonly DropShadowEffect _drawingGlowEffect = new()
    {
        ShadowDepth = 0d,
        BlurRadius = 7d,
        Opacity = 0.24d,
        Color = Colors.White
    };
    private DispatcherTimer? _drawingSaveTimer;
    private Color _drawingColor = Color.FromRgb(245, 245, 245);
    private bool _drawingModeEnabled;
    private bool _drawingEraserMode;
    private bool _drawingFillMode;
    private bool _drawingDockOpen;
    private bool _drawingPendingChanged;
    private bool _isRestoringDrawingSnapshot;
    private int _drawingOpacityPercent = 100;
    private DrawingSnapshot? _pendingDrawingSnapshot;
    private readonly List<DrawingSnapshot> _drawingUndoStack = [];
    private readonly List<DrawingSnapshot> _drawingRedoStack = [];
    private double _drawingHue;
    private double _drawingSaturation = 1d;
    private double _drawingValue = 1d;
    private bool _isDrawingSpectrumDragging;
    private bool _isDrawingHueDragging;

    private sealed record DrawingSnapshot(byte[] StrokesIsf, byte[] FillPng);
    private sealed record AiChatMessage(string Author, string Content, bool IsUser);

    public MainWindow()
    {
        InitializeComponent();

        // A routed click handler covers every Button even when its visual tree is created later.
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(ButtonAudio_Click), true);

        _drawerHostTransform.Children.Add(_drawerHostScale);
        _drawerHostTransform.Children.Add(_drawerHostTranslation);
        DrawerMotionHost.RenderTransformOrigin = new Point(0.5d, 0.5d);
        DrawerMotionHost.RenderTransform = _drawerHostTransform;

        MainScreenLayer.Effect = _mainScreenBlur;
        DrawingCanvas.Effect = _drawingGlowEffect;

        InitializeCursorTrailVisuals();
        InitializeDrawerLiquidGeometry();

        try
        {
            // Preload click audio even when background music is disabled.
            _buttonSoundService = new ButtonSoundService();
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось подготовить звуки интерфейса.", ex);
        }

        MainVersionCombo.ItemsSource = _releaseVersions;
        ModpacksItems.ItemsSource = _visibleModpacks;
        QuickModpackList.ItemsSource = _launcherProfiles;
        InstancePackComboBox.ItemsSource = _localModpacks;
        InstanceVersionComboBox.ItemsSource = _instanceVersions;
        InstanceLoaderComboBox.ItemsSource = new[] { "Vanilla", "Fabric", "Forge", "NeoForge", "Quilt" };
        CommunityModpacksItems.ItemsSource = _communityModpacks;
        AiChatMessagesItems.ItemsSource = _aiChatMessages;
        _aiChatMessages.Add(new AiChatMessage(
            "VECTOR",
            "Привет! Я Vector AI. Могу помочь с Minecraft, модами и самим лаунчером. Напиши вопрос ниже.",
            false));
        SetModpackLibraryTab(showCatalog: true);

        Closed += (_, _) =>
        {
            if (_renderSubscribed)
                CompositionTarget.Rendering -= MagneticRender;

            if (_drawerMorphRenderingSubscribed)
                CompositionTarget.Rendering -= DrawerLiquidMorph_Rendering;
            if (_smoothScrollSubscribed)
                CompositionTarget.Rendering -= SmoothScroll_Rendering;
            if (_accentPickerRenderingSubscribed)
                CompositionTarget.Rendering -= AccentPicker_Rendering;
            _accentPickerRenderingSubscribed = false;
            _accentPickerRefreshPending = false;
            _smoothScrollTargets.Clear();
            _saveNotificationTimer?.Stop();
            CommitPendingDrawingAction();
            _drawingSaveTimer?.Stop();
            SaveDrawingCanvas();

            _buttonSoundService?.Dispose();
            _communityService.Dispose();
            _shutdownSoundPlayer?.Stop();
            _shutdownSoundPlayer?.Dispose();
            _shutdownSoundStream?.Dispose();
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Yield once so WPF can paint the main window before doing any startup work.
        await System.Windows.Threading.Dispatcher.Yield(
            System.Windows.Threading.DispatcherPriority.Background);

        try
        {
            AttachMagneticEffects(MainRoot);
            AttachMagneticComboBox(MainVersionCombo);
            AttachMagneticComboBox(MainLoaderCombo);
            AttachMagneticButton(OpenMinecraftFolderButton);
            WallpaperCropPopup.PlacementTarget = EditWallpaperButton;
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось подключить анимации кнопок.", ex);
        }

        // Local settings are loaded first. Network, media and library tasks run independently.
        await LoadSettingsAsync();
        InitializeDrawingMode();
        LoadDrawingCanvas();
        UpdateMainSummary();
        DrawerOverlay.Visibility = Visibility.Collapsed;

        _ = LoadVersionsAsync();
        _ = RefreshModpacksAsync();
        _ = RefreshLauncherProfilesAsync();
        _ = RefreshCommunityCatalogAsync();
    }

    private void DrawerScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer parentViewer)
            return;

        var targetViewer = parentViewer;
        if (e.OriginalSource is DependencyObject source)
        {
            var current = source;
            while (current is not null && !ReferenceEquals(current, parentViewer))
            {
                if (current is ScrollViewer nestedViewer &&
                    CanScrollInWheelDirection(nestedViewer, e.Delta))
                {
                    targetViewer = nestedViewer;
                    break;
                }

                current = current is Visual
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }
        }

        if (!QueueSmoothScroll(targetViewer, e.Delta))
            return;

        e.Handled = true;
    }

    private bool CanScrollInWheelDirection(ScrollViewer viewer, int wheelDelta)
    {
        if (!viewer.IsLoaded || viewer.ScrollableHeight <= 0.5d)
            return false;

        var offset = _smoothScrollTargets.TryGetValue(viewer, out var pending)
            ? pending
            : viewer.VerticalOffset;

        return wheelDelta > 0
            ? offset > 0.5d
            : offset < viewer.ScrollableHeight - 0.5d;
    }

    private bool QueueSmoothScroll(ScrollViewer viewer, int wheelDelta, double pixelsPerLine = 26d)
    {
        if (wheelDelta == 0 || !viewer.IsLoaded || viewer.ScrollableHeight <= 0.5d)
            return false;

        var lines = Math.Max(1, SystemParameters.WheelScrollLines);
        var currentTarget = _smoothScrollTargets.TryGetValue(viewer, out var pending)
            ? pending
            : viewer.VerticalOffset;
        var distance = wheelDelta / 120d * lines * pixelsPerLine;
        var target = Math.Clamp(currentTarget - distance, 0d, viewer.ScrollableHeight);
        if (Math.Abs(target - currentTarget) < 0.25d)
            return false;

        _smoothScrollTargets[viewer] = target;
        StartSmoothScrollRendering();
        return true;
    }

    private bool QueueSmoothScrollTo(ScrollViewer viewer, double target)
    {
        if (!viewer.IsLoaded || viewer.ScrollableHeight <= 0.5d)
            return false;

        target = Math.Clamp(target, 0d, viewer.ScrollableHeight);
        var currentTarget = _smoothScrollTargets.TryGetValue(viewer, out var pending)
            ? pending
            : viewer.VerticalOffset;
        if (Math.Abs(target - currentTarget) < 0.25d)
            return false;

        _smoothScrollTargets[viewer] = target;
        StartSmoothScrollRendering();
        return true;
    }

    private void StartSmoothScrollRendering()
    {
        if (_smoothScrollSubscribed)
            return;

        _smoothScrollLastRenderingTime = TimeSpan.Zero;
        CompositionTarget.Rendering += SmoothScroll_Rendering;
        _smoothScrollSubscribed = true;
    }

    private void SmoothScroll_Rendering(object? sender, EventArgs e)
    {
        var renderingTime = e is RenderingEventArgs args
            ? args.RenderingTime
            : _smoothScrollLastRenderingTime + TimeSpan.FromSeconds(1d / 60d);
        var deltaSeconds = _smoothScrollLastRenderingTime == TimeSpan.Zero
            ? 1d / 60d
            : Math.Clamp(
                (renderingTime - _smoothScrollLastRenderingTime).TotalSeconds,
                1d / 240d,
                1d / 30d);
        _smoothScrollLastRenderingTime = renderingTime;

        // Frame-rate independent ease-out: wheel input updates the destination,
        // while the viewport glides toward it without abrupt per-notch jumps.
        var blend = 1d - Math.Exp(-deltaSeconds * 12d);
        List<ScrollViewer>? completed = null;

        foreach (var pair in _smoothScrollTargets)
        {
            var viewer = pair.Key;
            if (!viewer.IsLoaded)
            {
                (completed ??= []).Add(viewer);
                continue;
            }

            var target = Math.Clamp(pair.Value, 0d, viewer.ScrollableHeight);
            var distance = target - viewer.VerticalOffset;
            var nextOffset = Math.Abs(distance) < 0.65d
                ? target
                : viewer.VerticalOffset + distance * blend;

            viewer.ScrollToVerticalOffset(nextOffset);
            if (Math.Abs(target - nextOffset) < 0.65d)
            {
                viewer.ScrollToVerticalOffset(target);
                (completed ??= []).Add(viewer);
            }
        }

        if (completed is not null)
        {
            foreach (var viewer in completed)
                _smoothScrollTargets.Remove(viewer);
        }

        if (_smoothScrollTargets.Count == 0)
        {
            CompositionTarget.Rendering -= SmoothScroll_Rendering;
            _smoothScrollSubscribed = false;
            _smoothScrollLastRenderingTime = TimeSpan.Zero;
        }
    }

    private void BuildsContentScrollViewer_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ScrollViewer viewer ||
            Keyboard.FocusedElement is TextBoxBase or ComboBox or PasswordBox)
        {
            return;
        }

        var currentTarget = _smoothScrollTargets.TryGetValue(viewer, out var pending)
            ? pending
            : viewer.VerticalOffset;
        var page = Math.Max(120d, viewer.ViewportHeight * 0.82d);
        var target = e.Key switch
        {
            Key.PageDown => currentTarget + page,
            Key.PageUp => currentTarget - page,
            Key.Home => 0d,
            Key.End => viewer.ScrollableHeight,
            Key.Down => currentTarget + 44d,
            Key.Up => currentTarget - 44d,
            _ => double.NaN
        };

        if (double.IsNaN(target) || !QueueSmoothScrollTo(viewer, target))
            return;

        e.Handled = true;
    }

    private void AnimateBuildSection(FrameworkElement element, double offset = 12d, int durationMs = 230)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 0d;

        var transform = element.RenderTransform as TranslateTransform ?? new TranslateTransform();
        element.RenderTransform = transform;
        transform.BeginAnimation(TranslateTransform.YProperty, null);
        transform.Y = offset;

        var fade = new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        fade.Completed += (_, _) =>
        {
            if (element.IsLoaded)
                element.Opacity = 1d;
        };

        var slide = new DoubleAnimation(offset, 0d, TimeSpan.FromMilliseconds(durationMs + 45))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        slide.Completed += (_, _) =>
        {
            if (element.IsLoaded)
                transform.Y = 0d;
        };

        element.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        transform.BeginAnimation(TranslateTransform.YProperty, slide, HandoffBehavior.SnapshotAndReplace);
    }

    private int _communityCardAnimationIndex;
    private int _localCardAnimationIndex;

    private void BuildCard_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement card || card.Tag is bool alreadyAnimated && alreadyAnimated)
            return;

        card.Tag = true;
        var index = card.DataContext switch
        {
            PublicModpack => _communityCardAnimationIndex++,
            LocalModpack => _localCardAnimationIndex++,
            _ => 0
        };
        var transform = card.RenderTransform as TranslateTransform ?? new TranslateTransform();
        card.RenderTransform = transform;
        transform.BeginAnimation(TranslateTransform.YProperty, null);

        if (index >= 12)
        {
            card.Opacity = 1d;
            transform.Y = 0d;
            return;
        }

        card.Opacity = 0d;
        transform.Y = 10d;
        var delay = TimeSpan.FromMilliseconds(index * 22d);
        var fade = new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(190d))
        {
            BeginTime = delay,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        fade.Completed += (_, _) =>
        {
            if (card.IsLoaded)
                card.Opacity = 1d;
        };

        var slide = new DoubleAnimation(10d, 0d, TimeSpan.FromMilliseconds(240d))
        {
            BeginTime = delay,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        slide.Completed += (_, _) =>
        {
            if (card.IsLoaded)
                transform.Y = 0d;
        };

        card.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        transform.BeginAnimation(TranslateTransform.YProperty, slide, HandoffBehavior.SnapshotAndReplace);
    }

    private async Task LoadSettingsAsync()
    {
        _isApplyingSettings = true;

        try
        {
            _settings = await _settingsService.LoadAsync();
            _draftWallpaperPath = _settings.WallpaperPath;
            _draftButtonSoundPreset = _settings.ButtonSoundPreset;
            _draftSelectedVersionId = _settings.SelectedVersionId;
            _draftSelectedLoader = _settings.SelectedLoader;
            _draftSelectedModpackId = _settings.SelectedModpackId;
            _draftPlayerNickname = _settings.PlayerNickname;
            ButtonSoundPresetComboBox.SelectedValue = _draftButtonSoundPreset;
            _buttonSoundService?.SetPressPreset(_draftButtonSoundPreset);

            QuickNicknameBox.Text = _settings.PlayerNickname;
            RamSlider.Value = Math.Clamp(_settings.MaximumRamMb, 1024, 16384);
            BackgroundDimSlider.Value = Math.Clamp(_settings.BackgroundDimPercent, 10, 90);
            WallpaperDepthSlider.Value = Math.Clamp(_settings.WallpaperDepthPercent, 0, 100);
            WallpaperClaritySlider.Value = Math.Clamp(_settings.WallpaperClarityPercent, 0, 100);
            WallpaperContrastSlider.Value = Math.Clamp(_settings.WallpaperContrastPercent, 50, 160);
            WallpaperWarmthSlider.Value = Math.Clamp(_settings.WallpaperWarmthPercent, -50, 50);
            WallpaperVignetteSlider.Value = Math.Clamp(_settings.WallpaperVignettePercent, 0, 100);
            WallpaperSaturationSlider.Value = Math.Clamp(_settings.WallpaperSaturationPercent, 0, 160);
            WallpaperZoomSlider.Value = Math.Clamp(_settings.WallpaperZoomPercent, 100, 180);
            WallpaperOffsetXSlider.Value = Math.Clamp(_settings.WallpaperOffsetXPercent, -100, 100);
            WallpaperOffsetYSlider.Value = Math.Clamp(_settings.WallpaperOffsetYPercent, -100, 100);
            // UI sliders represent transparency (right = more transparent); persisted values remain opacity for backwards compatibility.
            TabOpacitySlider.Value = Math.Clamp(100 - _settings.TabOpacityPercent, 0, 80);
            DrawerBackgroundOpacitySlider.Value = Math.Clamp(100 - _settings.DrawerBackgroundOpacityPercent, 0, 45);
            UpdateWallpaperEffectLabels();
            UpdateWallpaperCropLabels();
            LoadAccentGradientSettings();
            ApplyTopNavigationAppearance();
            ApplyDrawerBackgroundAppearance();
            ApplyWallpaperCropTransform();
            FullscreenCheckBox.IsChecked = _settings.IsFullscreen;

            SelectResolution(_settings.GameWidth, _settings.GameHeight);
            SelectMainLoader(_settings.SelectedLoader);


            WallpaperPathText.Text = string.IsNullOrWhiteSpace(_settings.WallpaperPath)
                ? "Стандартный фон Vector"
                : Path.GetFileName(_settings.WallpaperPath);

            await ApplyWallpaperAsync(_settings.WallpaperPath);
            ApplyWallpaperCropTransform();
            UpdateRamLabel();
            UpdateResolutionLabel();
            UpdateDimLabel();
        }
        catch (Exception ex)
        {
            GameSettingsStatusText.Text = "Не удалось загрузить часть настроек: " + ex.Message;
        }
        finally
        {
            _isApplyingSettings = false;
        }
    }

    private async Task LoadVersionsAsync()
    {
        try
        {
            var versions = await _versionService.GetVersionsAsync();
            _releaseVersions.Clear();

            foreach (var version in versions.Where(v => v.Type == "release"))
                _releaseVersions.Add(version);

            var selectedProfile = _launcherProfiles.FirstOrDefault(profile =>
                string.Equals(profile.Id, _settings.SelectedProfileId, StringComparison.Ordinal));
            if (selectedProfile is not null &&
                !_releaseVersions.Any(version => string.Equals(
                    version.Id, selectedProfile.GameVersion, StringComparison.OrdinalIgnoreCase)))
            {
                _releaseVersions.Insert(0, new MinecraftVersion
                {
                    Id = selectedProfile.GameVersion,
                    Type = "release"
                });
            }

            var selected = selectedProfile is not null
                ? _releaseVersions.FirstOrDefault(version => string.Equals(
                    version.Id, selectedProfile.GameVersion, StringComparison.OrdinalIgnoreCase))
                : _releaseVersions.FirstOrDefault(version => string.Equals(
                    version.Id, _settings.SelectedVersionId, StringComparison.OrdinalIgnoreCase));

            _isSyncingVersionSelection = true;
            _isApplyingSettings = true;
            try
            {
                MainVersionCombo.SelectedItem = selected ?? _releaseVersions.FirstOrDefault();
                if (selectedProfile is not null)
                    SelectMainLoader(selectedProfile.Loader);
            }
            finally
            {
                _isApplyingSettings = false;
                _isSyncingVersionSelection = false;
            }

            if (selectedProfile is not null)
            {
                _draftSelectedVersionId = selectedProfile.GameVersion;
                _draftSelectedLoader = selectedProfile.Loader;
                PlayButton.ToolTip =
                    $"Профиль {selectedProfile.Name} · Minecraft {selectedProfile.GameVersion} · {selectedProfile.Loader}";
                UpdateMainSummary();
            }
            else if (MainVersionCombo.SelectedItem is MinecraftVersion selectedVersion)
            {
                _draftSelectedVersionId = selectedVersion.Id;
                PlayButton.ToolTip = $"Minecraft {selectedVersion.Id}";
                UpdateMainSummary();
            }
            else
            {
                PlayButton.ToolTip = "Каталог версий пуст.";
            }

            if (InstanceCreationOverlay.Visibility == Visibility.Visible)
                RefreshInstanceVersionChoices();
        }
        catch (HttpRequestException)
        {
            PlayButton.ToolTip = "Не удалось загрузить версии. Проверь интернет-подключение.";
        }
        catch (TaskCanceledException)
        {
            PlayButton.ToolTip = "Сервер версий не ответил вовремя.";
        }
        catch (Exception ex)
        {
            PlayButton.ToolTip = "Ошибка каталога версий.";
            StartupLog.Write("Не удалось обновить каталог версий.", ex);
        }
    }

    private async Task RefreshModpacksAsync()
    {
        try
        {
            var packs = await _modpackService.GetAllAsync();
            _localCardAnimationIndex = 0;
            _localModpacks.Clear();

            foreach (var pack in packs)
                _localModpacks.Add(pack);

            RefreshVisibleModpacks();
            QuickModpackEmptyText.Visibility = _localModpacks.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            UpdateQuickModpackSelectionDisplay();
        }
        catch (Exception ex)
        {
            SetStatus("Не удалось обновить библиотеку сборок: " + ex.Message);
            StartupLog.Write("Не удалось обновить библиотеку сборок.", ex);
        }
    }

    private async Task RefreshLauncherProfilesAsync()
    {
        try
        {
            var profiles = await _profileService.GetProfilesAsync();
            _launcherProfiles.Clear();
            foreach (var profile in profiles)
                _launcherProfiles.Add(profile);

            if (!_launcherProfiles.Any(profile =>
                    string.Equals(profile.Id, _settings.SelectedProfileId, StringComparison.Ordinal)))
            {
                _settings.SelectedProfileId = string.Empty;
                await _settingsService.SaveSelectedProfileIdAsync(string.Empty);
            }

            UpdateQuickModpackSelectionDisplay();

            var activeProfile = _launcherProfiles.FirstOrDefault(profile =>
                string.Equals(profile.Id, _settings.SelectedProfileId, StringComparison.Ordinal));
            if (activeProfile is not null)
                SyncMainControlsToProfile(activeProfile);
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось загрузить игровые профили.", ex);
            SetStatus("Не удалось загрузить игровые профили: " + ex.Message);
        }
    }

    private async Task RefreshCommunityCatalogAsync()
    {
        CommunityModpackDetailPanel.Visibility = Visibility.Collapsed;
        CommunityCatalogListPanel.Visibility = Visibility.Visible;

        if (!_communityService.IsConfigured)
        {
            CommunityCatalogStatusText.Text = "Каталог сейчас недоступен. Проверь подключение.";
            CommunityCatalogStatusText.Visibility = Visibility.Visible;
            CommunityCatalogEmptyText.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            var packs = await _communityService.SearchPublicModpacksAsync(CommunityCatalogSearchBox.Text);
            _communityCardAnimationIndex = 0;
            _communityModpacks.Clear();
            foreach (var pack in packs)
                _communityModpacks.Add(pack);

            CommunityCatalogStatusText.Visibility = Visibility.Collapsed;
            CommunityCatalogCountText.Text = $"Всего {packs.Count} сборок";
            CommunityCatalogEmptyText.Visibility = packs.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            CommunityCatalogStatusText.Text = ex.Message;
            CommunityCatalogStatusText.Visibility = Visibility.Visible;
            CommunityCatalogEmptyText.Visibility = Visibility.Collapsed;
        }
    }

    private async void RefreshCommunityCatalog_Click(object sender, RoutedEventArgs e)
    {
        if (MyModpacksPanel.Visibility == Visibility.Visible)
        {
            RefreshVisibleModpacks();
            return;
        }

        await RefreshCommunityCatalogAsync();
    }

    private async void CommunityCatalogSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        await RefreshCommunityCatalogAsync();
    }

    private void CommunityCatalogSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ModpackSearchBox is not null &&
            !string.Equals(ModpackSearchBox.Text, CommunityCatalogSearchBox.Text, StringComparison.Ordinal))
        {
            ModpackSearchBox.Text = CommunityCatalogSearchBox.Text;
        }
    }

    private void ShowCommunityModpackDetails_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not PublicModpack pack)
            return;

        _communityCatalogScrollOffset = BuildsContentScrollViewer.VerticalOffset;
        _selectedCommunityModpack = pack;
        CommunityDetailNameText.Text = pack.Name;
        CommunityDetailCreatorText.Text = pack.DisplayCreator;
        CommunityDetailMetaText.Text = pack.DisplayMeta + " · " + pack.DisplayCreatedAt;
        CommunityDetailDescriptionText.Text = string.IsNullOrWhiteSpace(pack.Description)
            ? "Автор не добавил описание."
            : pack.Description;
        CommunityDetailModsItems.ItemsSource = pack.ModNames;
        CommunityDetailModsEmptyText.Visibility = pack.ModNames.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        CommunityCatalogListPanel.Visibility = Visibility.Collapsed;
        CommunityModpackDetailPanel.Visibility = Visibility.Visible;
        BuildsContentScrollViewer.UpdateLayout();
        QueueSmoothScrollTo(BuildsContentScrollViewer, 0d);
        AnimateBuildSection(CommunityModpackDetailPanel, offset: 10d, durationMs: 210);
    }

    private void BackFromCommunityModpackDetails_Click(object sender, RoutedEventArgs e)
    {
        _selectedCommunityModpack = null;
        CommunityModpackDetailPanel.Visibility = Visibility.Collapsed;
        CommunityCatalogListPanel.Visibility = Visibility.Visible;
        BuildsContentScrollViewer.UpdateLayout();
        QueueSmoothScrollTo(BuildsContentScrollViewer, _communityCatalogScrollOffset);
        AnimateBuildSection(CommunityCatalogListPanel, offset: 8d, durationMs: 190);
    }

    private void OpenSelectedCommunityModpack_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCommunityModpack is not { } pack)
            return;

        OpenCommunityDriveLink(pack);
    }

    private void OpenCommunityDriveLink(PublicModpack pack)
    {
        if (!SupabaseCommunityService.TryNormalizeGoogleDriveUrl(
                pack.DriveUrl, out var safeUrl, out _))
        {
            MessageBox.Show(
                "Каталог содержит некорректную ссылку. Она не будет открыта.",
                "Ссылка заблокирована",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var confirmation = MessageBox.Show(
            "Откроется Google Drive автора. Vector проверяет только адрес ссылки и не сканирует архив на вирусы. Перед запуском скачанного ZIP проверь его антивирусом.\n\nПродолжить?",
            "Внешняя ссылка Google Drive",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirmation != MessageBoxResult.Yes)
            return;

        try
        {
            Process.Start(new ProcessStartInfo(safeUrl) { UseShellExecute = true });
            SetStatus($"Открыта сборка «{pack.Name}» в Google Drive.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть Google Drive", ex);
        }
    }

    private void SetModpackLibraryTab(bool showCatalog)
    {
        CommunityCatalogPanel.Visibility = showCatalog ? Visibility.Visible : Visibility.Collapsed;
        MyModpacksPanel.Visibility = showCatalog ? Visibility.Collapsed : Visibility.Visible;
        BuildEditorPanel.Visibility = Visibility.Collapsed;
        CommunityModpackDetailPanel.Visibility = Visibility.Collapsed;
        CommunityCatalogListPanel.Visibility = Visibility.Visible;

        BuildsContentScrollViewer.ScrollToTop();
        AnimateBuildSection(showCatalog ? CommunityCatalogPanel : MyModpacksPanel,
            offset: 10d, durationMs: 220);

        var active = Color.FromRgb(64, 64, 64);
        var idle = Color.FromRgb(31, 31, 31);
        AnimateBuildTabButton(ModpackCatalogTabButton, showCatalog ? active : idle);
        AnimateBuildTabButton(MyModpacksTabButton, showCatalog ? idle : active);
        AnimateBuildTabButton(CreateModpackTabButton, idle);
    }

    private static void AnimateBuildTabButton(Button button, Color targetColor)
    {
        var brush = button.Background is SolidColorBrush current
            ? current.CloneCurrentValue()
            : new SolidColorBrush(targetColor);
        button.Background = brush;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);

        var animation = new ColorAnimation(
            brush.Color,
            targetColor,
            TimeSpan.FromMilliseconds(170d))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) => brush.Color = targetColor;
        brush.BeginAnimation(
            SolidColorBrush.ColorProperty,
            animation,
            HandoffBehavior.SnapshotAndReplace);
    }

    private async void ShowCommunityCatalog_Click(object sender, RoutedEventArgs e)
    {
        SetModpackLibraryTab(showCatalog: true);
        await RefreshCommunityCatalogAsync();
    }

    private void ShowMyModpacks_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SetModpackLibraryTab(showCatalog: false);

            // Clearing the shared search box refreshes the local list through TextChanged.
            // Avoid doing the same collection rebuild a second time.
            if (string.IsNullOrEmpty(CommunityCatalogSearchBox.Text))
                RefreshVisibleModpacks();
            else
                CommunityCatalogSearchBox.Clear();
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось открыть список моих сборок.", ex);
            SetStatus("Не удалось открыть мои сборки: " + ex.Message);
        }
    }

    private void ModpackSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        => RefreshVisibleModpacks();

    private void RefreshVisibleModpacks()
    {
        var query = ModpackSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(query)
            ? _localModpacks.ToArray()
            : _localModpacks.Where(pack =>
                    pack.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    pack.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    pack.DisplayCreatorNickname.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToArray();

        _visibleModpacks.Clear();
        foreach (var pack in filtered)
            _visibleModpacks.Add(pack);

        ModpacksEmptyText.Visibility = _localModpacks.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        ModpacksSearchEmptyText.Visibility = _localModpacks.Count > 0 && filtered.Length == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    // Top navigation opens one focused panel at a time.
    private void TopNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (_isDrawerAnimating ||
            sender is not Button button ||
            button.Tag is not string page)
            return;

        if (_isDrawerOpen && string.Equals(_activeDrawerPage, page, StringComparison.Ordinal))
        {
            CloseDrawer();
            return;
        }

        if (_isDrawerOpen)
        {
            SwitchDrawerPage(page);
            return;
        }

        OpenDrawer(page, button);
    }

    private void OpenDrawer(string page, Button sourceButton)
    {
        CloseAiChatPanel(immediate: true);
        SetDrawingMode(false, restoreCursorGlow: false);
        CloseDrawingDock();
        SetCursorGlowEnabled(false);
        _isDrawerOpen = true;
        _isDrawerAnimating = true;
        DrawerOverlay.Visibility = Visibility.Visible;
        DrawerBackdrop.IsHitTestVisible = false;

        RestoreDrawerSourceButton();
        SetDrawerPageTitle(page);
        SetTopNavigationState(page);

        ProfilePanel.Visibility = Visibility.Collapsed;
        PacksPanel.Visibility = Visibility.Collapsed;
        AiPanel.Visibility = Visibility.Collapsed;
        LookSettingsPanel.Visibility = Visibility.Collapsed;

        _activeDrawerPage = page;
        _activeDrawerPanel = GetDrawerPanel(page);
        _activeDrawerPanel.Visibility = Visibility.Visible;
        _activeDrawerPanel.Opacity = 0;
        SetPanelOffset(_activeDrawerPanel, 14);

        sourceButton.ApplyTemplate();
        sourceButton.BeginAnimation(UIElement.OpacityProperty, null);
        var presenter = sourceButton.Template.FindName(
            "ButtonContentPresenter",
            sourceButton) as ContentPresenter;
        presenter?.BeginAnimation(UIElement.OpacityProperty, null);

        _drawerSourceButton = sourceButton;
        _drawerSourceButtonOpacity = sourceButton.Opacity;
        sourceButton.Opacity = 0d;
        _drawerSourcePresenter = presenter;
        _drawerSourcePresenterOpacity = presenter?.Opacity ?? 1;

        if (presenter is null)
            StartupLog.Write("Не удалось найти визуальный слой текста вкладки; открываю меню без отдельного затухания подписи.");

        // Start on the same input frame as the tab click, without a separate label-fade delay.
        if (presenter is not null)
        {
            presenter.BeginAnimation(UIElement.OpacityProperty, null);
            presenter.Opacity = 0;
        }
        BeginDrawerMorph(sourceButton);
    }

    private void BeginDrawerMorph(Button sourceButton)
    {
        if (!_isDrawerOpen)
            return;

        // Freeze the source tab at its resting size so the panel grows from its exact tap point.
        if (_magneticStates.TryGetValue(sourceButton, out var magneticState))
        {
            magneticState.IsHovered = false;
            magneticState.IsPressed = false;
            magneticState.Scale.ScaleX = 1d;
            magneticState.Scale.ScaleY = 1d;
            magneticState.Translation.X = 0d;
            magneticState.Translation.Y = 0d;
            magneticState.TargetScaleX = 1d;
            magneticState.TargetScaleY = 1d;
            magneticState.TargetX = 0d;
            magneticState.TargetY = 0d;
            ResetMagneticContentTarget(magneticState);
            if (magneticState.ContentScale is { } contentScale)
            {
                contentScale.ScaleX = 1d;
                contentScale.ScaleY = 1d;
            }
            if (magneticState.ContentSkew is { } contentSkew)
            {
                contentSkew.AngleX = 0d;
                contentSkew.AngleY = 0d;
            }
            if (magneticState.ContentTranslation is { } contentTranslation)
            {
                contentTranslation.X = 0d;
                contentTranslation.Y = 0d;
            }

            _movingMagneticStates.Remove(magneticState);
        }

        DrawerOverlay.UpdateLayout();
        DrawerCanvas.UpdateLayout();
        sourceButton.UpdateLayout();

        _drawerSourceCenter = sourceButton.TranslatePoint(
            new Point(sourceButton.ActualWidth / 2d, sourceButton.ActualHeight / 2d),
            DrawerCanvas);
        _drawerSourceSize = new Size(
            Math.Max(1d, sourceButton.ActualWidth),
            Math.Max(1d, sourceButton.ActualHeight));

        _drawerTargetSize = new Size(
            Math.Min(760d, Math.Max(1d, DrawerCanvas.ActualWidth - 68d)),
            Math.Min(620d, Math.Max(1d, DrawerCanvas.ActualHeight - 48d)));
        _drawerTargetCenter = new Point(
            DrawerCanvas.ActualWidth / 2d,
            DrawerCanvas.ActualHeight / 2d);

        var hostLeft = _drawerTargetCenter.X - _drawerTargetSize.Width / 2d;
        var hostTop = _drawerTargetCenter.Y - _drawerTargetSize.Height / 2d;

        DrawerMotionHost.Width = _drawerTargetSize.Width;
        DrawerMotionHost.Height = _drawerTargetSize.Height;
        Canvas.SetLeft(DrawerMotionHost, hostLeft);
        Canvas.SetTop(DrawerMotionHost, hostTop);

        // Keep the transform origin at the card centre, then translate that centre
        // to the exact tab centre. This works even for tabs outside the card bounds.
        DrawerMotionHost.RenderTransformOrigin = new Point(0.5d, 0.5d);

        _drawerSourceScaleX = Math.Clamp(
            _drawerSourceSize.Width / _drawerTargetSize.Width, 0.045d, 0.42d);
        _drawerSourceScaleY = Math.Clamp(
            _drawerSourceSize.Height / _drawerTargetSize.Height, 0.035d, 0.22d);

        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _drawerHostTranslation.BeginAnimation(TranslateTransform.XProperty, null);
        _drawerHostTranslation.BeginAnimation(TranslateTransform.YProperty, null);
        _drawerHostScale.ScaleX = _drawerSourceScaleX;
        _drawerHostScale.ScaleY = _drawerSourceScaleY;
        _drawerHostTranslation.X = _drawerSourceCenter.X - _drawerTargetCenter.X;
        _drawerHostTranslation.Y = _drawerSourceCenter.Y - _drawerTargetCenter.Y;

        DrawerMotionHost.BeginAnimation(UIElement.OpacityProperty, null);
        DrawerMotionHost.Opacity = 1d;
        DrawerMotionHost.IsHitTestVisible = false;

        DrawerPanelContent.BeginAnimation(OpacityProperty, null);
        DrawerPanelContent.Opacity = 0d;

        DrawerLiquidShape.BeginAnimation(UIElement.OpacityProperty, null);
        DrawerLiquidShape.Opacity = 0d;

        _mainScreenBlur.BeginAnimation(BlurEffect.RadiusProperty, null);
        _mainScreenBlur.Radius = 0d;

        _mainScreenBlur.BeginAnimation(
            BlurEffect.RadiusProperty,
            new DoubleAnimation(0d, 17d, GetDrawerOpenDuration(560d))
            {
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
            });

        var expandX = new DoubleAnimation(
            _drawerSourceScaleX, 1d, GetDrawerOpenDuration(625d))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
        };
        var expandY = new DoubleAnimation(
            _drawerSourceScaleY, 1d, GetDrawerOpenDuration(625d))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
        };
        expandY.Completed += DrawerOpenAnimation_Completed;

        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleXProperty, expandX);
        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleYProperty, expandY);
        _drawerHostTranslation.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(_drawerHostTranslation.X, 0d, GetDrawerOpenDuration(625d))
            {
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
            });
        _drawerHostTranslation.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(_drawerHostTranslation.Y, 0d, GetDrawerOpenDuration(625d))
            {
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
            });

        DrawerPanelContent.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0d, 1d, GetDrawerOpenDuration(390d))
            {
                BeginTime = GetDrawerOpenDuration(110d),
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
            });

        if (_activeDrawerPanel is not null)
        {
            _activeDrawerPanel.BeginAnimation(OpacityProperty, null);
            _activeDrawerPanel.Opacity = 0d;
            SetPanelOffset(_activeDrawerPanel, 14d);
            if (_activeDrawerPanel is ScrollViewer scrollViewer)
                scrollViewer.ScrollToTop();

            AnimatePanelIn(_activeDrawerPanel, GetDrawerOpenDuration(175d));
        }
    }

    private void DrawerOpenAnimation_Completed(object? sender, EventArgs e)
    {
        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _drawerHostTranslation.BeginAnimation(TranslateTransform.XProperty, null);
        _drawerHostTranslation.BeginAnimation(TranslateTransform.YProperty, null);
        _drawerHostScale.ScaleX = 1d;
        _drawerHostScale.ScaleY = 1d;
        _drawerHostTranslation.X = 0d;
        _drawerHostTranslation.Y = 0d;

        DrawerMotionHost.Opacity = 1d;
        DrawerPanelContent.BeginAnimation(OpacityProperty, null);
        DrawerPanelContent.Opacity = 1d;
        DrawerMotionHost.IsHitTestVisible = true;
        DrawerBackdrop.IsHitTestVisible = true;

        if (_activeDrawerPanel is not null)
        {
            _activeDrawerPanel.BeginAnimation(OpacityProperty, null);
            _activeDrawerPanel.Opacity = 1d;
            GetPanelTransform(_activeDrawerPanel).BeginAnimation(
                TranslateTransform.YProperty, null);
            GetPanelTransform(_activeDrawerPanel).Y = 0d;
        }

        _isDrawerAnimating = false;
    }

    private void SwitchDrawerPage(string page)
    {
        CloseAiChatPanel(immediate: true);
        if (string.Equals(_activeDrawerPage, page, StringComparison.Ordinal))
            return;

        var previous = _activeDrawerPanel;
        var next = GetDrawerPanel(page);

        if (string.Equals(_activeDrawerPage, "Look", StringComparison.Ordinal))
            DiscardUnsavedAppearanceDraft();

        // Only one ScrollViewer may be visible inside DrawerContentHost.
        if (previous is not null)
        {
            previous.BeginAnimation(OpacityProperty, null);
            previous.Visibility = Visibility.Collapsed;
            previous.Opacity = 1;
            GetPanelTransform(previous).BeginAnimation(TranslateTransform.YProperty, null);
            GetPanelTransform(previous).Y = 0;
        }

        _activeDrawerPage = page;
        _activeDrawerPanel = next;
        SetDrawerPageTitle(page);
        SetTopNavigationState(page);

        next.BeginAnimation(OpacityProperty, null);
        next.Visibility = Visibility.Visible;
        next.Opacity = 0;
        SetPanelOffset(next, 14);
        if (next is ScrollViewer scrollViewer)
            scrollViewer.ScrollToTop();
        AnimatePanelIn(next);
    }

    private FrameworkElement GetDrawerPanel(string page) => ResolveDrawerPanel(page);

    private FrameworkElement ResolveDrawerPanel(string page)
    {
        return page switch
        {
            "AI" => AiPanel,
            "Packs" => PacksPanel,
            "Look" => LookSettingsPanel,
            _ => ProfilePanel
        };
    }

    private void SetDrawerPageTitle(string page)
    {
        DrawerTitleText.Text = page switch
        {
            "AI" => "Vector AI",
            "Packs" => "Сборки сообщества",
            "Look" => "Персонализация",
            _ => "Профиль игрока"
        };
    }

    private void SetTopNavigationState(string page)
    {
        _topNavigationActivePage = page;
        ApplyTopNavigationAppearance();
    }

    private Color GetEffectiveAccentColor() => _accentColor;

    private LinearGradientBrush CreateAccentGradientBrush(bool hover = false)
    {
        var colors = _draftAccentGradientStops.Count >= 2
            ? _draftAccentGradientStops
            : new List<Color> { _accentColor, _accentColor };
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0d, 0.5d),
            EndPoint = new Point(1d, 0.5d),
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };

        for (var index = 0; index < colors.Count; index++)
        {
            var color = colors[index];
            if (hover)
            {
                color = Color.FromRgb(
                    (byte)Math.Min(255, color.R + 24),
                    (byte)Math.Min(255, color.G + 24),
                    (byte)Math.Min(255, color.B + 24));
            }

            var offset = colors.Count <= 1 ? 0d : index / (double)(colors.Count - 1);
            brush.GradientStops.Add(new GradientStop(color, offset));
        }

        // Frozen brushes are safe to share between controls. Replace them when the
        // palette changes; never mutate a Freezable already consumed by WPF.
        if (brush.CanFreeze)
            brush.Freeze();

        return brush;
    }

    private void RefreshAccentResources()
    {
        var effectiveAccent = GetEffectiveAccentColor();
        var hoverAccent = Color.FromRgb(
            (byte)Math.Min(255, effectiveAccent.R + 24),
            (byte)Math.Min(255, effectiveAccent.G + 24),
            (byte)Math.Min(255, effectiveAccent.B + 24));

        Application.Current.Resources["AccentColor"] = effectiveAccent;
        Application.Current.Resources["AccentHoverColor"] = hoverAccent;

        // DynamicResource consumers follow these replacements without mutating
        // resource brushes that WPF may have frozen at load time.
        Application.Current.Resources["AccentBrush"] = CreateAccentGradientBrush();
        Application.Current.Resources["AccentHoverBrush"] = CreateAccentGradientBrush(hover: true);
    }


    private void ApplyTopNavigationAppearance()
    {
        var opacityPercent = Math.Clamp(
            (int)Math.Round(100d - TabOpacitySlider.Value),
            20,
            100);
        var alpha = (byte)Math.Round(opacityPercent * 255d / 100d);
        var activeAccent = GetEffectiveAccentColor();

        foreach (var button in new[] { TopAiButton, TopPacksButton, TopLookButton, TopProfileButton })
        {
            var selected = string.Equals(
                button.Tag?.ToString(), _topNavigationActivePage, StringComparison.Ordinal);
            var background = selected
                ? Color.FromArgb(alpha, 62, 62, 62)
                : Color.FromArgb(alpha, 30, 30, 30);
            var border = selected
                ? Color.FromArgb(alpha, activeAccent.R, activeAccent.G, activeAccent.B)
                : Color.FromArgb(alpha, 78, 78, 78);

            button.Background = new SolidColorBrush(background);
            button.BorderBrush = new SolidColorBrush(border);
            button.Foreground = Brushes.White;
            button.Opacity = 1d;
        }
    }

    private static Color GetThemePresetColor(string preset) =>
        preset switch
        {
            "Ice" => Color.FromRgb(112, 199, 255),
            "Violet" => Color.FromRgb(183, 153, 255),
            "Emerald" => Color.FromRgb(112, 214, 174),
            "Amber" => Color.FromRgb(242, 190, 112),
            "Rose" => Color.FromRgb(255, 134, 165),
            "Ocean" => Color.FromRgb(85, 214, 208),
            _ => Color.FromRgb(228, 228, 228)
        };

    private void LoadAccentGradientSettings()
    {
        var colors = new List<Color>();
        foreach (var token in (_settings.AccentGradientStops ?? string.Empty)
                     .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (ColorConverter.ConvertFromString(token) is Color color)
                    colors.Add(Color.FromRgb(color.R, color.G, color.B));
            }
            catch (FormatException)
            {
                // Ignore malformed stored stops and use the built-in preset as fallback.
            }
        }

        if (colors.Count < 2)
        {
            var fallback = GetThemePresetColor(_settings.ThemePreset);
            colors = [fallback, fallback];
            _draftThemePreset = _settings.ThemePreset;
        }
        else
        {
            _draftThemePreset = string.IsNullOrWhiteSpace(_settings.ThemePreset)
                ? "Custom"
                : _settings.ThemePreset;
        }

        _draftAccentGradientStops.Clear();
        _draftAccentGradientStops.AddRange(colors.Take(5));
        _selectedAccentGradientStop = 0;
        _accentColor = _draftAccentGradientStops[0];
        ColorToHsv(_accentColor, out _accentHue, out _accentSaturation, out _accentValue);

        RefreshAccentResources();
        UpdateAccentPaletteAppearance();
        UpdateQuickNicknameSurfaceAppearance(QuickNicknameBox.IsKeyboardFocusWithin);
        ApplyTopNavigationAppearance();
        UpdateAccentPickerVisuals();
    }

    private void ApplyThemePreset(string preset)
    {
        var color = GetThemePresetColor(preset);
        _draftThemePreset = preset;
        _draftAccentGradientStops.Clear();
        _draftAccentGradientStops.Add(color);
        _draftAccentGradientStops.Add(color);
        _selectedAccentGradientStop = 0;
        _accentColor = color;
        ColorToHsv(_accentColor, out _accentHue, out _accentSaturation, out _accentValue);

        RefreshAccentResources();
        UpdateAccentPaletteAppearance();
        UpdateQuickNicknameSurfaceAppearance(QuickNicknameBox.IsKeyboardFocusWithin);
        ApplyTopNavigationAppearance();
        UpdateAccentPickerVisuals();
    }

    private void UpdateAccentPaletteAppearance()
    {
        var swatches = new[]
        {
            (AccentGraphiteButton, "Graphite"),
            (AccentIceButton, "Ice"),
            (AccentVioletButton, "Violet"),
            (AccentEmeraldButton, "Emerald"),
            (AccentAmberButton, "Amber"),
            (AccentRoseButton, "Rose"),
            (AccentOceanButton, "Ocean")
        };

        foreach (var (button, preset) in swatches)
        {
            var selected = string.Equals(_draftThemePreset, preset, StringComparison.Ordinal);
            button.BorderThickness = selected ? new Thickness(2.5d) : new Thickness(1d);
            button.BorderBrush = selected
                ? new SolidColorBrush(GetEffectiveAccentColor())
                : new SolidColorBrush(Color.FromRgb(74, 74, 74));
            button.ToolTip = selected ? $"{preset} · выбран" : preset;
        }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _isApplyingSettings || sender is not Button button ||
            button.Tag is not string preset)
            return;

        ApplyThemePreset(preset);
        MarkAppearanceDirty();
    }

    private void AccentGradientStop_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button ||
            !int.TryParse(button.Tag?.ToString(), out var index) ||
            index < 0 ||
            index >= _draftAccentGradientStops.Count)
        {
            return;
        }

        _selectedAccentGradientStop = index;
        _accentColor = _draftAccentGradientStops[index];
        ColorToHsv(_accentColor, out _accentHue, out _accentSaturation, out _accentValue);
        RefreshAccentResources();
        UpdateAccentPaletteAppearance();
        UpdateQuickNicknameSurfaceAppearance(QuickNicknameBox.IsKeyboardFocusWithin);
        ApplyTopNavigationAppearance();
        UpdateAccentPickerVisuals();
    }

    private void AddAccentGradientStop_Click(object sender, RoutedEventArgs e)
    {
        if (_draftAccentGradientStops.Count >= 5)
            return;

        var leftIndex = Math.Clamp(_selectedAccentGradientStop, 0, _draftAccentGradientStops.Count - 2);
        var rightIndex = leftIndex + 1;
        var left = _draftAccentGradientStops[leftIndex];
        var right = _draftAccentGradientStops[rightIndex];
        var midpoint = Color.FromRgb(
            (byte)((left.R + right.R) / 2),
            (byte)((left.G + right.G) / 2),
            (byte)((left.B + right.B) / 2));

        _draftAccentGradientStops.Insert(rightIndex, midpoint);
        _selectedAccentGradientStop = rightIndex;
        _accentColor = midpoint;
        ColorToHsv(_accentColor, out _accentHue, out _accentSaturation, out _accentValue);
        _draftThemePreset = "Custom";
        ApplyAccentPickerChange(markDirty: true);
    }

    private void RemoveAccentGradientStop_Click(object sender, RoutedEventArgs e)
    {
        if (_draftAccentGradientStops.Count <= 2)
            return;

        _draftAccentGradientStops.RemoveAt(_selectedAccentGradientStop);
        _selectedAccentGradientStop = Math.Clamp(
            _selectedAccentGradientStop,
            0,
            _draftAccentGradientStops.Count - 1);
        _accentColor = _draftAccentGradientStops[_selectedAccentGradientStop];
        ColorToHsv(_accentColor, out _accentHue, out _accentSaturation, out _accentValue);
        _draftThemePreset = "Custom";
        ApplyAccentPickerChange(markDirty: true);
    }

    private void AccentSpectrum_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isAccentSpectrumDragging = true;
        AccentSpectrumSurface.CaptureMouse();
        UpdateAccentSpectrumFromPoint(e.GetPosition(AccentSpectrumSurface));
        e.Handled = true;
    }

    private void AccentSpectrum_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isAccentSpectrumDragging && e.LeftButton == MouseButtonState.Pressed)
            UpdateAccentSpectrumFromPoint(e.GetPosition(AccentSpectrumSurface));
    }

    private void AccentSpectrum_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isAccentSpectrumDragging = false;
        AccentSpectrumSurface.ReleaseMouseCapture();
        FlushAccentPickerRefresh();
        e.Handled = true;
    }

    private void AccentHue_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isAccentHueDragging = true;
        AccentHueSurface.CaptureMouse();
        UpdateAccentHueFromPoint(e.GetPosition(AccentHueSurface));
        e.Handled = true;
    }

    private void AccentHue_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isAccentHueDragging && e.LeftButton == MouseButtonState.Pressed)
            UpdateAccentHueFromPoint(e.GetPosition(AccentHueSurface));
    }

    private void AccentHue_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isAccentHueDragging = false;
        AccentHueSurface.ReleaseMouseCapture();
        FlushAccentPickerRefresh();
        e.Handled = true;
    }

    private void AccentPickerSurface_SizeChanged(object sender, SizeChangedEventArgs e) =>
        PositionAccentPickerMarkers();

    private void UpdateAccentSpectrumFromPoint(Point point)
    {
        var width = Math.Max(1d, AccentSpectrumSurface.ActualWidth);
        var height = Math.Max(1d, AccentSpectrumSurface.ActualHeight);
        _accentSaturation = Math.Clamp(point.X / width, 0d, 1d);
        _accentValue = 1d - Math.Clamp(point.Y / height, 0d, 1d);
        SetSelectedAccentColor(HsvToColor(_accentHue, _accentSaturation, _accentValue));
    }

    private void UpdateAccentHueFromPoint(Point point)
    {
        var width = Math.Max(1d, AccentHueSurface.ActualWidth);
        _accentHue = Math.Clamp(point.X / width, 0d, 1d) * 360d;
        if (_accentSaturation < 0.05d)
            _accentSaturation = 1d;
        SetSelectedAccentColor(HsvToColor(_accentHue, _accentSaturation, _accentValue));
    }

    private void SetSelectedAccentColor(Color color)
    {
        _accentColor = Color.FromRgb(color.R, color.G, color.B);
        ColorToHsv(_accentColor, out _accentHue, out _accentSaturation, out _accentValue);
        _draftAccentGradientStops[_selectedAccentGradientStop] = _accentColor;
        _draftThemePreset = "Custom";

        // Mouse input can arrive much faster than the display refresh rate.
        // Keep only the latest color and refresh once on the next rendered frame.
        QueueAccentPickerRefresh();
        MarkAppearanceDirty();
    }

    private void QueueAccentPickerRefresh()
    {
        _accentPickerRefreshPending = true;
        if (_accentPickerRenderingSubscribed)
            return;

        _accentPickerRenderingSubscribed = true;
        CompositionTarget.Rendering += AccentPicker_Rendering;
    }

    private void AccentPicker_Rendering(object? sender, EventArgs e)
    {
        if (_accentPickerRenderingSubscribed)
            CompositionTarget.Rendering -= AccentPicker_Rendering;

        _accentPickerRenderingSubscribed = false;
        if (!_accentPickerRefreshPending)
            return;

        _accentPickerRefreshPending = false;
        ApplyAccentPickerChange(markDirty: false);
    }

    private void FlushAccentPickerRefresh()
    {
        if (_accentPickerRenderingSubscribed)
            CompositionTarget.Rendering -= AccentPicker_Rendering;

        _accentPickerRenderingSubscribed = false;
        if (!_accentPickerRefreshPending)
            return;

        _accentPickerRefreshPending = false;
        ApplyAccentPickerChange(markDirty: false);
    }

    private void ApplyAccentPickerChange(bool markDirty)
    {
        RefreshAccentResources();
        UpdateAccentPaletteAppearance();
        UpdateQuickNicknameSurfaceAppearance(QuickNicknameBox.IsKeyboardFocusWithin);
        ApplyTopNavigationAppearance();
        UpdateAccentPickerVisuals();

        if (markDirty)
            MarkAppearanceDirty();
    }

    private void UpdateAccentPickerVisuals()
    {
        if (AccentSpectrumBase is null ||
            AccentSpectrumSurface is null ||
            AccentHueSurface is null)
        {
            return;
        }

        AccentSpectrumBase.Fill = new SolidColorBrush(HsvToColor(_accentHue, 1d, 1d));
        AccentGradientPreview.Background = CreateAccentGradientBrush();
        if (!AccentHexTextBox.IsKeyboardFocusWithin)
        {
            AccentHexTextBox.Text =
                $"#{_accentColor.R:X2}{_accentColor.G:X2}{_accentColor.B:X2}";
        }

        var stopButtons = new[]
        {
            AccentGradientStop0,
            AccentGradientStop1,
            AccentGradientStop2,
            AccentGradientStop3,
            AccentGradientStop4
        };

        for (var index = 0; index < stopButtons.Length; index++)
        {
            var button = stopButtons[index];
            var visible = index < _draftAccentGradientStops.Count;
            button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

            if (!visible)
                continue;

            button.Background = new SolidColorBrush(_draftAccentGradientStops[index]);
            button.BorderThickness = index == _selectedAccentGradientStop
                ? new Thickness(2.5d)
                : new Thickness(1d);
            button.BorderBrush = index == _selectedAccentGradientStop
                ? Brushes.White
                : new SolidColorBrush(Color.FromRgb(74, 74, 74));
            button.ToolTip = index == _selectedAccentGradientStop
                ? $"Точка {index + 1} · выбрана"
                : $"Выбрать точку {index + 1}";
        }

        PositionAccentPickerMarkers();
        RemoveAccentGradientStopButton.IsEnabled = _draftAccentGradientStops.Count > 2;
        AddAccentGradientStopButton.IsEnabled = _draftAccentGradientStops.Count < 5;
    }

    private void PositionAccentPickerMarkers()
    {
        if (AccentSpectrumSurface is not null &&
            AccentSpectrumSelectorTransform is not null)
        {
            AccentSpectrumSelectorTransform.X =
                _accentSaturation * AccentSpectrumSurface.ActualWidth
                - AccentSpectrumSelector.ActualWidth / 2d;
            AccentSpectrumSelectorTransform.Y =
                (1d - _accentValue) * AccentSpectrumSurface.ActualHeight
                - AccentSpectrumSelector.ActualHeight / 2d;
        }

        if (AccentHueSurface is not null &&
            AccentHueMarkerTransform is not null)
        {
            AccentHueMarkerTransform.X =
                _accentHue / 360d * AccentHueSurface.ActualWidth
                - AccentHueMarker.ActualWidth / 2d;
        }
    }

    private void AccentHexTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var value = AccentHexTextBox.Text.Trim();
        if (!value.StartsWith('#'))
            value = "#" + value;

        try
        {
            if (ColorConverter.ConvertFromString(value) is not Color color)
                throw new FormatException("Invalid color.");

            SetSelectedAccentColor(color);
            AccentHexTextBox.Text = $"#{_accentColor.R:X2}{_accentColor.G:X2}{_accentColor.B:X2}";
        }
        catch (FormatException)
        {
            AccentHexTextBox.Text = $"#{_accentColor.R:X2}{_accentColor.G:X2}{_accentColor.B:X2}";
        }
    }

    private static Color HsvToColor(double hue, double saturation, double value)
    {
        hue = ((hue % 360d) + 360d) % 360d;
        saturation = Math.Clamp(saturation, 0d, 1d);
        value = Math.Clamp(value, 0d, 1d);

        var chroma = value * saturation;
        var segment = hue / 60d;
        var secondary = chroma * (1d - Math.Abs(segment % 2d - 1d));
        var (red, green, blue) = segment switch
        {
            < 1d => (chroma, secondary, 0d),
            < 2d => (secondary, chroma, 0d),
            < 3d => (0d, chroma, secondary),
            < 4d => (0d, secondary, chroma),
            < 5d => (secondary, 0d, chroma),
            _ => (chroma, 0d, secondary)
        };
        var match = value - chroma;

        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round((red + match) * 255d), 0d, 255d),
            (byte)Math.Clamp(Math.Round((green + match) * 255d), 0d, 255d),
            (byte)Math.Clamp(Math.Round((blue + match) * 255d), 0d, 255d));
    }

    private static void ColorToHsv(
        Color color,
        out double hue,
        out double saturation,
        out double value)
    {
        var red = color.R / 255d;
        var green = color.G / 255d;
        var blue = color.B / 255d;
        var maximum = Math.Max(red, Math.Max(green, blue));
        var minimum = Math.Min(red, Math.Min(green, blue));
        var delta = maximum - minimum;

        if (delta < 0.000001d)
            hue = 0d;
        else if (maximum == red)
            hue = 60d * (((green - blue) / delta) % 6d);
        else if (maximum == green)
            hue = 60d * (((blue - red) / delta) + 2d);
        else
            hue = 60d * (((red - green) / delta) + 4d);

        if (hue < 0d)
            hue += 360d;

        saturation = maximum <= 0d ? 0d : delta / maximum;
        value = maximum;
    }

    private void TabOpacitySlider_ValueChanged(
        object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        if (TabOpacityValueText is null)
            return;

        TabOpacityValueText.Text = $"{TabOpacitySlider.Value:0}%";
        if (!_isApplyingSettings && IsLoaded)
        {
            ApplyTopNavigationAppearance();
            MarkAppearanceDirty();
        }
    }

    private void DrawerBackgroundOpacitySlider_ValueChanged(
        object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        if (DrawerBackgroundOpacityValueText is null)
            return;

        DrawerBackgroundOpacityValueText.Text = $"{DrawerBackgroundOpacitySlider.Value:0}%";
        if (!_isApplyingSettings && IsLoaded)
        {
            ApplyDrawerBackgroundAppearance();
            MarkAppearanceDirty();
        }
    }

    private void ApplyDrawerBackgroundAppearance()
    {
        if (DrawerPanel is null || DrawerBackgroundOpacitySlider is null)
            return;

        // The slider is transparency, while the settings model keeps the legacy opacity value.
        var opacityPercent = Math.Clamp(
            (int)Math.Round(100d - DrawerBackgroundOpacitySlider.Value),
            55,
            100);
        var alpha = (byte)Math.Round(opacityPercent * 255d / 100d);
        var background = new SolidColorBrush(Color.FromArgb(alpha, 24, 24, 24));
        DrawerPanel.Background = background;
        DrawerLiquidShape.Fill = background;
        AiChatPanel.Background = background;
    }


    private void MarkAppearanceDirty()
    {
        if (!IsLoaded || _isApplyingSettings || AppearanceStatusText is null)
            return;

        _appearanceHasUnsavedChanges = true;
        AppearanceStatusText.Text =
            "Есть несохранённые изменения. Нажми «Сохранить изменения».";
    }

    private void DiscardUnsavedAppearanceDraft()
    {
        FlushAccentPickerRefresh();
        if (!_appearanceHasUnsavedChanges)
            return;

        _wallpaperPreviewTimer?.Stop();
        Interlocked.Increment(ref _wallpaperPreviewVersion);
        _wallpaperPreviewPending = false;
        _wallpaperPreviewFullQualityPending = false;

        _isApplyingSettings = true;
        try
        {
            _draftWallpaperPath = _settings.WallpaperPath;
            _draftButtonSoundPreset = _settings.ButtonSoundPreset;
            ButtonSoundPresetComboBox.SelectedValue = _draftButtonSoundPreset;
            _buttonSoundService?.SetPressPreset(_draftButtonSoundPreset);

            BackgroundDimSlider.Value = Math.Clamp(_settings.BackgroundDimPercent, 10, 90);
            WallpaperDepthSlider.Value = Math.Clamp(_settings.WallpaperDepthPercent, 0, 100);
            WallpaperClaritySlider.Value = Math.Clamp(_settings.WallpaperClarityPercent, 0, 100);
            WallpaperContrastSlider.Value = Math.Clamp(_settings.WallpaperContrastPercent, 50, 160);
            WallpaperWarmthSlider.Value = Math.Clamp(_settings.WallpaperWarmthPercent, -50, 50);
            WallpaperVignetteSlider.Value = Math.Clamp(_settings.WallpaperVignettePercent, 0, 100);
            WallpaperSaturationSlider.Value = Math.Clamp(_settings.WallpaperSaturationPercent, 0, 160);
            WallpaperZoomSlider.Value = Math.Clamp(_settings.WallpaperZoomPercent, 100, 180);
            WallpaperOffsetXSlider.Value = Math.Clamp(_settings.WallpaperOffsetXPercent, -100, 100);
            WallpaperOffsetYSlider.Value = Math.Clamp(_settings.WallpaperOffsetYPercent, -100, 100);
            TabOpacitySlider.Value = Math.Clamp(100 - _settings.TabOpacityPercent, 0, 80);
            DrawerBackgroundOpacitySlider.Value =
                Math.Clamp(100 - _settings.DrawerBackgroundOpacityPercent, 0, 45);

            WallpaperPathText.Text = string.IsNullOrWhiteSpace(_settings.WallpaperPath)
                ? "Стандартный фон Vector"
                : Path.GetFileName(_settings.WallpaperPath);

            WallpaperShade.Opacity = BackgroundDimSlider.Value / 100d;
            UpdateWallpaperEffectLabels();
            UpdateWallpaperCropLabels();
            UpdateDimLabel();
            LoadAccentGradientSettings();
            ApplyTopNavigationAppearance();
            ApplyDrawerBackgroundAppearance();
            ApplyWallpaperCropTransform();
            AppearanceStatusText.Text = "Черновик отменён. Нажми «Сохранить изменения», чтобы записать новые настройки.";
            _appearanceHasUnsavedChanges = false;
        }
        finally
        {
            _isApplyingSettings = false;
        }

        // The preview is discarded too, so leaving the drawer cannot look like an autosave.
        _ = ApplyWallpaperAsync(_settings.WallpaperPath);
    }

    private void MarkProfileSettingsDirty()
    {
        if (!IsLoaded || _isApplyingSettings || GameSettingsStatusText is null)
            return;

        GameSettingsStatusText.Text =
            "Есть несохранённые изменения. Нажми «Сохранить профиль».";
    }

    private void ProfileSettings_ValueChanged(object sender, RoutedEventArgs e)
    {
        MarkProfileSettingsDirty();
    }

    private void ShowSavedNotification()
    {
        if (SaveNotificationBorder is null ||
            SaveNotificationTransform is null ||
            !_isDrawerOpen ||
            _isDrawerAnimating ||
            DrawerOverlay.Visibility != Visibility.Visible)
        {
            return;
        }

        _saveNotificationTimer ??= new DispatcherTimer();
        _saveNotificationTimer.Tick -= SaveNotificationTimer_Tick;
        _saveNotificationTimer.Tick += SaveNotificationTimer_Tick;
        _saveNotificationTimer.Stop();

        SaveNotificationBorder.BeginAnimation(UIElement.OpacityProperty, null);
        SaveNotificationTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SaveNotificationBorder.Visibility = Visibility.Visible;
        SaveNotificationBorder.Opacity = 0d;
        SaveNotificationTransform.Y = 0d;

        // The toast is a sibling of DrawerMotionHost on DrawerCanvas, so it does not
        // inherit the drawer's scale/translation morph. Anchor it to the final panel bounds.
        PositionSaveNotification();

        var entrance = new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(180d))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        entrance.Completed += (_, _) =>
        {
            if (SaveNotificationBorder.Visibility != Visibility.Visible)
                return;

            SaveNotificationBorder.Opacity = 1d;
            _saveNotificationTimer.Interval = TimeSpan.FromSeconds(2);
            _saveNotificationTimer.Stop();
            _saveNotificationTimer.Start();
        };

        SaveNotificationBorder.BeginAnimation(UIElement.OpacityProperty, entrance);
        SaveNotificationTransform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(12d, 0d, TimeSpan.FromMilliseconds(170d))
            {
                // The base value is already zero, so the transform cannot snap back after the animation.
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void PositionSaveNotification()
    {
        // Measure and anchor the toast against the panel's rendered bounds, not
        // the launcher window or the drawer's pre-animation layout slot.
        DrawerCanvas.UpdateLayout();
        DrawerPanel.UpdateLayout();
        SaveNotificationBorder.Measure(
            new Size(DrawerCanvas.ActualWidth, DrawerCanvas.ActualHeight));

        var panelTopCenter = DrawerPanel.TranslatePoint(
            new Point(DrawerPanel.ActualWidth / 2d, 0d),
            DrawerCanvas);

        var toastWidth = SaveNotificationBorder.DesiredSize.Width;
        var toastHeight = SaveNotificationBorder.DesiredSize.Height;
        var left = panelTopCenter.X - toastWidth / 2d;
        var top = panelTopCenter.Y + 16d;

        left = Math.Clamp(left, 8d, Math.Max(8d, DrawerCanvas.ActualWidth - toastWidth - 8d));
        top = Math.Clamp(top, 8d, Math.Max(8d, DrawerCanvas.ActualHeight - toastHeight - 8d));

        Canvas.SetLeft(SaveNotificationBorder, left);
        Canvas.SetTop(SaveNotificationBorder, top);
    }

    private void SaveNotificationTimer_Tick(object? sender, EventArgs e)
    {
        if (_saveNotificationTimer is null)
            return;

        _saveNotificationTimer.Stop();
        SaveNotificationBorder.BeginAnimation(UIElement.OpacityProperty, null);
        SaveNotificationTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SaveNotificationTransform.Y = 0d;

        // A real linear opacity animation, not an instant visibility switch.
        var fadeOut = new DoubleAnimation(1d, 0d, TimeSpan.FromMilliseconds(75d))
        {
            // Hold the final zero-opacity frame until the Completed handler collapses the toast.
            FillBehavior = FillBehavior.HoldEnd
        };
        fadeOut.Completed += (_, _) =>
        {
            SaveNotificationBorder.BeginAnimation(UIElement.OpacityProperty, null);
            SaveNotificationTransform.BeginAnimation(TranslateTransform.YProperty, null);
            SaveNotificationBorder.Opacity = 0d;
            SaveNotificationTransform.Y = 0d;
            SaveNotificationBorder.Visibility = Visibility.Collapsed;
        };
        SaveNotificationBorder.BeginAnimation(UIElement.OpacityProperty, fadeOut);

        SaveNotificationTransform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(0d, -12d, TimeSpan.FromMilliseconds(75d))
            {
                FillBehavior = FillBehavior.Stop
            });
    }

    private static void SetPanelOffset(FrameworkElement panel, double y)
    {
        GetPanelTransform(panel).Y = y;
    }

    private static TranslateTransform GetPanelTransform(FrameworkElement panel)
    {
        if (panel.RenderTransform is TranslateTransform transform)
            return transform;

        transform = new TranslateTransform();
        panel.RenderTransform = transform;
        return transform;
    }

    private static TimeSpan GetDrawerOpenDuration(double baseMilliseconds) =>
        TimeSpan.FromMilliseconds(baseMilliseconds / DrawerOpenSpeedFactor);

    private static TimeSpan GetDrawerCloseDuration(double baseMilliseconds) =>
        TimeSpan.FromMilliseconds(baseMilliseconds / DrawerCloseSpeedFactor);

    private static void AnimatePanelIn(FrameworkElement panel, TimeSpan beginTime = default)
    {
        panel.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(1d, GetDrawerOpenDuration(380d))
            {
                BeginTime = beginTime,
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            });

        GetPanelTransform(panel).BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(0d, GetDrawerOpenDuration(460d))
            {
                BeginTime = beginTime,
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void CloseDrawer_Click(object sender, RoutedEventArgs e)
    {
        CloseDrawer();
    }

    private void DrawerBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, DrawerBackdrop))
            CloseDrawer();
    }

    private static readonly Point[] LiquidTabControlPoints =
    [
        new Point(0.5, 0),
        new Point(0.64, 0),
        new Point(0.78, 0),
        new Point(0.84, 0),
        new Point(0.928, 0),
        new Point(1, 0.22),
        new Point(1, 0.5),
        new Point(1, 0.78),
        new Point(0.928, 1),
        new Point(0.84, 1),
        new Point(0.72, 1),
        new Point(0.61, 1),
        new Point(0.5, 1),
        new Point(0.39, 1),
        new Point(0.28, 1),
        new Point(0.16, 1),
        new Point(0.072, 1),
        new Point(0, 0.78),
        new Point(0, 0.5),
        new Point(0, 0.22),
        new Point(0.072, 0),
        new Point(0.16, 0),
        new Point(0.28, 0),
        new Point(0.39, 0),
        new Point(0.5, 0)
    ];

    private static readonly Point[] LiquidDropControlPoints =
    [
        new Point(0.5, 0.025),
        new Point(0.68, 0.01),
        new Point(0.84, 0.09),
        new Point(0.92, 0.24),
        new Point(0.98, 0.38),
        new Point(0.995, 0.48),
        new Point(0.98, 0.60),
        new Point(0.94, 0.74),
        new Point(0.86, 0.86),
        new Point(0.72, 0.94),
        new Point(0.62, 0.975),
        new Point(0.55, 0.985),
        new Point(0.5, 0.985),
        new Point(0.45, 0.985),
        new Point(0.38, 0.975),
        new Point(0.28, 0.94),
        new Point(0.14, 0.86),
        new Point(0.06, 0.74),
        new Point(0.02, 0.60),
        new Point(0.005, 0.48),
        new Point(0.02, 0.38),
        new Point(0.08, 0.24),
        new Point(0.16, 0.09),
        new Point(0.32, 0.01),
        new Point(0.5, 0.025)
    ];

    private static readonly Point[] LiquidPanelControlPoints =
    [
        new Point(0.5, 0),
        new Point(0.64, 0),
        new Point(0.79, 0),
        new Point(0.93, 0),
        new Point(0.968, 0),
        new Point(1, 0.032),
        new Point(1, 0.07),
        new Point(1, 0.34),
        new Point(1, 0.66),
        new Point(1, 0.93),
        new Point(1, 0.968),
        new Point(0.968, 1),
        new Point(0.93, 1),
        new Point(0.72, 1),
        new Point(0.28, 1),
        new Point(0.07, 1),
        new Point(0.032, 1),
        new Point(0, 0.968),
        new Point(0, 0.93),
        new Point(0, 0.66),
        new Point(0, 0.34),
        new Point(0, 0.07),
        new Point(0, 0.032),
        new Point(0.032, 0),
        new Point(0.5, 0)
    ];

    private void HideDrawerSourceButton()
    {
        if (_drawerSourcePresenter is not null)
        {
            _drawerSourcePresenter.BeginAnimation(UIElement.OpacityProperty, null);
            _drawerSourcePresenter.Opacity = 0d;
        }

        if (_drawerSourceButton is not null)
        {
            _drawerSourceButton.BeginAnimation(UIElement.OpacityProperty, null);
            _drawerSourceButton.Opacity = 0d;
        }
    }

    private void RestoreDrawerSourceButton(bool fadeIn = false)
    {
        var presenter = _drawerSourcePresenter;
        var button = _drawerSourceButton;
        var presenterOpacity = _drawerSourcePresenterOpacity;
        var buttonOpacity = _drawerSourceButtonOpacity;

        _drawerSourcePresenter = null;
        _drawerSourceButton = null;

        var fadeDuration = TimeSpan.FromMilliseconds(145d);
        if (presenter is not null)
        {
            presenter.BeginAnimation(UIElement.OpacityProperty, null);
            presenter.Opacity = presenterOpacity;
            if (fadeIn && presenterOpacity > 0d)
            {
                presenter.BeginAnimation(
                    UIElement.OpacityProperty,
                    new DoubleAnimation(0d, presenterOpacity, fadeDuration)
                    {
                        FillBehavior = FillBehavior.Stop,
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
            }
        }

        if (button is not null)
        {
            button.BeginAnimation(UIElement.OpacityProperty, null);
            button.Opacity = buttonOpacity;
            if (fadeIn && buttonOpacity > 0d)
            {
                button.BeginAnimation(
                    UIElement.OpacityProperty,
                    new DoubleAnimation(0d, buttonOpacity, fadeDuration)
                    {
                        FillBehavior = FillBehavior.Stop,
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
            }
        }
    }

    private void InitializeDrawerLiquidGeometry()
    {
        _drawerLiquidFigure.StartPoint = LiquidTabControlPoints[0];
        _drawerLiquidFigure.IsClosed = true;
        _drawerLiquidFigure.IsFilled = true;

        for (var segmentIndex = 0; segmentIndex < _drawerLiquidSegments.Length; segmentIndex++)
        {
            var pointIndex = 1 + segmentIndex * 3;
            var segment = new BezierSegment(
                LiquidTabControlPoints[pointIndex],
                LiquidTabControlPoints[pointIndex + 1],
                LiquidTabControlPoints[pointIndex + 2],
                true);
            _drawerLiquidSegments[segmentIndex] = segment;
            _drawerLiquidFigure.Segments.Add(segment);
        }

        _drawerLiquidGeometry.Figures.Add(_drawerLiquidFigure);
        DrawerLiquidShape.Data = _drawerLiquidGeometry;
    }

    private void UpdateDrawerLiquidGeometry(double progress)
    {
        progress = Math.Clamp(progress, 0, 1);

        Point[] fromPoints;
        Point[] toPoints;
        double phaseProgress;

        if (progress < DrawerDropMorphPhase)
        {
            fromPoints = LiquidTabControlPoints;
            toPoints = LiquidDropControlPoints;
            phaseProgress = progress / DrawerDropMorphPhase;
        }
        else
        {
            fromPoints = LiquidDropControlPoints;
            toPoints = LiquidPanelControlPoints;
            phaseProgress = (progress - DrawerDropMorphPhase) / (1d - DrawerDropMorphPhase);
        }

        phaseProgress = Math.Clamp(phaseProgress, 0, 1);
        phaseProgress = SmootherStep(phaseProgress);

        static Point Mix(Point from, Point to, double amount) =>
            new(
                from.X + (to.X - from.X) * amount,
                from.Y + (to.Y - from.Y) * amount);

        _drawerLiquidFigure.StartPoint = Mix(fromPoints[0], toPoints[0], phaseProgress);

        for (var segmentIndex = 0; segmentIndex < _drawerLiquidSegments.Length; segmentIndex++)
        {
            var pointIndex = 1 + segmentIndex * 3;
            var segment = _drawerLiquidSegments[segmentIndex];
            segment.Point1 = Mix(fromPoints[pointIndex], toPoints[pointIndex], phaseProgress);
            segment.Point2 = Mix(fromPoints[pointIndex + 1], toPoints[pointIndex + 1], phaseProgress);
            segment.Point3 = Mix(fromPoints[pointIndex + 2], toPoints[pointIndex + 2], phaseProgress);
        }
    }

    private void UpdateDrawerLiquidBounds(double width, double height, Point center)
    {
        DrawerLiquidScale.ScaleX = Math.Max(1, width) / DrawerLiquidShape.Width;
        DrawerLiquidScale.ScaleY = Math.Max(1, height) / DrawerLiquidShape.Height;
        DrawerLiquidTranslate.X = center.X - width / 2d;
        DrawerLiquidTranslate.Y = center.Y - height / 2d;
    }

    private void StartDrawerLiquidAnimation(
        bool closing,
        Point fromCenter,
        Point toCenter,
        Size fromSize,
        Size toSize,
        double fromRotation,
        double toRotation,
        TimeSpan duration)
    {
        if (_drawerMorphRenderingSubscribed)
            CompositionTarget.Rendering -= DrawerLiquidMorph_Rendering;

        _drawerMorphClosing = closing;
        _drawerMorphStartTime = TimeSpan.Zero;
        _drawerMorphDuration = duration;
        _drawerMorphFromCenter = fromCenter;
        _drawerMorphToCenter = toCenter;
        _drawerMorphFromSize = fromSize;
        _drawerMorphToSize = toSize;
        _drawerMorphFromRotation = fromRotation;
        _drawerMorphToRotation = toRotation;

        CompositionTarget.Rendering += DrawerLiquidMorph_Rendering;
        _drawerMorphRenderingSubscribed = true;
    }

    private void DrawerLiquidMorph_Rendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args)
            return;

        if (_drawerMorphStartTime == TimeSpan.Zero)
            _drawerMorphStartTime = args.RenderingTime;

        var elapsed = args.RenderingTime - _drawerMorphStartTime;
        var progress = Math.Clamp(
            elapsed.TotalMilliseconds / Math.Max(1, _drawerMorphDuration.TotalMilliseconds),
            0d,
            1d);

        // Move the tab toward the centre while its silhouette changes on the same timeline.
        var eased = SmootherStep(progress);
        var shapeProgress = _drawerMorphClosing ? 1d - eased : eased;
        var center = new Point(
            Lerp(_drawerMorphFromCenter.X, _drawerMorphToCenter.X, eased),
            Lerp(_drawerMorphFromCenter.Y, _drawerMorphToCenter.Y, eased));

        // The first 26% rounds the tab into a soft drop; the rest expands it into the rounded menu.
        var sourceSize = _drawerMorphClosing ? _drawerMorphToSize : _drawerMorphFromSize;
        var panelSize = _drawerMorphClosing ? _drawerMorphFromSize : _drawerMorphToSize;
        var sizeProgress = shapeProgress;
        double width;
        double height;

        if (sizeProgress <= DrawerDropMorphPhase)
        {
            var phase = sizeProgress / DrawerDropMorphPhase;
            phase = SmootherStep(phase);
            width = Lerp(sourceSize.Width, _drawerLiquidDropSize.Width, phase);
            height = Lerp(sourceSize.Height, _drawerLiquidDropSize.Height, phase);
        }
        else
        {
            var phase = (sizeProgress - DrawerDropMorphPhase) / (1d - DrawerDropMorphPhase);
            phase = SmootherStep(phase);
            width = Lerp(_drawerLiquidDropSize.Width, panelSize.Width, phase);
            height = Lerp(_drawerLiquidDropSize.Height, panelSize.Height, phase);
        }

        var swell = Math.Sin(Math.PI * sizeProgress) * Math.Exp(-1.35d * sizeProgress);
        width *= 1d + 0.025d * swell;
        height *= 1d + 0.05d * swell;

        UpdateDrawerLiquidBounds(width, height, center);
        UpdateDrawerLiquidGeometry(shapeProgress);
        DrawerLiquidRotate.Angle = 0;

        // Crossfade the liquid shell and real panel on this same frame timeline.
        // The panel appears only during the last quarter of the morph, avoiding an end snap.
        if (_drawerMorphClosing)
        {
            var blend = SmootherStep(progress / 0.22d);
            DrawerMotionHost.Opacity = 1d - blend;
            DrawerPanelContent.Opacity = 1d - blend;
            DrawerLiquidShape.Opacity = blend;
            DrawerMotionHost.IsHitTestVisible = false;
        }
        else
        {
            var blend = SmootherStep((progress - 0.76d) / 0.24d);
            DrawerMotionHost.Opacity = blend;
            DrawerPanelContent.Opacity = blend;
            DrawerLiquidShape.Opacity = 1d - blend;
            DrawerMotionHost.IsHitTestVisible = progress >= 0.96d;
        }

        if (progress < 1d)
            return;

        CompositionTarget.Rendering -= DrawerLiquidMorph_Rendering;
        _drawerMorphRenderingSubscribed = false;

        DrawerLiquidShape.BeginAnimation(UIElement.OpacityProperty, null);
        DrawerLiquidShape.Opacity = 0;
        var finalCenter = _drawerMorphClosing ? _drawerSourceCenter : _drawerTargetCenter;
        var finalSize = _drawerMorphClosing ? _drawerSourceSize : _drawerTargetSize;
        UpdateDrawerLiquidBounds(finalSize.Width, finalSize.Height, finalCenter);
        UpdateDrawerLiquidGeometry(_drawerMorphClosing ? 0 : 1);
        DrawerLiquidRotate.Angle = 0;

        if (_drawerMorphClosing)
        {
            DrawerOverlay.Visibility = Visibility.Collapsed;
            DrawerBackdrop.IsHitTestVisible = false;
            SetCursorGlowEnabled(true);
            DrawerMotionHost.IsHitTestVisible = false;
            DrawerMotionHost.BeginAnimation(UIElement.OpacityProperty, null);
            DrawerPanelContent.BeginAnimation(OpacityProperty, null);
            DrawerMotionHost.Opacity = 0;
            DrawerPanelContent.Opacity = 0;
            RestoreDrawerSourceButton(fadeIn: true);
            _activeDrawerPanel = null;
        }
        else
        {
            DrawerMotionHost.BeginAnimation(UIElement.OpacityProperty, null);
            DrawerPanelContent.BeginAnimation(OpacityProperty, null);
            DrawerMotionHost.Opacity = 1;
            DrawerPanelContent.Opacity = 1;
            DrawerMotionHost.IsHitTestVisible = true;

            // OpenDrawer prepares the selected ScrollViewer at Opacity=0.
            // Unlike page switching, the initial morph had no content fade-in,
            // leaving every first-open drawer page permanently invisible.
            if (_activeDrawerPanel is not null)
            {
                _activeDrawerPanel.BeginAnimation(OpacityProperty, null);
                _activeDrawerPanel.Opacity = 0;
                SetPanelOffset(_activeDrawerPanel, 14);
                if (_activeDrawerPanel is ScrollViewer scrollViewer)
                    scrollViewer.ScrollToTop();
                AnimatePanelIn(_activeDrawerPanel);
            }
        }

        _isDrawerAnimating = false;
    }

    private static double Lerp(double from, double to, double progress) =>
        from + (to - from) * progress;

    private static double SmootherStep(double value)
    {
        value = Math.Clamp(value, 0d, 1d);
        return value * value * value * (value * (value * 6d - 15d) + 10d);
    }

    private void CloseDrawer()
    {
        if (!_isDrawerOpen || _isDrawerAnimating)
            return;

        if (string.Equals(_activeDrawerPage, "Look", StringComparison.Ordinal))
            DiscardUnsavedAppearanceDraft();

        _isDrawerOpen = false;
        _isDrawerAnimating = true;
        _saveNotificationTimer?.Stop();
        SaveNotificationBorder.BeginAnimation(UIElement.OpacityProperty, null);
        SaveNotificationTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SaveNotificationBorder.Visibility = Visibility.Collapsed;
        SaveNotificationBorder.Opacity = 0d;
        SaveNotificationTransform.Y = 0d;
        DrawerBackdrop.IsHitTestVisible = false;
        DrawerMotionHost.IsHitTestVisible = false;

        var collapseDuration = GetDrawerCloseDuration(560d);
        var collapseEase = new QuinticEase { EasingMode = EasingMode.EaseIn };

        DrawerPanelContent.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(DrawerPanelContent.Opacity, 0d, GetDrawerCloseDuration(210d))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });

        if (_activeDrawerPanel is not null)
        {
            _activeDrawerPanel.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(_activeDrawerPanel.Opacity, 0d, GetDrawerCloseDuration(180d))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                });
        }

        DrawerMotionHost.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(1d, 0.12d, GetDrawerCloseDuration(440d))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });

        DrawerBackdrop.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(DrawerBackdrop.Opacity, 0d, GetDrawerCloseDuration(480d))
            {
                EasingFunction = collapseEase
            });

        _mainScreenBlur.BeginAnimation(
            BlurEffect.RadiusProperty,
            new DoubleAnimation(_mainScreenBlur.Radius, 0d, GetDrawerCloseDuration(510d))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });

        var collapseX = new DoubleAnimation(
            1d, _drawerSourceScaleX, collapseDuration)
        {
            EasingFunction = collapseEase
        };
        var collapseY = new DoubleAnimation(
            1d, _drawerSourceScaleY, collapseDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        collapseY.Completed += DrawerCloseAnimation_Completed;

        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleXProperty, collapseX);
        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleYProperty, collapseY);
        _drawerHostTranslation.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(0d, _drawerSourceCenter.X - _drawerTargetCenter.X, collapseDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });
        _drawerHostTranslation.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(0d, _drawerSourceCenter.Y - _drawerTargetCenter.Y, collapseDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });

        SetTopNavigationState(string.Empty);
        // Resetting navigation opacity can reveal the source tab; hide it again in the same frame.
        HideDrawerSourceButton();
    }

    private void DrawerCloseAnimation_Completed(object? sender, EventArgs e)
    {
        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _drawerHostScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _drawerHostTranslation.BeginAnimation(TranslateTransform.XProperty, null);
        _drawerHostTranslation.BeginAnimation(TranslateTransform.YProperty, null);
        _drawerHostScale.ScaleX = 1d;
        _drawerHostScale.ScaleY = 1d;
        _drawerHostTranslation.X = 0d;
        _drawerHostTranslation.Y = 0d;
        DrawerMotionHost.BeginAnimation(UIElement.OpacityProperty, null);
        DrawerPanelContent.BeginAnimation(OpacityProperty, null);
        DrawerBackdrop.BeginAnimation(OpacityProperty, null);
        _mainScreenBlur.BeginAnimation(BlurEffect.RadiusProperty, null);

        DrawerMotionHost.Opacity = 0d;
        DrawerPanelContent.Opacity = 0d;
        DrawerBackdrop.Opacity = 0d;
        DrawerOverlay.Visibility = Visibility.Collapsed;
        DrawerBackdrop.IsHitTestVisible = false;
        DrawerMotionHost.IsHitTestVisible = false;

        _mainScreenBlur.Radius = 0d;

        if (_activeDrawerPanel is not null)
        {
            _activeDrawerPanel.BeginAnimation(OpacityProperty, null);
            _activeDrawerPanel.Opacity = 1d;
            GetPanelTransform(_activeDrawerPanel).BeginAnimation(
                TranslateTransform.YProperty, null);
            GetPanelTransform(_activeDrawerPanel).Y = 0d;
        }

        RestoreDrawerSourceButton(fadeIn: true);
        _activeDrawerPanel = null;
        SetCursorGlowEnabled(true);
        _isDrawerAnimating = false;
    }

    private void GameVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingVersionSelection ||
            !ReferenceEquals(sender, MainVersionCombo) ||
            MainVersionCombo.SelectedItem is not MinecraftVersion version)
        {
            return;
        }

        _draftSelectedVersionId = version.Id;
        PlayButton.ToolTip = $"Minecraft {version.Id}";
        UpdateMainSummary();
        MarkProfileSettingsDirty();
    }


    private void Loader_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings ||
            !ReferenceEquals(sender, MainLoaderCombo))
        {
            return;
        }

        _draftSelectedLoader = GetSelectedMainLoader();
        UpdateMainSummary();
        MarkProfileSettingsDirty();
    }

    private string GetSelectedMainLoader()
    {
        return (MainLoaderCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? _draftSelectedLoader;
    }

    private void SelectMainLoader(string? loader)
    {
        var selected = MainLoaderCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item =>
                string.Equals(item.Tag?.ToString(), loader, StringComparison.OrdinalIgnoreCase));

        MainLoaderCombo.SelectedItem = selected ??
            MainLoaderCombo.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }


    private void OpenMinecraftFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folderPath = _profileService.InstancesRoot;
            Directory.CreateDirectory(folderPath);
            var explorer = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = true
            };
            explorer.ArgumentList.Add(folderPath);
            Process.Start(explorer);
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось открыть корневую папку игровых профилей Minecraft.", ex);
            SetStatus("Не удалось открыть папку Minecraft: " + ex.Message);
        }
    }

    private void RamSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RamValueText is not null)
            UpdateRamLabel();

        MarkProfileSettingsDirty();
    }

    private void UpdateRamLabel()
    {
        if (RamValueText is null)
            return;

        var mb = Math.Clamp((int)Math.Round(RamSlider.Value / 512d) * 512, 1024, 16384);
        RamValueText.Text = $"{mb / 1024d:0.#} ГБ";
    }

    private void ResolutionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ResolutionValueText is not null)
            UpdateResolutionLabel();

        MarkProfileSettingsDirty();
    }

    private void UpdateResolutionLabel()
    {
        if (ResolutionValueText is null)
            return;

        var index = Math.Clamp((int)Math.Round(ResolutionSlider.Value), 0, ResolutionPresets.Length - 1);
        var preset = ResolutionPresets[index];
        ResolutionValueText.Text = $"{preset.Width} × {preset.Height}";
    }

    private void SelectResolution(int width, int height)
    {
        var index = Array.FindIndex(
            ResolutionPresets,
            item => item.Width == width && item.Height == height);

        ResolutionSlider.Value = index >= 0 ? index : 1;
        UpdateResolutionLabel();
    }

    private void BackgroundDimSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DimValueText is null)
            return;

        UpdateDimLabel();
        WallpaperShade.Opacity = BackgroundDimSlider.Value / 100d;
        MarkAppearanceDirty();
    }

    private void UpdateDimLabel()
    {
        if (DimValueText is not null)
            DimValueText.Text = $"{BackgroundDimSlider.Value:0}%";
    }

    private async Task<bool> SaveProfileSettingsAsync()
    {
        var presetIndex = Math.Clamp(
            (int)Math.Round(ResolutionSlider.Value),
            0,
            ResolutionPresets.Length - 1);
        var resolution = ResolutionPresets[presetIndex];
        var updatedSettings = CloneSettings(_settings);

        updatedSettings.MaximumRamMb = Math.Clamp(
            (int)Math.Round(RamSlider.Value / 512d) * 512,
            1024,
            16384);
        updatedSettings.GameWidth = resolution.Width;
        updatedSettings.GameHeight = resolution.Height;
        updatedSettings.IsFullscreen = FullscreenCheckBox.IsChecked == true;
        updatedSettings.SelectedVersionId =
            (MainVersionCombo.SelectedItem as MinecraftVersion)?.Id ?? _draftSelectedVersionId;
        updatedSettings.SelectedLoader = GetSelectedMainLoader();
        updatedSettings.SelectedModpackId = _draftSelectedModpackId;
        updatedSettings.PlayerNickname = _draftPlayerNickname;

        try
        {
            await _settingsService.SaveProfileSettingsAsync(updatedSettings);

            // Commit only this section after its explicit save button succeeds.
            _settings.MaximumRamMb = updatedSettings.MaximumRamMb;
            _settings.GameWidth = updatedSettings.GameWidth;
            _settings.GameHeight = updatedSettings.GameHeight;
            _settings.IsFullscreen = updatedSettings.IsFullscreen;
            _settings.SelectedVersionId = updatedSettings.SelectedVersionId;
            _settings.SelectedLoader = updatedSettings.SelectedLoader;
            _settings.SelectedModpackId = updatedSettings.SelectedModpackId;
            _settings.PlayerNickname = updatedSettings.PlayerNickname;

            _draftSelectedVersionId = _settings.SelectedVersionId;
            _draftSelectedLoader = _settings.SelectedLoader;
            _draftSelectedModpackId = _settings.SelectedModpackId;
            _draftPlayerNickname = _settings.PlayerNickname;

            UpdateMainSummary();
            UpdateQuickModpackSelectionDisplay();
            GameSettingsStatusText.Text = "Профиль сохранён на этом компьютере.";
            QuickNicknameBox.ToolTip = $"Ник «{_settings.PlayerNickname}» сохранён.";
            ShowSavedNotification();
            return true;
        }
        catch (Exception ex)
        {
            GameSettingsStatusText.Text = "Не удалось сохранить: " + ex.Message;
            return false;
        }
    }

    private async void SaveGameSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!await SaveProfileSettingsAsync())
            return;

        GameSettingsStatusText.Text = "Профиль сохранён на этом компьютере.";
        SetStatus($"Сохранено: Minecraft {_settings.SelectedVersionId}, {_settings.MaximumRamMb / 1024d:0.#} ГБ.");
    }

    private async void CreateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_isInstallingProfile || _isLaunchingGame)
            return;

        if (MainVersionCombo.SelectedItem is not MinecraftVersion version)
        {
            GameSettingsStatusText.Text = "Сначала выбери версию Minecraft на главном экране.";
            return;
        }

        var loader = GetSelectedMainLoader();
        var maximumRamMb = Math.Clamp(
            (int)Math.Round(RamSlider.Value / 512d) * 512,
            1024,
            16384);

        _isInstallingProfile = true;
        ProfileInstallProgressBar.Value = 0;
        ProfileInstallProgressBar.IsIndeterminate = true;
        GameSettingsStatusText.Text = $"Устанавливаю {loader} для Minecraft {version.Id}...";

        try
        {
            var profile = await _profileService.GetOrCreateProfileAsync(
                version,
                loader,
                loaderVersion: string.Empty,
                maximumRamMb: maximumRamMb,
                localModpackId: _settings.SelectedModpackId);

            var progress = new Progress<GameInstallProgress>(update =>
            {
                GameSettingsStatusText.Text = update.Message;
                ProfileInstallProgressBar.IsIndeterminate = !update.Percentage.HasValue;
                if (update.Percentage.HasValue)
                    ProfileInstallProgressBar.Value = update.Percentage.Value;
            });

            var installedId = await _gameService.InstallProfileAsync(profile, progress);
            profile.InstalledVersionId = installedId;
            profile.IsInstalled = true;
            profile.MaximumRamMb = maximumRamMb;
            await _profileService.SaveAsync(profile);

            ProfileInstallProgressBar.IsIndeterminate = false;
            ProfileInstallProgressBar.Value = 100;
            GameSettingsStatusText.Text = $"{profile.Name} установлен и готов к запуску.";
        }
        catch (Exception ex)
        {
            ProfileInstallProgressBar.IsIndeterminate = false;
            GameSettingsStatusText.Text = "Не удалось установить профиль: " + ex.Message;
        }
        finally
        {
            _isInstallingProfile = false;
        }
    }

    private string DrawingCanvasFilePath
    {
        get
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "VectorLauncher", "main-canvas.isf");
        }
    }

    private string DrawingFillFilePath =>
        Path.ChangeExtension(DrawingCanvasFilePath, ".png");

    private Color GetDrawingColorWithOpacity() =>
        Color.FromArgb(
            (byte)Math.Clamp((int)Math.Round(_drawingOpacityPercent * 2.55d), 0, 255),
            _drawingColor.R,
            _drawingColor.G,
            _drawingColor.B);

    private void InitializeDrawingMode()
    {
        DrawingCanvas.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = GetDrawingColorWithOpacity(),
            Width = DrawingWidthSlider.Value,
            Height = DrawingWidthSlider.Value,
            FitToCurve = true,
            IgnorePressure = true,
            StylusTip = StylusTip.Ellipse
        };
        DrawingCanvas.EraserShape = new EllipseStylusShape(
            EraserSizeSlider.Value,
            EraserSizeSlider.Value,
            0d);
        DrawingCanvas.EditingMode = InkCanvasEditingMode.None;
        DrawingCanvas.IsHitTestVisible = false;

        DrawingCanvas.StrokeCollected += DrawingCanvas_StrokeCollected;
        DrawingCanvas.StrokeErased += DrawingCanvas_StrokeErased;

        _drawingSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(280d)
        };
        _drawingSaveTimer.Tick += (_, _) =>
        {
            _drawingSaveTimer.Stop();
            SaveDrawingCanvas();
        };

        ColorToHsv(_drawingColor, out _drawingHue, out _drawingSaturation, out _drawingValue);
        UpdateDrawingToolValues();
        UpdateDrawingSpectrumVisuals();
        UpdateDrawingToolSelection();
        UpdateDrawingHistoryButtons();
    }

    private void LoadDrawingCanvas()
    {
        try
        {
            if (File.Exists(DrawingCanvasFilePath))
            {
                using var stream = new FileStream(
                    DrawingCanvasFilePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read);
                DrawingCanvas.Strokes = new StrokeCollection(stream);
            }

            if (File.Exists(DrawingFillFilePath))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                bitmap.UriSource = new Uri(DrawingFillFilePath, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                DrawingFillLayer.Source = bitmap;
            }
        }
        catch (Exception ex) when (
            ex is IOException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            StartupLog.Write("Не удалось восстановить сохранённый холст рисования.", ex);
        }
    }

    private void ScheduleDrawingCanvasSave()
    {
        if (_drawingSaveTimer is null || _isRestoringDrawingSnapshot)
            return;

        _drawingSaveTimer.Stop();
        _drawingSaveTimer.Start();
    }

    private static void SaveBitmapSourceAtomic(BitmapSource source, string path)
    {
        var temporaryPath = path + ".tmp";
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None))
            {
                encoder.Save(stream);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private void SaveDrawingCanvas()
    {
        try
        {
            var directory = Path.GetDirectoryName(DrawingCanvasFilePath)
                ?? throw new InvalidOperationException("Не удалось определить папку рисунка.");
            Directory.CreateDirectory(directory);

            if (DrawingCanvas.Strokes.Count == 0)
            {
                if (File.Exists(DrawingCanvasFilePath))
                    File.Delete(DrawingCanvasFilePath);
            }
            else
            {
                var temporaryPath = DrawingCanvasFilePath + ".tmp";
                try
                {
                    using (var stream = new FileStream(
                        temporaryPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None))
                    {
                        DrawingCanvas.Strokes.Save(stream);
                        stream.Flush(flushToDisk: true);
                    }

                    File.Move(temporaryPath, DrawingCanvasFilePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
            }

            if (DrawingFillLayer.Source is BitmapSource fillSource)
            {
                SaveBitmapSourceAtomic(fillSource, DrawingFillFilePath);
            }
            else if (File.Exists(DrawingFillFilePath))
            {
                File.Delete(DrawingFillFilePath);
            }
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            StartupLog.Write("Не удалось сохранить отдельный файл холста рисования.", ex);
        }
    }

    private DrawingSnapshot CaptureDrawingSnapshot()
    {
        byte[] strokeBytes;
        using (var strokeStream = new MemoryStream())
        {
            if (DrawingCanvas.Strokes.Count > 0)
                DrawingCanvas.Strokes.Save(strokeStream);
            strokeBytes = strokeStream.ToArray();
        }

        byte[] fillBytes = [];
        if (DrawingFillLayer.Source is BitmapSource fillSource)
        {
            using var fillStream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(fillSource));
            encoder.Save(fillStream);
            fillBytes = fillStream.ToArray();
        }

        return new DrawingSnapshot(strokeBytes, fillBytes);
    }

    private static bool AreDrawingSnapshotsEqual(DrawingSnapshot first, DrawingSnapshot second) =>
        first.StrokesIsf.AsSpan().SequenceEqual(second.StrokesIsf) &&
        first.FillPng.AsSpan().SequenceEqual(second.FillPng);

    private void PushDrawingUndoSnapshot(DrawingSnapshot snapshot)
    {
        _drawingUndoStack.Add(snapshot);
        if (_drawingUndoStack.Count > 50)
            _drawingUndoStack.RemoveAt(0);

        _drawingRedoStack.Clear();
        UpdateDrawingHistoryButtons();
    }

    private void RestoreDrawingSnapshot(DrawingSnapshot snapshot)
    {
        _isRestoringDrawingSnapshot = true;
        try
        {
            if (snapshot.StrokesIsf.Length == 0)
            {
                DrawingCanvas.Strokes = new StrokeCollection();
            }
            else
            {
                using var strokeStream = new MemoryStream(snapshot.StrokesIsf, writable: false);
                DrawingCanvas.Strokes = new StrokeCollection(strokeStream);
            }

            if (snapshot.FillPng.Length == 0)
            {
                DrawingFillLayer.Source = null;
            }
            else
            {
                using var fillStream = new MemoryStream(snapshot.FillPng, writable: false);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = fillStream;
                bitmap.EndInit();
                bitmap.Freeze();
                DrawingFillLayer.Source = bitmap;
            }
        }
        finally
        {
            _isRestoringDrawingSnapshot = false;
        }

        ScheduleDrawingCanvasSave();
        UpdateDrawingHistoryButtons();
    }

    private void CommitPendingDrawingAction()
    {
        var before = _pendingDrawingSnapshot;
        _pendingDrawingSnapshot = null;

        if (before is null || !_drawingPendingChanged)
        {
            _drawingPendingChanged = false;
            return;
        }

        _drawingPendingChanged = false;
        var after = CaptureDrawingSnapshot();
        if (!AreDrawingSnapshotsEqual(before, after))
        {
            PushDrawingUndoSnapshot(before);
            ScheduleDrawingCanvasSave();
        }
    }

    private void DrawingCanvas_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_drawingModeEnabled)
            return;

        if (_drawingFillMode)
        {
            e.Handled = true;
            FillDrawingArea(e.GetPosition(DrawingCanvas));
            return;
        }

        CommitPendingDrawingAction();
        _pendingDrawingSnapshot = CaptureDrawingSnapshot();
        _drawingPendingChanged = false;
    }

    private void DrawingCanvas_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawingModeEnabled || _drawingFillMode)
            return;

        _ = Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(CommitPendingDrawingAction));
    }

    private void DrawingCanvas_StrokeCollected(object? sender, InkCanvasStrokeCollectedEventArgs e)
    {
        if (_isRestoringDrawingSnapshot)
            return;

        _drawingPendingChanged = true;
        _ = Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(CommitPendingDrawingAction));
    }

    private void DrawingCanvas_StrokeErased(object? sender, RoutedEventArgs e)
    {
        if (_isRestoringDrawingSnapshot)
            return;

        _drawingPendingChanged = true;
    }

    private void UndoDrawing_Click(object sender, RoutedEventArgs e) =>
        UndoDrawingAction();

    private void RedoDrawing_Click(object sender, RoutedEventArgs e) =>
        RedoDrawingAction();

    private void UndoDrawingAction()
    {
        CommitPendingDrawingAction();
        if (_drawingUndoStack.Count == 0)
            return;

        var current = CaptureDrawingSnapshot();
        var previous = _drawingUndoStack[^1];
        _drawingUndoStack.RemoveAt(_drawingUndoStack.Count - 1);
        _drawingRedoStack.Add(current);
        RestoreDrawingSnapshot(previous);
    }

    private void RedoDrawingAction()
    {
        CommitPendingDrawingAction();
        if (_drawingRedoStack.Count == 0)
            return;

        var current = CaptureDrawingSnapshot();
        var next = _drawingRedoStack[^1];
        _drawingRedoStack.RemoveAt(_drawingRedoStack.Count - 1);
        _drawingUndoStack.Add(current);
        if (_drawingUndoStack.Count > 50)
            _drawingUndoStack.RemoveAt(0);
        RestoreDrawingSnapshot(next);
    }

    private void UpdateDrawingHistoryButtons()
    {
        if (UndoDrawingButton is null || RedoDrawingButton is null)
            return;

        UndoDrawingButton.IsEnabled = _drawingUndoStack.Count > 0;
        RedoDrawingButton.IsEnabled = _drawingRedoStack.Count > 0;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((!_drawingModeEnabled && !_drawingDockOpen) ||
            (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            return;

        if (Keyboard.FocusedElement is TextBoxBase)
            return;

        if (e.Key == Key.Z)
        {
            UndoDrawingAction();
            e.Handled = true;
        }
        else if (e.Key == Key.Y)
        {
            RedoDrawingAction();
            e.Handled = true;
        }
    }

    private void FillDrawingArea(Point point)
    {
        var width = (int)Math.Ceiling(DrawingCanvas.ActualWidth);
        var height = (int)Math.Ceiling(DrawingCanvas.ActualHeight);
        if (width <= 0 || height <= 0)
            return;

        var pixelCount = checked(width * height);
        if (pixelCount > 8_000_000)
            return;

        var before = CaptureDrawingSnapshot();
        var strokeVisual = new DrawingVisual();
        using (var context = strokeVisual.RenderOpen())
        {
            foreach (var stroke in DrawingCanvas.Strokes)
                stroke.Draw(context);
        }

        var strokeMask = new RenderTargetBitmap(
            width, height, 96d, 96d, PixelFormats.Pbgra32);
        strokeMask.Render(strokeVisual);
        var barrierPixels = new byte[pixelCount * 4];
        strokeMask.CopyPixels(barrierPixels, width * 4, 0);

        byte[] fillPixels;
        if (DrawingFillLayer.Source is ImageSource existingFill)
        {
            var fillVisual = new DrawingVisual();
            using (var context = fillVisual.RenderOpen())
                context.DrawImage(existingFill, new Rect(0d, 0d, width, height));

            var existingBitmap = new RenderTargetBitmap(
                width, height, 96d, 96d, PixelFormats.Pbgra32);
            existingBitmap.Render(fillVisual);
            fillPixels = new byte[pixelCount * 4];
            existingBitmap.CopyPixels(fillPixels, width * 4, 0);
        }
        else
        {
            fillPixels = new byte[pixelCount * 4];
        }

        var startX = Math.Clamp((int)Math.Round(point.X), 0, width - 1);
        var startY = Math.Clamp((int)Math.Round(point.Y), 0, height - 1);
        var start = startY * width + startX;
        if (barrierPixels[start * 4 + 3] > 12)
        {
            var found = false;
            for (var radius = 1; radius <= 6 && !found; radius++)
            {
                for (var dy = -radius; dy <= radius && !found; dy++)
                {
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        var x = startX + dx;
                        var y = startY + dy;
                        if (x < 0 || x >= width || y < 0 || y >= height)
                            continue;

                        var candidate = y * width + x;
                        if (barrierPixels[candidate * 4 + 3] <= 12)
                        {
                            start = candidate;
                            found = true;
                            break;
                        }
                    }
                }
            }

            if (!found)
                return;
        }

        var visited = new bool[pixelCount];
        var queue = new int[pixelCount];
        var head = 0;
        var tail = 0;
        queue[tail++] = start;
        visited[start] = true;

        var sourceColor = GetDrawingColorWithOpacity();
        var sourceAlpha = sourceColor.A;
        if (sourceAlpha == 0)
            return;

        var sourceB = sourceColor.B * sourceAlpha / 255;
        var sourceG = sourceColor.G * sourceAlpha / 255;
        var sourceR = sourceColor.R * sourceAlpha / 255;

        while (head < tail)
        {
            var index = queue[head++];
            var pixel = index * 4;
            var destinationAlpha = fillPixels[pixel + 3];
            var inverseAlpha = 255 - sourceAlpha;

            fillPixels[pixel] = (byte)Math.Min(255, sourceB + fillPixels[pixel] * inverseAlpha / 255);
            fillPixels[pixel + 1] = (byte)Math.Min(255, sourceG + fillPixels[pixel + 1] * inverseAlpha / 255);
            fillPixels[pixel + 2] = (byte)Math.Min(255, sourceR + fillPixels[pixel + 2] * inverseAlpha / 255);
            fillPixels[pixel + 3] = (byte)Math.Min(255, sourceAlpha + destinationAlpha * inverseAlpha / 255);

            var x = index % width;
            var y = index / width;

            TryEnqueueFillPixel(index - 1, x > 0, pixelCount, barrierPixels, visited, queue, ref tail);
            TryEnqueueFillPixel(index + 1, x < width - 1, pixelCount, barrierPixels, visited, queue, ref tail);
            TryEnqueueFillPixel(index - width, y > 0, pixelCount, barrierPixels, visited, queue, ref tail);
            TryEnqueueFillPixel(index + width, y < height - 1, pixelCount, barrierPixels, visited, queue, ref tail);
        }

        var bitmap = BitmapSource.Create(
            width, height, 96d, 96d, PixelFormats.Pbgra32, null, fillPixels, width * 4);
        bitmap.Freeze();
        DrawingFillLayer.Source = bitmap;

        var after = CaptureDrawingSnapshot();
        if (!AreDrawingSnapshotsEqual(before, after))
        {
            PushDrawingUndoSnapshot(before);
            ScheduleDrawingCanvasSave();
        }
    }

    private static void TryEnqueueFillPixel(
        int candidate,
        bool isInside,
        int pixelCount,
        byte[] barrierPixels,
        bool[] visited,
        int[] queue,
        ref int tail)
    {
        if (!isInside || candidate < 0 || candidate >= pixelCount || visited[candidate])
            return;

        if (barrierPixels[candidate * 4 + 3] > 12)
            return;

        visited[candidate] = true;
        queue[tail++] = candidate;
    }

    private void UpdateDrawingToolValues()
    {
        if (!IsLoaded || DrawingWidthValueText is null)
            return;

        _drawingOpacityPercent = (int)Math.Round(DrawingOpacitySlider.Value);
        DrawingOpacityValueText.Text = $"{_drawingOpacityPercent}%";

        var width = Math.Clamp(DrawingWidthSlider.Value, 1d, 28d);
        DrawingWidthValueText.Text = $"{width:0.#} px";
        DrawingCanvas.DefaultDrawingAttributes.Width = width;
        DrawingCanvas.DefaultDrawingAttributes.Height = width;
        DrawingCanvas.DefaultDrawingAttributes.Color = GetDrawingColorWithOpacity();
        DrawingColorPreview.Background = new SolidColorBrush(GetDrawingColorWithOpacity());

        var softness = Math.Clamp(DrawingSoftnessSlider.Value, 0d, 100d);
        DrawingSoftnessValueText.Text = $"{softness:0}%";
        _drawingGlowEffect.Color = _drawingColor;
        _drawingGlowEffect.BlurRadius = softness <= 0d ? 0d : 2d + softness * 0.15d;
        _drawingGlowEffect.Opacity = softness / 100d * 0.48d;

        var eraserSize = Math.Clamp(EraserSizeSlider.Value, 8d, 80d);
        EraserSizeValueText.Text = $"{eraserSize:0} px";
        DrawingCanvas.EraserShape = new EllipseStylusShape(eraserSize, eraserSize, 0d);
        UpdateDrawingCursorPreview();
    }

    private void UpdateDrawingCursorPreview()
    {
        if (!_drawingModeEnabled || !DrawingCanvas.IsMouseOver || _drawingFillMode)
        {
            DrawingCursorPreview.Visibility = Visibility.Collapsed;
            DrawingCanvas.Cursor = _drawingModeEnabled && _drawingFillMode
                ? Cursors.Hand
                : Cursors.Arrow;
            return;
        }

        DrawingCanvas.Cursor = Cursors.None;
        var diameter = _drawingEraserMode
            ? Math.Clamp(EraserSizeSlider.Value, 8d, 80d)
            : Math.Clamp(DrawingWidthSlider.Value, 1d, 28d);

        // A minimum visual diameter keeps a fine brush cursor visible on bright wallpapers.
        var visualDiameter = _drawingEraserMode
            ? diameter
            : Math.Max(12d, diameter + 5d);

        DrawingCursorPreview.Width = visualDiameter;
        DrawingCursorPreview.Height = visualDiameter;
        DrawingCursorPreview.StrokeThickness = _drawingEraserMode ? 1.8d : 1.5d;
        DrawingCursorPreview.Fill = new SolidColorBrush(
            Color.FromArgb(_drawingEraserMode ? (byte)145 : (byte)120, 0, 0, 0));
        DrawingCursorPreview.StrokeDashArray = _drawingEraserMode
            ? new DoubleCollection { 2.2d, 1.4d }
            : null;

        var position = Mouse.GetPosition(DrawingCursorLayer);
        Canvas.SetLeft(DrawingCursorPreview, position.X - visualDiameter / 2d);
        Canvas.SetTop(DrawingCursorPreview, position.Y - visualDiameter / 2d);
        DrawingCursorPreview.Visibility = Visibility.Visible;
    }

    private void ApplyDrawingColor(Color color)
    {
        _drawingColor = Color.FromRgb(color.R, color.G, color.B);
        ColorToHsv(_drawingColor, out _drawingHue, out _drawingSaturation, out _drawingValue);
        UpdateDrawingToolValues();
        UpdateDrawingSpectrumVisuals();
    }

    private void DrawingSpectrum_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDrawingSpectrumDragging = true;
        DrawingSpectrumSurface.CaptureMouse();
        UpdateDrawingSpectrumFromPoint(e.GetPosition(DrawingSpectrumSurface));
        e.Handled = true;
    }

    private void DrawingSpectrum_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isDrawingSpectrumDragging && e.LeftButton == MouseButtonState.Pressed)
            UpdateDrawingSpectrumFromPoint(e.GetPosition(DrawingSpectrumSurface));
    }

    private void DrawingSpectrum_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isDrawingSpectrumDragging = false;
        DrawingSpectrumSurface.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void DrawingHue_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDrawingHueDragging = true;
        DrawingHueSurface.CaptureMouse();
        UpdateDrawingHueFromPoint(e.GetPosition(DrawingHueSurface));
        e.Handled = true;
    }

    private void DrawingHue_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isDrawingHueDragging && e.LeftButton == MouseButtonState.Pressed)
            UpdateDrawingHueFromPoint(e.GetPosition(DrawingHueSurface));
    }

    private void DrawingHue_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isDrawingHueDragging = false;
        DrawingHueSurface.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void DrawingSpectrumSurface_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateDrawingSpectrumVisuals();

    private void UpdateDrawingSpectrumFromPoint(Point point)
    {
        var width = Math.Max(1d, DrawingSpectrumSurface.ActualWidth);
        var height = Math.Max(1d, DrawingSpectrumSurface.ActualHeight);
        _drawingSaturation = Math.Clamp(point.X / width, 0d, 1d);
        _drawingValue = 1d - Math.Clamp(point.Y / height, 0d, 1d);
        ApplyDrawingHsvColor();
    }

    private void UpdateDrawingHueFromPoint(Point point)
    {
        var width = Math.Max(1d, DrawingHueSurface.ActualWidth);
        _drawingHue = Math.Clamp(point.X / width, 0d, 1d) * 360d;
        if (_drawingSaturation < 0.05d)
            _drawingSaturation = 1d;
        ApplyDrawingHsvColor();
    }

    private void ApplyDrawingHsvColor()
    {
        _drawingColor = HsvToColor(_drawingHue, _drawingSaturation, _drawingValue);
        UpdateDrawingToolValues();
        UpdateDrawingSpectrumVisuals();
    }

    private void UpdateDrawingSpectrumVisuals()
    {
        if (DrawingSpectrumBase is null ||
            DrawingSpectrumSurface is null ||
            DrawingHueSurface is null)
        {
            return;
        }

        DrawingSpectrumBase.Fill = new SolidColorBrush(HsvToColor(_drawingHue, 1d, 1d));

        if (DrawingSpectrumSelectorTransform is not null &&
            DrawingSpectrumSelector is not null)
        {
            DrawingSpectrumSelectorTransform.X =
                _drawingSaturation * DrawingSpectrumSurface.ActualWidth
                - DrawingSpectrumSelector.ActualWidth / 2d;
            DrawingSpectrumSelectorTransform.Y =
                (1d - _drawingValue) * DrawingSpectrumSurface.ActualHeight
                - DrawingSpectrumSelector.ActualHeight / 2d;
        }

        if (DrawingHueMarkerTransform is not null &&
            DrawingHueMarker is not null)
        {
            DrawingHueMarkerTransform.X =
                _drawingHue / 360d * DrawingHueSurface.ActualWidth
                - DrawingHueMarker.ActualWidth / 2d;
        }

        DrawingColorPreview.Background = new SolidColorBrush(
            GetDrawingColorWithOpacity());
    }

    private void DrawingWidthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDrawingToolValues();

    private void DrawingOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDrawingToolValues();

    private void DrawingSoftnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDrawingToolValues();

    private void EraserSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateDrawingToolValues();

    private void SetDrawingMode(bool enabled, bool restoreCursorGlow = true)
    {
        _drawingModeEnabled = enabled;
        DrawingCanvas.IsHitTestVisible = enabled;
        DrawingCanvas.Cursor = enabled ? Cursors.None : Cursors.Arrow;
        DrawingCursorPreview.Visibility = Visibility.Collapsed;
        UpdateDrawingEditingMode();

        if (DrawingModeToggle.IsChecked != enabled)
            DrawingModeToggle.IsChecked = enabled;
        AnimateDrawingModeToggle(enabled);

        if (enabled)
        {
            SetCursorGlowEnabled(false);
        }
        else if (restoreCursorGlow && !_isDrawerOpen && !_isShuttingDown)
        {
            SetCursorGlowEnabled(true);
        }
    }

    private void DrawingModeToggle_Loaded(object sender, RoutedEventArgs e)
    {
        AnimateDrawingModeToggle(DrawingModeToggle.IsChecked == true, immediate: true);
    }

    private void AnimateDrawingModeToggle(bool enabled, bool immediate = false)
    {
        DrawingModeToggle.ApplyTemplate();
        var transform = DrawingModeToggle.Template.FindName(
            "SwitchThumbTransform", DrawingModeToggle) as TranslateTransform;
        var track = DrawingModeToggle.Template.FindName(
            "SwitchTrack", DrawingModeToggle) as Border;
        var thumb = DrawingModeToggle.Template.FindName(
            "SwitchThumb", DrawingModeToggle) as Ellipse;
        if (transform is null || track is null || thumb is null)
            return;

        var targetX = enabled ? 22d : 0d;
        var startX = transform.X;
        transform.BeginAnimation(TranslateTransform.XProperty, null);
        transform.X = startX;
        if (immediate)
        {
            transform.X = targetX;
        }
        else
        {
            var slide = new DoubleAnimation(
                startX,
                targetX,
                TimeSpan.FromMilliseconds(190d))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            slide.Completed += (_, _) => transform.X = targetX;
            transform.BeginAnimation(
                TranslateTransform.XProperty,
                slide,
                HandoffBehavior.SnapshotAndReplace);
        }

        AnimateToggleBrush(track, Border.BackgroundProperty,
            enabled ? Color.FromRgb(225, 235, 239) : Color.FromRgb(52, 52, 52), immediate);
        AnimateToggleBrush(track, Border.BorderBrushProperty,
            enabled ? Color.FromRgb(245, 250, 252) : Color.FromRgb(96, 96, 96), immediate);
        AnimateToggleBrush(thumb, System.Windows.Shapes.Shape.FillProperty,
            enabled ? Color.FromRgb(27, 44, 52) : Color.FromRgb(242, 242, 242), immediate);
    }

    private static void AnimateToggleBrush(
        DependencyObject target,
        DependencyProperty property,
        Color targetColor,
        bool immediate)
    {
        if (target.GetValue(property) is not SolidColorBrush current)
            return;

        var brush = current.IsFrozen ? current.CloneCurrentValue() : current;
        if (!ReferenceEquals(current, brush))
            target.SetValue(property, brush);

        var startColor = brush.Color;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        if (immediate)
        {
            brush.Color = targetColor;
            return;
        }

        var animation = new ColorAnimation(
            startColor,
            targetColor,
            TimeSpan.FromMilliseconds(170d))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) => brush.Color = targetColor;
        brush.BeginAnimation(
            SolidColorBrush.ColorProperty,
            animation,
            HandoffBehavior.SnapshotAndReplace);
    }

    private void UpdateDrawingEditingMode()
    {
        DrawingCanvas.EditingMode = !_drawingModeEnabled || _drawingFillMode
            ? InkCanvasEditingMode.None
            : _drawingEraserMode
                ? InkCanvasEditingMode.EraseByPoint
                : InkCanvasEditingMode.Ink;
    }

    private void UpdateDrawingToolSelection()
    {
        var inactiveBackground = new SolidColorBrush(Color.FromArgb(170, 30, 30, 30));
        var activeBackground = new SolidColorBrush(Color.FromArgb(245, 91, 91, 91));
        var inactiveBorder = new SolidColorBrush(Color.FromRgb(70, 70, 70));
        var activeBorder = new SolidColorBrush(Color.FromRgb(255, 255, 255));

        ApplyDrawingToolSelection(
            DrawingBrushModeButton,
            !_drawingEraserMode && !_drawingFillMode,
            activeBackground, inactiveBackground, activeBorder, inactiveBorder);
        ApplyDrawingToolSelection(
            DrawingEraserModeButton,
            _drawingEraserMode,
            activeBackground, inactiveBackground, activeBorder, inactiveBorder);
        ApplyDrawingToolSelection(
            DrawingFillModeButton,
            _drawingFillMode,
            activeBackground, inactiveBackground, activeBorder, inactiveBorder);

        UpdateDrawingCursorPreview();
    }

    private static void ApplyDrawingToolSelection(
        Button button,
        bool isSelected,
        Brush activeBackground,
        Brush inactiveBackground,
        Brush activeBorder,
        Brush inactiveBorder)
    {
        button.Background = isSelected ? activeBackground : inactiveBackground;
        button.BorderBrush = isSelected ? activeBorder : inactiveBorder;
        button.BorderThickness = new Thickness(isSelected ? 2d : 1d);
        button.Opacity = isSelected ? 1d : 0.72d;
    }

    private void DrawingModeToggle_Checked(object sender, RoutedEventArgs e)
        => SetDrawingMode(true);

    private void DrawingModeToggle_Unchecked(object sender, RoutedEventArgs e)
        => SetDrawingMode(false);

    private void DrawingBrushModeButton_Click(object sender, RoutedEventArgs e)
    {
        _drawingEraserMode = false;
        _drawingFillMode = false;
        UpdateDrawingEditingMode();
        UpdateDrawingToolSelection();
    }

    private void DrawingEraserModeButton_Click(object sender, RoutedEventArgs e)
    {
        _drawingEraserMode = true;
        _drawingFillMode = false;
        UpdateDrawingEditingMode();
        UpdateDrawingToolSelection();
    }

    private void DrawingFillModeButton_Click(object sender, RoutedEventArgs e)
    {
        _drawingEraserMode = false;
        _drawingFillMode = true;
        UpdateDrawingEditingMode();
        UpdateDrawingToolSelection();
    }

    private void ClearDrawingCanvas_Click(object sender, RoutedEventArgs e)
    {
        CommitPendingDrawingAction();
        var before = CaptureDrawingSnapshot();
        if (DrawingCanvas.Strokes.Count == 0 && DrawingFillLayer.Source is null)
            return;

        DrawingCanvas.Strokes.Clear();
        DrawingFillLayer.Source = null;
        PushDrawingUndoSnapshot(before);
        ScheduleDrawingCanvasSave();
    }

    private void ToggleDrawingDock_Click(object sender, RoutedEventArgs e)
    {
        if (_drawingDockOpen)
            CloseDrawingDock();
        else
            OpenDrawingDock();
    }

    private void OpenDrawingDock()
    {
        _drawingDockOpen = true;
        DrawingDockToggleButton.Visibility = Visibility.Collapsed;
        DrawingDockPanel.IsHitTestVisible = true;

        DrawingDockTransform.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(DrawingDockTransform.X, 0d, TimeSpan.FromMilliseconds(400d))
            {
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            });
        DrawingDockPanel.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(DrawingDockPanel.Opacity, 1d, TimeSpan.FromMilliseconds(340d))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void CloseDrawingDock()
    {
        if (!_drawingDockOpen)
            return;

        _drawingDockOpen = false;
        DrawingDockPanel.IsHitTestVisible = false;
        DrawingDockToggleButton.Visibility = Visibility.Visible;
        DrawingDockTransform.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(DrawingDockTransform.X, 300d, TimeSpan.FromMilliseconds(360d))
            {
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseIn }
            });
        DrawingDockPanel.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(DrawingDockPanel.Opacity, 0d, TimeSpan.FromMilliseconds(260d))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });
    }

    private void MainRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyWallpaperCropTransform();
    }

    private void ToggleWallpaperCropEditor_Click(object sender, RoutedEventArgs e)
    {
        if (WallpaperImage.Source is null || _wallpaperOriginalBitmap is null)
        {
            AppearanceStatusText.Text = "Сначала выбери фотографию для фона.";
            EditWallpaperButton.IsEnabled = false;
            return;
        }

        WallpaperCropPopup.PlacementTarget = EditWallpaperButton;
        WallpaperCropPopup.IsOpen = !WallpaperCropPopup.IsOpen;
        if (WallpaperCropPopup.IsOpen)
        {
            WallpaperZoomSlider.Focus();
            AppearanceStatusText.Text = "Редактор фотографии открыт. Изменения применяются сразу.";
        }
    }

    private void CloseWallpaperCropPopup_Click(object sender, RoutedEventArgs e)
    {
        WallpaperCropPopup.IsOpen = false;
    }

    private void WallpaperCrop_ValueChanged(
        object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _isApplyingSettings)
            return;

        UpdateWallpaperCropLabels();
        ApplyWallpaperCropTransform();
        MarkAppearanceDirty();
    }

    private void UpdateWallpaperCropLabels()
    {
        WallpaperZoomValueText.Text = $"{WallpaperZoomSlider.Value:0}%";
        WallpaperOffsetXValueText.Text = $"{WallpaperOffsetXSlider.Value:+0;-0;0}";
        WallpaperOffsetYValueText.Text = $"{WallpaperOffsetYSlider.Value:+0;-0;0}";
    }

    private void ApplyWallpaperCropTransform()
    {
        if (MainRoot.ActualWidth <= 0 || MainRoot.ActualHeight <= 0)
            return;

        var scale = Math.Clamp(WallpaperZoomSlider.Value / 100d, 1d, 1.8d);
        WallpaperCropScale.ScaleX = scale;
        WallpaperCropScale.ScaleY = scale;

        var maxOffsetX = MainRoot.ActualWidth * (scale - 1d) / 2d;
        var maxOffsetY = MainRoot.ActualHeight * (scale - 1d) / 2d;
        WallpaperCropTranslate.X = maxOffsetX * Math.Clamp(WallpaperOffsetXSlider.Value / 100d, -1d, 1d);
        WallpaperCropTranslate.Y = maxOffsetY * Math.Clamp(WallpaperOffsetYSlider.Value / 100d, -1d, 1d);
    }

    private async void BrowseWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выбери фон Vector",
            Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
            await SetWallpaperFromFileAsync(dialog.FileName);
    }

    private void Wallpaper_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0 &&
            IsSupportedWallpaper(files[0]))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private async void Wallpaper_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files ||
            files.Length == 0 ||
            !IsSupportedWallpaper(files[0]))
        {
            return;
        }

        await SetWallpaperFromFileAsync(files[0]);
    }

    private static bool IsSupportedWallpaper(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff";
    }

    private async Task SetWallpaperFromFileAsync(string sourcePath)
    {
        try
        {
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException("Изображение не найдено.", sourcePath);
            if (!IsSupportedWallpaper(sourcePath))
                throw new InvalidDataException("Выбери PNG, JPG, BMP, GIF или TIFF.");

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var wallpaperDirectory = Path.Combine(appData, "VectorLauncher", "Wallpapers");
            Directory.CreateDirectory(wallpaperDirectory);

            var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
            var destination = Path.Combine(
                wallpaperDirectory,
                $"wallpaper-{Guid.NewGuid():N}{extension}");

            await Task.Run(() => File.Copy(sourcePath, destination, overwrite: false));
            var loaded = await ApplyWallpaperAsync(destination);
            if (!loaded)
            {
                try { File.Delete(destination); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return;
            }

            _draftWallpaperPath = destination;
            WallpaperPathText.Text = Path.GetFileName(destination);
            AppearanceStatusText.Text = "Фон установлен. Кадрирование и цветокоррекция открываются по карандашу.";
            MarkAppearanceDirty();
            }
        catch (Exception ex)
        {
            AppearanceStatusText.Text = "Не удалось установить фон: " + ex.Message;
            StartupLog.Write("Не удалось установить фоновое изображение.", ex);
        }
    }

    private void ResetWallpaper_Click(object sender, RoutedEventArgs e)
    {
        WallpaperCropPopup.IsOpen = false;
        _wallpaperPreviewTimer?.Stop();
        Interlocked.Increment(ref _wallpaperPreviewVersion);
        _wallpaperOriginalBitmap = null;
        _wallpaperPreviewPending = false;
        _wallpaperPreviewFullQualityPending = false;
        WallpaperImage.BeginAnimation(OpacityProperty, null);
        WallpaperImage.Source = null;
        WallpaperImage.Opacity = 0;
        WallpaperThumbnail.Source = null;
        WallpaperThumbnail.Visibility = Visibility.Collapsed;
        WallpaperPlaceholderText.Visibility = Visibility.Visible;
        EditWallpaperButton.IsEnabled = false;
        WallpaperPathText.Text = "Стандартный фон Vector";
        _draftWallpaperPath = string.Empty;
        AppearanceStatusText.Text = "Возвращён стандартный фон.";
        MarkAppearanceDirty();
    }

    private void WallpaperEffect_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _isApplyingSettings || WallpaperSaturationValueText is null)
            return;

        UpdateWallpaperEffectLabels();
        Interlocked.Increment(ref _wallpaperPreviewVersion);
        _wallpaperPreviewPending = true;
        _wallpaperPreviewFullQualityPending = false;

        _wallpaperPreviewTimer ??= new DispatcherTimer();
        _wallpaperPreviewTimer.Interval = TimeSpan.FromMilliseconds(65);
        _wallpaperPreviewTimer.Tick -= WallpaperPreviewTimer_Tick;
        _wallpaperPreviewTimer.Tick += WallpaperPreviewTimer_Tick;
        _wallpaperPreviewTimer.Stop();

        if (!_wallpaperPreviewProcessing)
            _wallpaperPreviewTimer.Start();

        MarkAppearanceDirty();
    }

    private void WallpaperSlider_DragStarted(object sender, MouseButtonEventArgs e)
    {
        _wallpaperPreviewFullQualityPending = false;
    }

    private void WallpaperSlider_DragCompleted(object sender, RoutedEventArgs e)
    {
        RequestFullQualityWallpaperPreview();
    }

    private void WallpaperSlider_DragCompleted(object sender, KeyEventArgs e)
    {
        RequestFullQualityWallpaperPreview();
    }

    private void RequestFullQualityWallpaperPreview()
    {
        if (_wallpaperOriginalBitmap is null)
            return;

        _wallpaperPreviewPending = true;
        _wallpaperPreviewFullQualityPending = true;
        _wallpaperPreviewTimer ??= new DispatcherTimer();
        _wallpaperPreviewTimer.Interval = TimeSpan.FromMilliseconds(55);
        _wallpaperPreviewTimer.Tick -= WallpaperPreviewTimer_Tick;
        _wallpaperPreviewTimer.Tick += WallpaperPreviewTimer_Tick;
        _wallpaperPreviewTimer.Stop();

        if (!_wallpaperPreviewProcessing)
            _wallpaperPreviewTimer.Start();
    }

    private void UpdateWallpaperEffectLabels()
    {
        WallpaperDepthValueText.Text = $"{WallpaperDepthSlider.Value:0}%";
        WallpaperClarityValueText.Text = $"{WallpaperClaritySlider.Value:0}%";
        WallpaperContrastValueText.Text = $"{WallpaperContrastSlider.Value:0}%";
        WallpaperWarmthValueText.Text = $"{WallpaperWarmthSlider.Value:+0;-0;0}";
        WallpaperVignetteValueText.Text = $"{WallpaperVignetteSlider.Value:0}%";
        WallpaperSaturationValueText.Text = $"{WallpaperSaturationSlider.Value:0}%";
    }

    private void ResetWallpaperEffects_Click(object sender, RoutedEventArgs e)
    {
        _isApplyingSettings = true;
        WallpaperDepthSlider.Value = 24;
        WallpaperClaritySlider.Value = 28;
        WallpaperContrastSlider.Value = 100;
        WallpaperWarmthSlider.Value = 0;
        WallpaperVignetteSlider.Value = 30;
        WallpaperSaturationSlider.Value = 100;
        _isApplyingSettings = false;

        UpdateWallpaperEffectLabels();
        Interlocked.Increment(ref _wallpaperPreviewVersion);
        _wallpaperPreviewPending = true;
        _wallpaperPreviewFullQualityPending = true;

        MarkAppearanceDirty();

        if (_wallpaperOriginalBitmap is not null)
        {
            _wallpaperPreviewTimer ??= new DispatcherTimer();
            _wallpaperPreviewTimer.Interval = TimeSpan.FromMilliseconds(45);
            _wallpaperPreviewTimer.Tick -= WallpaperPreviewTimer_Tick;
            _wallpaperPreviewTimer.Tick += WallpaperPreviewTimer_Tick;
            _wallpaperPreviewTimer.Stop();

            if (!_wallpaperPreviewProcessing)
                _wallpaperPreviewTimer.Start();
        }
    }

    private async void WallpaperPreviewTimer_Tick(object? sender, EventArgs e)
    {
        _wallpaperPreviewTimer?.Stop();
        var fullQuality = _wallpaperPreviewFullQualityPending;
        _wallpaperPreviewFullQualityPending = false;
        await RenderWallpaperPreviewAsync(fullQuality);
    }

    private async Task<bool> ApplyWallpaperAsync(string? path)
    {
        _wallpaperPreviewTimer?.Stop();
        _wallpaperPreviewPending = false;
        _wallpaperPreviewFullQualityPending = false;
        var loadVersion = Interlocked.Increment(ref _wallpaperPreviewVersion);

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _wallpaperOriginalBitmap = null;
            WallpaperCropPopup.IsOpen = false;
            WallpaperImage.BeginAnimation(OpacityProperty, null);
            WallpaperImage.Source = null;
            WallpaperImage.Opacity = 0d;
            WallpaperThumbnail.Source = null;
            WallpaperThumbnail.Visibility = Visibility.Collapsed;
            WallpaperPlaceholderText.Visibility = Visibility.Visible;
            EditWallpaperButton.IsEnabled = false;
            return false;
        }

        try
        {
            var effects = new WallpaperEffects(
                WallpaperDepthSlider.Value,
                WallpaperClaritySlider.Value,
                WallpaperContrastSlider.Value,
                WallpaperWarmthSlider.Value,
                WallpaperVignetteSlider.Value,
                WallpaperSaturationSlider.Value);

            var decoded = await Task.Run(() =>
            {
                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);

                // BitmapImage with StreamSource can throw ArgumentNullException("key")
                // when it is initialized on a worker thread. Use the WIC decoder directly
                // so wallpaper decoding remains safe inside Task.Run.
                var decoder = BitmapDecoder.Create(
                    stream,
                    BitmapCreateOptions.IgnoreImageCache,
                    BitmapCacheOption.OnLoad);

                if (decoder.Frames.Count == 0)
                    throw new InvalidDataException("В файле нет доступных кадров изображения.");

                var frame = decoder.Frames[0];
                frame.Freeze();

                // Keep the same 1600 px processing limit previously provided by
                // BitmapImage.DecodePixelWidth to avoid retaining oversized wallpapers.
                var original = ResizeWallpaperForPreview(frame, 1600);
                var preview = ProcessWallpaper(original, effects);
                return (Original: original, Preview: preview);
            });

            if (loadVersion != Volatile.Read(ref _wallpaperPreviewVersion))
                return false;

            _wallpaperOriginalBitmap = decoded.Original;
            WallpaperImage.BeginAnimation(OpacityProperty, null);
            WallpaperImage.Source = decoded.Preview;
            WallpaperImage.Opacity = 1d;
            WallpaperThumbnail.Source = decoded.Preview;
            WallpaperThumbnail.Visibility = Visibility.Visible;
            WallpaperPlaceholderText.Visibility = Visibility.Collapsed;
            EditWallpaperButton.IsEnabled = true;
            ApplyWallpaperCropTransform();
            return true;
        }
        catch (Exception ex)
        {
            if (loadVersion == Volatile.Read(ref _wallpaperPreviewVersion))
            {
                StartupLog.Write($"Не удалось загрузить или декодировать фон: {path}", ex);
                if (AppearanceStatusText is not null)
                {
                    var extension = Path.GetExtension(path).ToUpperInvariant();
                    AppearanceStatusText.Text =
                        $"Не удалось прочитать изображение {extension}. Подробности: {ex.GetType().Name}: {ex.Message}";
                }
            }

            return false;
        }
    }

    private async Task RenderWallpaperPreviewAsync(bool fullQuality = false)
    {
        if (_wallpaperOriginalBitmap is null)
            return;

        if (_wallpaperPreviewProcessing)
        {
            _wallpaperPreviewPending = true;
            _wallpaperPreviewFullQualityPending |= fullQuality;
            return;
        }

        _wallpaperPreviewProcessing = true;
        _wallpaperPreviewPending = false;
        var version = Volatile.Read(ref _wallpaperPreviewVersion);
        var source = _wallpaperOriginalBitmap;
        var effects = new WallpaperEffects(
            WallpaperDepthSlider.Value,
            WallpaperClaritySlider.Value,
            WallpaperContrastSlider.Value,
            WallpaperWarmthSlider.Value,
            WallpaperVignetteSlider.Value,
            WallpaperSaturationSlider.Value);

        try
        {
            var preview = await Task.Run(() =>
            {
                var processingSource = fullQuality
                    ? source
                    : ResizeWallpaperForPreview(source, 720);
                return ProcessWallpaper(processingSource, effects);
            });

            if (version == Volatile.Read(ref _wallpaperPreviewVersion))
            {
                WallpaperImage.BeginAnimation(OpacityProperty, null);
                WallpaperImage.Source = preview;
                WallpaperImage.Opacity = 1;
                WallpaperThumbnail.Source = preview;
                WallpaperThumbnail.Visibility = Visibility.Visible;
                WallpaperPlaceholderText.Visibility = Visibility.Collapsed;
                EditWallpaperButton.IsEnabled = true;
            }
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось обработать эффекты фонового изображения.", ex);
            if (AppearanceStatusText is not null)
                AppearanceStatusText.Text = "Не удалось обработать изображение: " + ex.Message;
        }
        finally
        {
            _wallpaperPreviewProcessing = false;
            if (_wallpaperPreviewPending && _wallpaperPreviewTimer is not null)
                _wallpaperPreviewTimer.Start();
        }
    }

    private static BitmapSource ResizeWallpaperForPreview(BitmapSource source, int maximumWidth)
    {
        if (source.PixelWidth <= maximumWidth)
            return source;

        var scale = maximumWidth / (double)source.PixelWidth;
        var resized = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        resized.Freeze();
        return resized;
    }

    private static BitmapSource ProcessWallpaper(BitmapSource source, WallpaperEffects effects)
    {
        BitmapSource input = source;
        if (input.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap(input, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            input = converted;
        }

        var width = input.PixelWidth;
        var height = input.PixelHeight;
        var stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        input.CopyPixels(pixels, stride, 0);

        var contrast = effects.Contrast / 100d;
        var clarity = effects.Clarity / 100d;
        var saturation = effects.Saturation / 100d;
        var warmth = effects.Warmth / 50d * 0.10d;
        var depth = effects.Depth / 100d * 0.16d;
        var vignette = effects.Vignette / 100d * 0.72d;

        // A small radial lookup table replaces expensive Exp/Pow calls for every pixel.
        const int lutSize = 1201;
        var spatialFactors = new double[lutSize];
        for (var index = 0; index < lutSize; index++)
        {
            var radius = index / 1000d;
            var lightFalloff = 1d + depth * Math.Exp(-radius * 3.2d);
            var edgeShade = 1d - vignette * Math.Pow(radius, 1.15d);
            spatialFactors[index] = lightFalloff * edgeShade;
        }

        var centerX = (width - 1) / 2d;
        var centerY = (height - 1) / 2d;
        var inverseX = width > 1 ? 1d / centerX : 0;
        var inverseY = height > 1 ? 1d / centerY : 0;
        var contrastFactor = contrast;

        for (var y = 0; y < height; y++)
        {
            var ny = (y - centerY) * inverseY;
            for (var x = 0; x < width; x++)
            {
                var index = y * stride + x * 4;
                var nx = (x - centerX) * inverseX;
                var radius = Math.Clamp((nx * nx + ny * ny) * 0.5d, 0d, 1.2d);
                var lookupIndex = Math.Clamp((int)(radius * 1000d), 0, lutSize - 1);
                var factor = spatialFactors[lookupIndex];

                var blue = pixels[index] / 255d;
                var green = pixels[index + 1] / 255d;
                var red = pixels[index + 2] / 255d;
                var luminance = 0.2126d * red + 0.7152d * green + 0.0722d * blue;

                if (clarity > 0.001d)
                {
                    var neighborLuminance = 0d;
                    var neighborCount = 0;
                    if (x > 0)
                    {
                        var n = index - 4;
                        neighborLuminance += 0.2126d * pixels[n + 2] / 255d +
                                             0.7152d * pixels[n + 1] / 255d +
                                             0.0722d * pixels[n] / 255d;
                        neighborCount++;
                    }
                    if (x + 1 < width)
                    {
                        var n = index + 4;
                        neighborLuminance += 0.2126d * pixels[n + 2] / 255d +
                                             0.7152d * pixels[n + 1] / 255d +
                                             0.0722d * pixels[n] / 255d;
                        neighborCount++;
                    }
                    if (y > 0)
                    {
                        var n = index - stride;
                        neighborLuminance += 0.2126d * pixels[n + 2] / 255d +
                                             0.7152d * pixels[n + 1] / 255d +
                                             0.0722d * pixels[n] / 255d;
                        neighborCount++;
                    }
                    if (y + 1 < height)
                    {
                        var n = index + stride;
                        neighborLuminance += 0.2126d * pixels[n + 2] / 255d +
                                             0.7152d * pixels[n + 1] / 255d +
                                             0.0722d * pixels[n] / 255d;
                        neighborCount++;
                    }

                    if (neighborCount > 0)
                    {
                        var detail = (luminance - neighborLuminance / neighborCount) * clarity * 0.45d;
                        red += detail;
                        green += detail;
                        blue += detail;
                    }
                }

                red = luminance + (red - luminance) * saturation;
                green = luminance + (green - luminance) * saturation;
                blue = luminance + (blue - luminance) * saturation;

                red = ((red - 0.5d) * contrastFactor + 0.5d + warmth) * factor;
                green = ((green - 0.5d) * contrastFactor + 0.5d + warmth * 0.10d) * factor;
                blue = ((blue - 0.5d) * contrastFactor + 0.5d - warmth) * factor;

                pixels[index] = (byte)Math.Clamp((int)(blue * 255d), 0, 255);
                pixels[index + 1] = (byte)Math.Clamp((int)(green * 255d), 0, 255);
                pixels[index + 2] = (byte)Math.Clamp((int)(red * 255d), 0, 255);
            }
        }

        var result = BitmapSource.Create(
            width, height, input.DpiX, input.DpiY,
            PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    private readonly record struct WallpaperEffects(
        double Depth,
        double Clarity,
        double Contrast,
        double Warmth,
        double Vignette,
        double Saturation);

    private void ButtonSoundPresetComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (!IsLoaded ||
            _isApplyingSettings ||
            ButtonSoundPresetComboBox.SelectedValue is not string preset)
        {
            return;
        }

        _draftButtonSoundPreset = preset;
        _buttonSoundService?.SetPressPreset(preset);
        MarkAppearanceDirty();
    }

    private void ButtonSoundPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_buttonSoundService is null)
        {
            ButtonSoundPreviewStatusText.Text = "Звук интерфейса сейчас недоступен.";
            return;
        }

        // The routed ButtonBase.Click handler plays this preview once, like every other button.
        var presetName = (ButtonSoundPresetComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
            ?? "выбранный звук";
        ButtonSoundPreviewStatusText.Text = $"Проверен звук: {presetName}.";
    }

    private async void SaveAppearance_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            button.IsEnabled = false;

        AppearanceStatusText.Text = "Сохраняю изменения…";
        try
        {
            if (await SaveAppearanceAsync())
                ShowSavedNotification();
        }
        finally
        {
            if (sender is Button saveButton)
                saveButton.IsEnabled = true;
        }
    }

    private async Task<bool> SaveAppearanceAsync()
    {
        try
        {
            var updatedSettings = CloneSettings(_settings);

            updatedSettings.WallpaperPath = WallpaperImage.Source is null
                ? string.Empty
                : _draftWallpaperPath;
            updatedSettings.ThemePreset = _draftThemePreset;
            updatedSettings.BackgroundDimPercent = (int)Math.Round(BackgroundDimSlider.Value);
            updatedSettings.WallpaperDepthPercent = (int)Math.Round(WallpaperDepthSlider.Value);
            updatedSettings.WallpaperClarityPercent = (int)Math.Round(WallpaperClaritySlider.Value);
            updatedSettings.WallpaperContrastPercent = (int)Math.Round(WallpaperContrastSlider.Value);
            updatedSettings.WallpaperWarmthPercent = (int)Math.Round(WallpaperWarmthSlider.Value);
            updatedSettings.WallpaperVignettePercent = (int)Math.Round(WallpaperVignetteSlider.Value);
            updatedSettings.WallpaperSaturationPercent = (int)Math.Round(WallpaperSaturationSlider.Value);
            updatedSettings.WallpaperZoomPercent = (int)Math.Round(WallpaperZoomSlider.Value);
            updatedSettings.WallpaperOffsetXPercent = (int)Math.Round(WallpaperOffsetXSlider.Value);
            updatedSettings.WallpaperOffsetYPercent = (int)Math.Round(WallpaperOffsetYSlider.Value);
            updatedSettings.TabOpacityPercent = (int)Math.Round(100d - TabOpacitySlider.Value);
            updatedSettings.DrawerBackgroundOpacityPercent =
                (int)Math.Round(100d - DrawerBackgroundOpacitySlider.Value);
            updatedSettings.AccentGradientStops =
                string.Join(";", _draftAccentGradientStops.Select(color => color.ToString()));
            updatedSettings.ButtonSoundPreset = _draftButtonSoundPreset;

            await _settingsService.SaveAppearanceSettingsAsync(updatedSettings);
            CopyAppearanceSettings(updatedSettings, _settings);
            _appearanceHasUnsavedChanges = false;
            AppearanceStatusText.Text = "Оформление сохранено.";
            return true;
        }
        catch (Exception ex)
        {
            AppearanceStatusText.Text = "Не удалось сохранить: " + ex.Message;
            StartupLog.Write("Не удалось сохранить настройки персонализации.", ex);
            return false;
        }
    }

    private static LauncherSettings CloneSettings(LauncherSettings settings) =>
        JsonSerializer.Deserialize<LauncherSettings>(JsonSerializer.Serialize(settings))
        ?? new LauncherSettings();

    private static void CopyAppearanceSettings(
        LauncherSettings source,
        LauncherSettings target)
    {
        target.WallpaperPath = source.WallpaperPath;
        target.ThemePreset = source.ThemePreset;
        target.AccentGradientStops = source.AccentGradientStops;
        target.BackgroundDimPercent = source.BackgroundDimPercent;
        target.WallpaperDepthPercent = source.WallpaperDepthPercent;
        target.WallpaperClarityPercent = source.WallpaperClarityPercent;
        target.WallpaperContrastPercent = source.WallpaperContrastPercent;
        target.WallpaperWarmthPercent = source.WallpaperWarmthPercent;
        target.WallpaperVignettePercent = source.WallpaperVignettePercent;
        target.WallpaperSaturationPercent = source.WallpaperSaturationPercent;
        target.WallpaperZoomPercent = source.WallpaperZoomPercent;
        target.WallpaperOffsetXPercent = source.WallpaperOffsetXPercent;
        target.WallpaperOffsetYPercent = source.WallpaperOffsetYPercent;
        target.TabOpacityPercent = source.TabOpacityPercent;
        target.DrawerBackgroundOpacityPercent = source.DrawerBackgroundOpacityPercent;
        target.AccentGradientStops = source.AccentGradientStops;
        target.ButtonSoundPreset = source.ButtonSoundPreset;
    }

    private bool _isSyncingQuickModpackSelection;
    private bool _isSyncingInstanceDefaults;
    private string _suggestedInstanceName = string.Empty;

    private void UpdateQuickModpackSelectionDisplay()
    {
        var selected = _launcherProfiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, _settings.SelectedProfileId, StringComparison.Ordinal));

        _isSyncingQuickModpackSelection = true;
        try
        {
            QuickModpackList.SelectedItem = selected;
            QuickModpackButton.ToolTip = selected is null
                ? "Открыть игровые профили"
                : $"Активный профиль: {selected.Name} · {selected.GameVersion} · {selected.Loader}";
            QuickModpackEmptyText.Visibility = _launcherProfiles.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        finally
        {
            _isSyncingQuickModpackSelection = false;
        }
    }

    private void ToggleQuickModpackPicker_Click(object sender, RoutedEventArgs e)
    {
        if (QuickModpackPickerPanel.Visibility == Visibility.Visible && !_quickModpackPickerClosing)
        {
            CloseQuickModpackPicker();
            return;
        }

        UpdateQuickModpackSelectionDisplay();
        OpenQuickModpackPicker();
    }

    private void OpenQuickModpackPicker()
    {
        _quickModpackPickerClosing = false;
        QuickModpackPickerPanel.BeginAnimation(UIElement.OpacityProperty, null);
        QuickModpackPickerTransform.BeginAnimation(TranslateTransform.YProperty, null);
        QuickModpackPickerPanel.Visibility = Visibility.Visible;
        QuickModpackPickerPanel.IsHitTestVisible = true;
        QuickModpackPickerPanel.Opacity = 0d;
        QuickModpackPickerTransform.Y = 12d;

        var fadeIn = new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(340d))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        fadeIn.Completed += (_, _) =>
        {
            if (!_quickModpackPickerClosing && QuickModpackPickerPanel.Visibility == Visibility.Visible)
                QuickModpackPickerPanel.Opacity = 1d;
        };
        QuickModpackPickerPanel.BeginAnimation(UIElement.OpacityProperty, fadeIn);

        var slideIn = new DoubleAnimation(12d, 0d, TimeSpan.FromMilliseconds(400d))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        slideIn.Completed += (_, _) =>
        {
            if (!_quickModpackPickerClosing && QuickModpackPickerPanel.Visibility == Visibility.Visible)
                QuickModpackPickerTransform.Y = 0d;
        };
        QuickModpackPickerTransform.BeginAnimation(TranslateTransform.YProperty, slideIn);
    }

    private void CloseQuickModpackPicker()
    {
        if (QuickModpackPickerPanel.Visibility != Visibility.Visible || _quickModpackPickerClosing)
            return;

        _quickModpackPickerClosing = true;
        QuickModpackPickerPanel.IsHitTestVisible = false;

        var fadeOut = new DoubleAnimation(
            QuickModpackPickerPanel.Opacity,
            0d,
            TimeSpan.FromMilliseconds(210d))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (!_quickModpackPickerClosing)
                return;

            QuickModpackPickerPanel.Visibility = Visibility.Collapsed;
            QuickModpackPickerPanel.Opacity = 0d;
            QuickModpackPickerTransform.BeginAnimation(TranslateTransform.YProperty, null);
            QuickModpackPickerTransform.Y = 10d;
            _quickModpackPickerClosing = false;
        };

        QuickModpackPickerPanel.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        QuickModpackPickerTransform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation
            {
                To = 10d,
                Duration = TimeSpan.FromMilliseconds(250d),
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseIn }
            });
    }

    private void CloseQuickModpackPicker_Click(object sender, RoutedEventArgs e)
    {
        CloseQuickModpackPicker();
    }

    private void QuickModpackList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var viewer = FindVisualChild<ScrollViewer>(QuickModpackList);
        if (viewer is null)
            return;

        // CanContentScroll is enabled for item virtualization, so offsets are logical items,
        // not pixels. One wheel line should therefore move one item, not thirty pixels/items.
        if (e.Delta != 0)
            QueueSmoothScroll(viewer, e.Delta, pixelsPerLine: 1d);

        // Keep the wheel inside this picker even when it reaches the first or last item.
        e.Handled = true;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var children = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < children; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
                return match;

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
                return nested;
        }

        return null;
    }

    private async void QuickModpackList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingQuickModpackSelection ||
            QuickModpackList.SelectedItem is not LauncherProfile profile)
        {
            return;
        }

        _settings.SelectedProfileId = profile.Id;
        SyncMainControlsToProfile(profile);
        UpdateQuickModpackSelectionDisplay();
        CloseQuickModpackPicker();

        try
        {
            await _settingsService.SaveSelectedProfileIdAsync(profile.Id);
            SetStatus($"Активный профиль: {profile.Name} · Minecraft {profile.GameVersion} · {profile.Loader}");
        }
        catch (Exception ex)
        {
            SetStatus("Не удалось сохранить выбранный профиль: " + ex.Message);
            StartupLog.Write("Не удалось сохранить выбранный игровой профиль.", ex);
        }
    }

    private void SyncMainControlsToProfile(LauncherProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.GameVersion))
            return;

        var version = _releaseVersions.FirstOrDefault(item =>
            string.Equals(item.Id, profile.GameVersion, StringComparison.OrdinalIgnoreCase));
        if (version is null)
        {
            version = new MinecraftVersion
            {
                Id = profile.GameVersion,
                Type = "release"
            };
            _releaseVersions.Insert(0, version);
        }

        _isApplyingSettings = true;
        _isSyncingVersionSelection = true;
        try
        {
            MainVersionCombo.SelectedItem = version;
            SelectMainLoader(profile.Loader);
        }
        finally
        {
            _isApplyingSettings = false;
            _isSyncingVersionSelection = false;
        }

        _draftSelectedVersionId = profile.GameVersion;
        _draftSelectedLoader = profile.Loader;
        PlayButton.ToolTip =
            $"Профиль {profile.Name} · Minecraft {profile.GameVersion} · {profile.Loader}";
        UpdateMainSummary();
    }

    private async void ClearQuickModpackSelection_Click(object sender, RoutedEventArgs e)
    {
        _settings.SelectedProfileId = string.Empty;
        UpdateQuickModpackSelectionDisplay();
        CloseQuickModpackPicker();

        try
        {
            await _settingsService.SaveSelectedProfileIdAsync(string.Empty);
            SetStatus("Запуск без выбранного игрового профиля.");
        }
        catch (Exception ex)
        {
            SetStatus("Не удалось сбросить активный профиль: " + ex.Message);
        }
    }

    private void CreateInstance_Click(object sender, RoutedEventArgs e)
    {
        OpenInstanceCreationOverlay();
    }

    private void OpenInstanceCreationOverlay()
    {
        CloseQuickModpackPicker();

        if (_localModpacks.Count == 0)
        {
            SetStatus("Сначала создай или импортируй сборку во вкладке «Сборки».");
            OpenPacksFromQuickPicker_Click(this, new RoutedEventArgs());
            return;
        }

        _suggestedInstanceName = string.Empty;
        InstanceNameTextBox.Clear();
        InstanceCreationStatusText.Text = string.Empty;
        InstanceCreationStatusText.Visibility = Visibility.Collapsed;

        _isSyncingInstanceDefaults = true;
        try
        {
            InstancePackComboBox.SelectedItem = _localModpacks[0];
        }
        finally
        {
            _isSyncingInstanceDefaults = false;
        }
        ApplySelectedBuildToInstanceForm();

        InstanceCreationOverlay.BeginAnimation(UIElement.OpacityProperty, null);
        InstanceCreationTransform.BeginAnimation(TranslateTransform.YProperty, null);
        InstanceCreationOverlay.Visibility = Visibility.Visible;
        InstanceCreationOverlay.IsHitTestVisible = true;
        InstanceCreationOverlay.Opacity = 0d;
        InstanceCreationTransform.Y = 12d;

        var fade = new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(210d))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) =>
        {
            if (InstanceCreationOverlay.Visibility == Visibility.Visible)
                InstanceCreationOverlay.Opacity = 1d;
        };
        InstanceCreationOverlay.BeginAnimation(UIElement.OpacityProperty, fade);

        var slide = new DoubleAnimation(12d, 0d, TimeSpan.FromMilliseconds(250d))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        slide.Completed += (_, _) =>
        {
            if (InstanceCreationOverlay.Visibility == Visibility.Visible)
                InstanceCreationTransform.Y = 0d;
        };
        InstanceCreationTransform.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void CloseInstanceCreationOverlay()
    {
        if (InstanceCreationOverlay.Visibility != Visibility.Visible)
            return;

        InstanceCreationOverlay.IsHitTestVisible = false;
        var fade = new DoubleAnimation(
            InstanceCreationOverlay.Opacity,
            0d,
            TimeSpan.FromMilliseconds(160d))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) =>
        {
            InstanceCreationOverlay.Visibility = Visibility.Collapsed;
            InstanceCreationOverlay.Opacity = 0d;
            InstanceCreationTransform.BeginAnimation(TranslateTransform.YProperty, null);
            InstanceCreationTransform.Y = 12d;
        };
        InstanceCreationOverlay.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void CloseInstanceCreation_Click(object sender, RoutedEventArgs e)
    {
        CloseInstanceCreationOverlay();
    }

    private void InstancePackComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingInstanceDefaults)
            return;

        ApplySelectedBuildToInstanceForm();
    }

    private void ApplySelectedBuildToInstanceForm()
    {
        if (InstancePackComboBox.SelectedItem is not LocalModpack pack)
            return;

        var enteredName = InstanceNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(enteredName) ||
            string.Equals(enteredName, _suggestedInstanceName, StringComparison.Ordinal))
        {
            InstanceNameTextBox.Text = pack.Name;
        }
        _suggestedInstanceName = pack.Name;

        InstancePackDetailsText.Text =
            $"{pack.DisplaySize} · Minecraft {pack.MinecraftVersion} · {pack.Loader}";

        _isSyncingInstanceDefaults = true;
        try
        {
            RefreshInstanceVersionChoices(pack.MinecraftVersion);

            var loader = InstanceLoaderComboBox.Items
                .Cast<string>()
                .FirstOrDefault(item => string.Equals(
                    item,
                    pack.Loader,
                    StringComparison.OrdinalIgnoreCase));
            InstanceLoaderComboBox.SelectedItem = loader ?? "Vanilla";
        }
        finally
        {
            _isSyncingInstanceDefaults = false;
        }
    }

    private void RefreshInstanceVersionChoices(string? preferredVersionId = null)
    {
        var currentVersionId = preferredVersionId ??
            (InstanceVersionComboBox.SelectedItem as MinecraftVersion)?.Id;

        _instanceVersions.Clear();
        foreach (var version in _releaseVersions)
            _instanceVersions.Add(version);

        var packVersion = (InstancePackComboBox.SelectedItem as LocalModpack)?.MinecraftVersion;
        if (!string.IsNullOrWhiteSpace(packVersion) &&
            !_instanceVersions.Any(version => string.Equals(
                version.Id, packVersion, StringComparison.OrdinalIgnoreCase)))
        {
            _instanceVersions.Insert(0, new MinecraftVersion
            {
                Id = packVersion,
                Type = "release"
            });
        }

        var selected = _instanceVersions.FirstOrDefault(version =>
            string.Equals(version.Id, currentVersionId, StringComparison.OrdinalIgnoreCase))
            ?? _instanceVersions.FirstOrDefault(version =>
                string.Equals(version.Id, packVersion, StringComparison.OrdinalIgnoreCase))
            ?? _instanceVersions.FirstOrDefault();
        InstanceVersionComboBox.SelectedItem = selected;
    }

    private async void ConfirmInstanceCreation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button createButton)
            createButton.IsEnabled = false;

        try
        {
            var selectedPack = InstancePackComboBox.SelectedItem as LocalModpack;
            var selectedVersion = InstanceVersionComboBox.SelectedItem as MinecraftVersion;
            var selectedLoader = InstanceLoaderComboBox.SelectedItem?.ToString();
            var instanceName = InstanceNameTextBox.Text.Trim();

            if (selectedPack is null)
                throw new InvalidOperationException("Выбери скачанную сборку.");
            if (instanceName.Length is < 2 or > 48)
                throw new InvalidOperationException("Название профиля должно содержать от 2 до 48 символов.");
            if (selectedVersion is null || string.IsNullOrWhiteSpace(selectedVersion.Id))
                throw new InvalidOperationException("Выбери версию Minecraft.");
            if (selectedLoader is not ("Vanilla" or "Fabric" or "Forge" or "NeoForge" or "Quilt"))
                throw new InvalidOperationException("Выбери поддерживаемый загрузчик.");

            InstanceCreationStatusText.Text = "Создаю отдельный игровой профиль…";
            InstanceCreationStatusText.Foreground = new SolidColorBrush(Color.FromRgb(190, 190, 190));
            InstanceCreationStatusText.Visibility = Visibility.Visible;

            var maximumRamMb = Math.Clamp(
                (int)Math.Round(RamSlider.Value / 512d) * 512,
                1024,
                16384);
            var profile = await _profileService.CreateProfileAsync(
                selectedVersion,
                selectedLoader,
                loaderVersion: string.Empty,
                maximumRamMb: maximumRamMb,
                profileName: instanceName,
                localModpackId: selectedPack.Id);

            _launcherProfiles.Insert(0, profile);
            _settings.SelectedProfileId = profile.Id;
            await _settingsService.SaveSelectedProfileIdAsync(profile.Id);
            SyncMainControlsToProfile(profile);
            UpdateQuickModpackSelectionDisplay();
            CloseInstanceCreationOverlay();
            SetStatus(
                $"Создан профиль «{profile.Name}»: Minecraft {profile.GameVersion} · {profile.Loader}. Сборка будет установлена при нажатии «Играть».");
        }
        catch (Exception ex)
        {
            InstanceCreationStatusText.Text = ex.Message;
            InstanceCreationStatusText.Foreground = new SolidColorBrush(Color.FromRgb(220, 180, 125));
            InstanceCreationStatusText.Visibility = Visibility.Visible;
        }
        finally
        {
            if (sender is Button createButtonAfter)
                createButtonAfter.IsEnabled = true;
        }
    }

    private void OpenPacksFromQuickPicker_Click(object sender, RoutedEventArgs e)
    {
        CloseQuickModpackPicker();
        if (_isDrawerOpen)
            SwitchDrawerPage("Packs");
        else
            OpenDrawer("Packs", TopPacksButton);
    }

    private void QuickNicknameBox_GotFocus(object sender, RoutedEventArgs e)
    {
        UpdateQuickNicknameSurfaceAppearance(true);
    }

    private async void QuickNicknameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        UpdateQuickNicknameSurfaceAppearance(false);
        await SaveQuickNicknameAsync();
    }

    private async void QuickNicknameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        await SaveQuickNicknameAsync();
        Keyboard.ClearFocus();
    }

    private Task SaveQuickNicknameAsync()
    {
        var nickname = QuickNicknameBox.Text.Trim();
        if (nickname.Length is < 3 or > 16 ||
            nickname.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
        {
            QuickNicknameBox.Text = _draftPlayerNickname;
            QuickNicknameBox.ToolTip =
                "Игровой ник должен содержать 3–16 символов: латинские буквы, цифры и подчёркивание.";
            return Task.CompletedTask;
        }

        _draftPlayerNickname = nickname;
        QuickNicknameBox.ToolTip = string.Equals(
            _draftPlayerNickname,
            _settings.PlayerNickname,
            StringComparison.Ordinal)
            ? "Ник сохранён."
            : "Ник будет сохранён кнопкой «Сохранить профиль».";

        if (!string.Equals(_draftPlayerNickname, _settings.PlayerNickname, StringComparison.Ordinal))
            MarkProfileSettingsDirty();

        return Task.CompletedTask;
    }

    private string GetModpackCreatorNicknameSnapshot()
    {
        var nickname = QuickNicknameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(nickname))
            nickname = _draftPlayerNickname;
        if (string.IsNullOrWhiteSpace(nickname))
            nickname = _settings.PlayerNickname;
        if (string.IsNullOrWhiteSpace(nickname))
            return "Не указан";
        return nickname.Length > 25 ? nickname[..25] : nickname;
    }

    private void CreateModpack_Click(object sender, RoutedEventArgs e)
    {
        OpenBuildEditor("Create", null);
    }

    private void OpenBuildEditor(string mode, LocalModpack? pack)
    {
        _buildEditorMode = mode;
        _editingBuild = pack;
        _buildEditorReturnToCatalog = false;

        CommunityCatalogPanel.Visibility = Visibility.Collapsed;
        MyModpacksPanel.Visibility = Visibility.Collapsed;
        BuildEditorPanel.Visibility = Visibility.Visible;

        var title = mode switch
        {
            "Create" => "Создать сборку",
            "Publish" => "Опубликовать сборку",
            _ => pack?.IsPublishedToCommunity == true ? "Изменить публикацию" : "Изменить сборку"
        };

        BuildEditorTitleText.Text = title;
        BuildEditorAuthorText.Text = "Автор каталога: " + GetModpackCreatorNicknameSnapshot();
        BuildEditorNameBox.Text = pack?.Name ?? string.Empty;
        BuildEditorDescriptionBox.Text = pack?.Description ?? string.Empty;
        BuildEditorMinecraftVersionBox.Text = pack?.MinecraftVersion ?? "1.20.1";
        BuildEditorLoaderComboBox.SelectedValue = pack?.Loader ?? "Forge";
        BuildEditorDriveUrlBox.Text = pack?.CommunityDriveUrl ?? string.Empty;
        BuildEditorStatusText.Text = string.Empty;
        BuildEditorStatusText.Visibility = Visibility.Collapsed;
        BuildEditorSaveButton.Content = mode switch
        {
            "Create" => "Создать сборку",
            "Publish" => "Опубликовать в каталог",
            _ => pack?.IsPublishedToCommunity == true ? "Сохранить публикацию" : "Сохранить сборку"
        };

        var active = Color.FromRgb(64, 64, 64);
        var idle = Color.FromRgb(31, 31, 31);
        AnimateBuildTabButton(ModpackCatalogTabButton, idle);
        AnimateBuildTabButton(CreateModpackTabButton, active);
        AnimateBuildTabButton(MyModpacksTabButton, idle);

        BuildsContentScrollViewer.UpdateLayout();
        QueueSmoothScrollTo(BuildsContentScrollViewer, 0d);
        AnimateBuildSection(BuildEditorPanel, offset: 12d, durationMs: 240);
        BuildEditorNameBox.Focus();
    }

    private void CancelBuildEditor_Click(object sender, RoutedEventArgs e)
    {
        SetModpackLibraryTab(_buildEditorReturnToCatalog);
    }

    private async void SaveBuildEditor_Click(object sender, RoutedEventArgs e)
    {
        var name = BuildEditorNameBox.Text.Trim();
        var description = BuildEditorDescriptionBox.Text.Trim();
        var minecraftVersion = BuildEditorMinecraftVersionBox.Text.Trim();
        var loader = BuildEditorLoaderComboBox.SelectedValue?.ToString() ?? string.Empty;
        var driveUrl = BuildEditorDriveUrlBox.Text.Trim();

        if (name.Length is < 3 or > 48 || description.Length > 1200 ||
            minecraftVersion.Length is < 2 or > 32)
        {
            BuildEditorStatusText.Text = "Проверь название, описание и версию Minecraft.";
            BuildEditorStatusText.Visibility = Visibility.Visible;
            return;
        }

        if (loader is not ("Vanilla" or "Forge" or "Fabric" or "NeoForge" or "Quilt" or "Other"))
        {
            BuildEditorStatusText.Text = "Выбери поддерживаемый загрузчик.";
            BuildEditorStatusText.Visibility = Visibility.Visible;
            return;
        }

        string normalizedDriveUrl = string.Empty;
        if (!string.IsNullOrWhiteSpace(driveUrl) &&
            !SupabaseCommunityService.TryNormalizeGoogleDriveUrl(
                driveUrl, out normalizedDriveUrl, out var linkError))
        {
            BuildEditorStatusText.Text = linkError;
            BuildEditorStatusText.Visibility = Visibility.Visible;
            return;
        }

        if (_buildEditorMode == "Publish" && string.IsNullOrWhiteSpace(normalizedDriveUrl))
        {
            BuildEditorStatusText.Text = "Вставь ссылку на ZIP в Google Drive, чтобы опубликовать сборку.";
            BuildEditorStatusText.Visibility = Visibility.Visible;
            return;
        }

        BuildEditorSaveButton.IsEnabled = false;
        BuildEditorStatusText.Text = "Сохраняю сборку…";
        BuildEditorStatusText.Visibility = Visibility.Visible;
        var createdNewPack = false;

        try
        {
            var pack = _editingBuild;
            if (_buildEditorMode == "Create")
            {
                pack = await _modpackService.CreateWorkspaceAsync(
                    name,
                    description,
                    GetModpackCreatorNicknameSnapshot());

                _localModpacks.Insert(0, pack);
                createdNewPack = true;
            }

            if (pack is null)
                throw new InvalidOperationException("Не удалось определить локальную сборку.");

            pack.Name = name;
            pack.Description = description;
            pack.MinecraftVersion = minecraftVersion;
            pack.Loader = loader;

            if (!string.IsNullOrWhiteSpace(normalizedDriveUrl))
            {
                var creator = GetModpackCreatorNicknameSnapshot();
                var modsList = _modpackService.GetModList(pack);
                if (pack.IsPublishedToCommunity)
                {
                    if (string.IsNullOrWhiteSpace(pack.CommunityEditTokenProtected))
                        throw new InvalidOperationException(
                            "Ключ владельца этой публикации не найден. Изменять её с этого компьютера нельзя.");

                    var ownerToken = SupabaseCommunityService.UnprotectOwnerToken(
                        pack.CommunityEditTokenProtected);

                    await _communityService.UpdateCommunityModpackAsync(
                        pack.CommunityPublicationId,
                        name,
                        creator,
                        description,
                        minecraftVersion,
                        loader,
                        normalizedDriveUrl,
                        modsList,
                        ownerToken);
                }
                else
                {
                    var ownerToken = SupabaseCommunityService.CreateOwnerToken();
                    var publicationId = await _communityService.SubmitCommunityModpackAsync(
                        name,
                        creator,
                        description,
                        minecraftVersion,
                        loader,
                        normalizedDriveUrl,
                        modsList,
                        ownerToken);

                    pack.CommunityPublicationId = publicationId;
                    pack.CommunityEditTokenProtected =
                        SupabaseCommunityService.ProtectOwnerToken(ownerToken);
                }

                pack.CommunityDriveUrl = normalizedDriveUrl;
                pack.CreatedByNicknameSnapshot = creator;
            }
            else if (pack.IsPublishedToCommunity)
            {
                throw new InvalidDataException(
                    "Для опубликованной сборки нужна действующая ссылка Google Drive.");
            }

            await _modpackService.UpdateMetadataAsync(pack);
            if (_modpackService.GetWorkspaceDirectory(pack) is not null)
            {
                BuildEditorStatusText.Text = "Собираю архив с актуальными модами и файлами…";
                await _modpackService.RebuildArchiveAsync(pack);
            }

            _editingBuild = pack;

            RefreshVisibleModpacks();
            UpdateQuickModpackSelectionDisplay();
            SetModpackLibraryTab(showCatalog: false);
            CommunityCatalogSearchBox.Text = string.Empty;

            if (pack.IsPublishedToCommunity)
            {
                await RefreshCommunityCatalogAsync();
                SetStatus($"Сборка «{pack.Name}» опубликована и сохранена в каталоге.");
            }
            else
            {
                SetStatus($"Сборка «{pack.Name}» сохранена локально.");
            }

            if (createdNewPack)
            {
                var workspace = _modpackService.GetWorkspaceDirectory(pack);
                if (workspace is not null)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = workspace,
                        UseShellExecute = true
                    });
                }
            }
        }
        catch (Exception ex)
        {
            BuildEditorStatusText.Text = ex.Message;
            BuildEditorStatusText.Visibility = Visibility.Visible;
        }
        finally
        {
            BuildEditorSaveButton.IsEnabled = true;
        }
    }

    private async void ImportModpack_Click(object sender, RoutedEventArgs e)
    {
        var fileDialog = new OpenFileDialog
        {
            Title = "Импортировать архив сборки",
            Filter = "Архивы сборок (*.zip;*.mrpack)|*.zip;*.mrpack",
            CheckFileExists = true,
            Multiselect = false
        };

        if (fileDialog.ShowDialog(this) != true)
            return;

        try
        {
            var pack = await _modpackService.ImportArchiveAsync(
                fileDialog.FileName,
                Path.GetFileNameWithoutExtension(fileDialog.FileName),
                string.Empty,
                GetModpackCreatorNicknameSnapshot());

            _localModpacks.Insert(0, pack);
            RefreshVisibleModpacks();
            QuickModpackEmptyText.Visibility = Visibility.Collapsed;
            UpdateQuickModpackSelectionDisplay();
            SetModpackLibraryTab(showCatalog: false);
            SetStatus($"Сборка «{pack.Name}» импортирована в твою коллекцию.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось импортировать ZIP", ex);
        }
    }

    private async void ImportModpackFromDrive_Click(object sender, RoutedEventArgs e)
    {
        var shareUrl = ModpackDriveLinkBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(shareUrl))
        {
            SetStatus("Вставь ссылку Google Drive на ZIP, MRPACK или папку с модами.");
            ModpackDriveLinkBox.Focus();
            return;
        }

        ImportModpackDriveButton.IsEnabled = false;
        SetModpackImportProgress(
            "Подключаюсь к Google Drive",
            null,
            "Проверяю ссылку и доступ к файлам…");

        try
        {
            var progress = new Progress<GoogleDriveImportProgress>(UpdateModpackImportProgress);
            var pack = await _modpackService.ImportFromGoogleDriveAsync(
                shareUrl,
                name: null,
                description: string.Empty,
                creatorNicknameSnapshot: GetModpackCreatorNicknameSnapshot(),
                progress: progress);

            _localModpacks.Insert(0, pack);
            RefreshVisibleModpacks();
            QuickModpackEmptyText.Visibility = Visibility.Collapsed;
            UpdateQuickModpackSelectionDisplay();
            SetModpackLibraryTab(showCatalog: false);
            ModpackDriveLinkBox.Clear();
            SetModpackImportProgress(
                "Импорт завершён",
                100d,
                $"«{pack.Name}» добавлена в твою коллекцию.");
            SetStatus($"Сборка «{pack.Name}» импортирована из Google Drive.");
        }
        catch (Exception ex)
        {
            SetModpackImportProgress("Не удалось импортировать сборку", 0d, ex.Message);
            ShowError("Не удалось импортировать сборку из Google Drive", ex);
        }
        finally
        {
            ImportModpackDriveButton.IsEnabled = true;
        }
    }

    private void UpdateModpackImportProgress(GoogleDriveImportProgress update)
    {
        var title = update.Stage;
        if (!string.IsNullOrWhiteSpace(update.CurrentFileName))
            title += $" · {Path.GetFileName(update.CurrentFileName)}";

        var percentage = update.CurrentFileTotalBytes is > 0
            ? Math.Clamp(update.CurrentFileBytes * 100d / update.CurrentFileTotalBytes.Value, 0d, 100d)
            : (double?)null;

        string details;
        if (update.IsFolder)
        {
            var folderDetails =
                $"Скачано всего: {FormatDataSize(update.TotalDownloadedBytes)} · файлов: {update.CompletedFiles}";
            details = percentage.HasValue
                ? $"{percentage.Value:0}% текущего файла · {folderDetails}"
                : folderDetails;
            if (!percentage.HasValue && update.CurrentFileBytes > 0)
                details = $"{FormatDataSize(update.CurrentFileBytes)} · {details}";
        }
        else if (percentage.HasValue)
        {
            details =
                $"{FormatDataSize(update.CurrentFileBytes)} из {FormatDataSize(update.CurrentFileTotalBytes!.Value)} · {percentage.Value:0}%";
        }
        else
        {
            details = update.CurrentFileBytes > 0
                ? $"Скачано: {FormatDataSize(update.CurrentFileBytes)} · общий размер пока неизвестен"
                : "Ожидаю данные от Google Drive…";
        }

        SetModpackImportProgress(title, percentage, details);
    }

    private void SetModpackImportProgress(string title, double? percentage, string details)
    {
        ModpackImportProgressPanel.Visibility = Visibility.Visible;
        ModpackImportProgressText.Text = title;
        ModpackImportProgressDetails.Text = details;

        if (percentage.HasValue)
        {
            ModpackImportProgressBar.IsIndeterminate = false;
            ModpackImportProgressBar.Value = Math.Clamp(percentage.Value, 0d, 100d);
        }
        else
        {
            ModpackImportProgressBar.IsIndeterminate = true;
        }
    }

    private static string FormatDataSize(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ"];
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024d && unit < units.Length - 1)
        {
            value /= 1024d;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    private void OpenModpackWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not LocalModpack pack)
            return;

        var workspace = _modpackService.GetWorkspaceDirectory(pack);
        if (workspace is null)
        {
            SetStatus("Для этой сборки рабочая папка не создана.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = workspace,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть папку сборки", ex);
        }
    }

    private async void RebuildModpackArchive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not LocalModpack pack)
            return;

        try
        {
            await _modpackService.RebuildArchiveAsync(pack);
            RefreshVisibleModpacks();
            UpdateQuickModpackSelectionDisplay();
            SetStatus($"Архив сборки «{pack.Name}» обновлён.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось обновить ZIP сборки", ex);
        }
    }

    private void EditModpack_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not LocalModpack pack)
            return;

        OpenBuildEditor("Edit", pack);
    }

    private void PublishModpack_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not LocalModpack pack)
            return;

        OpenBuildEditor(pack.IsPublishedToCommunity ? "Edit" : "Publish", pack);
    }

    private bool _isAiBusy;

    private void SetAiBusy(bool isBusy)
    {
        _isAiBusy = isBusy;
        if (AskAssistantButton is not null)
            AskAssistantButton.IsEnabled = !isBusy;
        if (AnalyzeLogButton is not null)
            AnalyzeLogButton.IsEnabled = !isBusy;
        if (InstallQwenButton is not null)
            InstallQwenButton.IsEnabled = !isBusy;
        if (AiChatSendButton is not null)
            AiChatSendButton.IsEnabled = !isBusy;
        if (AiChatAnalyzeLogButton is not null)
            AiChatAnalyzeLogButton.IsEnabled = !isBusy;
        if (AiChatInstallButton is not null)
            AiChatInstallButton.IsEnabled = !isBusy;
        if (AiChatOllamaButton is not null)
            AiChatOllamaButton.IsEnabled = !isBusy;
    }

    private void SetAiChatStatus(string message, Color color)
    {
        AiChatStatusText.Text = message;
        AiChatStatusIndicator.Fill = new SolidColorBrush(color);

        // Keep the legacy AI drawer status synchronized for compatibility.
        if (AiStatusText is not null)
            AiStatusText.Text = message;
        if (AiStatusIndicator is not null)
            AiStatusIndicator.Fill = new SolidColorBrush(color);
    }

    private async Task RefreshAiChatStatusAsync()
    {
        try
        {
            var installed = await _qwenAgent.IsModelInstalledAsync();
            SetAiChatStatus(
                installed ? "Qwen готова · обработка локально" : "Qwen не установлена. Нужна Ollama.",
                installed ? Color.FromRgb(92, 207, 159) : Color.FromRgb(214, 174, 105));
        }
        catch
        {
            SetAiChatStatus("Ollama не запущена или не установлена.", Color.FromRgb(214, 174, 105));
        }
    }

    private void ToggleAiChat_Click(object sender, RoutedEventArgs e)
    {
        if (_isAiChatOpen)
        {
            CloseAiChatPanel();
            return;
        }

        if (_isDrawerOpen)
            CloseDrawer();
        OpenAiChatPanel();
    }

    private void OpenAiChatPanel()
    {
        if (_isAiChatOpen)
            return;

        _isAiChatOpen = true;
        AiChatLauncherButton.Visibility = Visibility.Collapsed;
        AiChatPanel.BeginAnimation(UIElement.OpacityProperty, null);
        AiChatPanelTransform.BeginAnimation(TranslateTransform.XProperty, null);
        AiChatPanel.Visibility = Visibility.Visible;
        AiChatPanel.IsHitTestVisible = true;
        AiChatPanel.Opacity = 0d;
        AiChatPanelTransform.X = -20d;

        var fade = new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(220d))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        fade.Completed += (_, _) =>
        {
            if (_isAiChatOpen)
                AiChatPanel.Opacity = 1d;
        };
        AiChatPanel.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);

        var slide = new DoubleAnimation(-20d, 0d, TimeSpan.FromMilliseconds(270d))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        slide.Completed += (_, _) =>
        {
            if (_isAiChatOpen)
                AiChatPanelTransform.X = 0d;
        };
        AiChatPanelTransform.BeginAnimation(TranslateTransform.XProperty, slide, HandoffBehavior.SnapshotAndReplace);

        _ = RefreshAiChatStatusAsync();
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Input,
            new Action(() => AiChatInputBox.Focus()));
        ScrollAiChatToEnd();
    }

    private void CloseAiChat_Click(object sender, RoutedEventArgs e)
        => CloseAiChatPanel();

    private void CloseAiChatPanel(bool immediate = false)
    {
        if (!_isAiChatOpen && AiChatPanel.Visibility != Visibility.Visible)
            return;

        _isAiChatOpen = false;
        AiChatPanel.IsHitTestVisible = false;

        if (immediate)
        {
            AiChatPanel.BeginAnimation(UIElement.OpacityProperty, null);
            AiChatPanelTransform.BeginAnimation(TranslateTransform.XProperty, null);
            AiChatPanel.Opacity = 0d;
            AiChatPanelTransform.X = -20d;
            AiChatPanel.Visibility = Visibility.Collapsed;
            AiChatLauncherButton.Visibility = Visibility.Visible;
            return;
        }

        var fade = new DoubleAnimation(AiChatPanel.Opacity, 0d, TimeSpan.FromMilliseconds(160d))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        };
        fade.Completed += (_, _) =>
        {
            if (_isAiChatOpen)
                return;
            AiChatPanel.Visibility = Visibility.Collapsed;
            AiChatPanel.Opacity = 0d;
            AiChatPanelTransform.X = -20d;
            AiChatLauncherButton.Visibility = Visibility.Visible;
        };
        AiChatPanel.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);

        var slide = new DoubleAnimation(AiChatPanelTransform.X, -16d, TimeSpan.FromMilliseconds(180d))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        };
        AiChatPanelTransform.BeginAnimation(TranslateTransform.XProperty, slide, HandoffBehavior.SnapshotAndReplace);
    }

    private async void AiChatSend_Click(object sender, RoutedEventArgs e)
        => await SendAiChatMessageAsync();

    private async void AiChatInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            return;

        e.Handled = true;
        await SendAiChatMessageAsync();
    }

    private async Task SendAiChatMessageAsync()
    {
        var prompt = AiChatInputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt) || _isAiBusy)
            return;

        AiChatInputBox.Clear();
        _aiChatMessages.Add(new AiChatMessage("Ты", prompt, true));
        ScrollAiChatToEnd();

        SetAiBusy(true);
        SetAiChatStatus("Vector отвечает…", Color.FromRgb(232, 183, 105));

        try
        {
            var answer = await _qwenAgent.AskAsync(prompt);
            _aiChatMessages.Add(new AiChatMessage("VECTOR", answer, false));
            SetAiChatStatus("Ответ готов · обработка локально", Color.FromRgb(92, 207, 159));
        }
        catch (Exception ex)
        {
            var fallback = _assistantService.Answer(prompt);
            _aiChatMessages.Add(new AiChatMessage(
                "VECTOR",
                fallback + Environment.NewLine + Environment.NewLine +
                "Qwen пока недоступна: " + ex.Message +
                " Установи Ollama и нажми «Установить Qwen».",
                false));
            SetAiChatStatus("Работает базовый локальный помощник", Color.FromRgb(119, 125, 141));
        }
        finally
        {
            SetAiBusy(false);
            ScrollAiChatToEnd();
        }
    }

    private void ScrollAiChatToEnd()
    {
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new Action(() =>
            {
                AiChatMessagesItems.UpdateLayout();
                AiChatMessagesScrollViewer.ScrollToEnd();
            }));
    }

    private async void AskAssistant_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(AiQuestionBox.Text))
        {
            AiChatInputBox.Text = AiQuestionBox.Text;
            await SendAiChatMessageAsync();
        }
    }

    private async void AnalyzeLog_Click(object sender, RoutedEventArgs e)
    {
        if (_isAiBusy)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Выбери latest.log или crash-report",
            Filter = "Журналы Minecraft (*.log;*.txt)|*.log;*.txt|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > 20L * 1024L * 1024L)
                throw new InvalidDataException("Файл больше 20 МБ. Выбери отдельный журнал поменьше.");

            var logText = await File.ReadAllTextAsync(dialog.FileName);
            var context = logText.Length > 60000
                ? logText[^60000..]
                : logText;

            _aiChatMessages.Add(new AiChatMessage(
                "Ты",
                "Разбери журнал Minecraft: " + Path.GetFileName(dialog.FileName),
                true));
            ScrollAiChatToEnd();

            SetAiBusy(true);
            SetAiChatStatus("Анализирую журнал локально…", Color.FromRgb(232, 183, 105));

            try
            {
                var answer = await _qwenAgent.AskAsync(
                    "Проанализируй журнал Minecraft. Найди наиболее вероятную причину сбоя и дай конкретные шаги исправления. Не выдумывай факты.",
                    context);

                _aiChatMessages.Add(new AiChatMessage("VECTOR", answer, false));
                SetAiChatStatus("Журнал обработан локальной Qwen", Color.FromRgb(92, 207, 159));
            }
            catch
            {
                var answer = _assistantService.Diagnose(context, dialog.FileName) +
                             Environment.NewLine + Environment.NewLine +
                             "Для более подробного анализа установи Ollama и модель Qwen.";
                _aiChatMessages.Add(new AiChatMessage("VECTOR", answer, false));
                SetAiChatStatus("Журнал разобран базовым локальным анализатором", Color.FromRgb(119, 125, 141));
            }
        }
        catch (Exception ex)
        {
            _aiChatMessages.Add(new AiChatMessage("VECTOR", "Не удалось прочитать журнал: " + ex.Message, false));
            SetAiChatStatus("Не удалось открыть журнал", Color.FromRgb(218, 112, 112));
        }
        finally
        {
            SetAiBusy(false);
            ScrollAiChatToEnd();
        }
    }

    private async void InstallQwen_Click(object sender, RoutedEventArgs e)
    {
        if (_isAiBusy)
            return;

        SetAiBusy(true);
        SetAiChatStatus("Подготовка загрузки модели…", Color.FromRgb(232, 183, 105));

        try
        {
            var progress = new Progress<string>(message =>
                SetAiChatStatus(message, Color.FromRgb(232, 183, 105)));
            await _qwenAgent.InstallModelAsync(progress);

            SetAiChatStatus(
                "Qwen установлена. Она будет запускаться только по твоему запросу.",
                Color.FromRgb(92, 207, 159));
            _aiChatMessages.Add(new AiChatMessage(
                "VECTOR",
                "Модель Qwen готова. Теперь можешь задавать вопросы прямо здесь.",
                false));
            ScrollAiChatToEnd();
        }
        catch (Exception ex)
        {
            SetAiChatStatus(ex.Message, Color.FromRgb(218, 112, 112));
            _aiChatMessages.Add(new AiChatMessage("VECTOR", ex.Message, false));
            ScrollAiChatToEnd();
        }
        finally
        {
            SetAiBusy(false);
        }
    }

    private void OpenOllamaDownload_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://ollama.com/download/windows",
                UseShellExecute = true
            });
            SetAiChatStatus("Открой Ollama и установи её, затем нажми «Скачать Qwen».",
                Color.FromRgb(214, 174, 105));
        }
        catch (Exception ex)
        {
            SetAiChatStatus("Не удалось открыть сайт Ollama: " + ex.Message,
                Color.FromRgb(218, 112, 112));
        }
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_isLaunchingGame || _isInstallingProfile)
            return;

        if (_activeGameProcess is { } activeProcess)
        {
            try
            {
                if (!activeProcess.HasExited)
                {
                    SetGameLaunchProgress("Minecraft уже запущен.", 100d);
                    return;
                }
            }
            catch (InvalidOperationException)
            {
                // A just-started or already-disposed process is treated as no longer active.
            }

            activeProcess.Dispose();
            _activeGameProcess = null;
        }

        var selectedProfile = _launcherProfiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, _settings.SelectedProfileId, StringComparison.Ordinal));
        if (selectedProfile is not null)
            SyncMainControlsToProfile(selectedProfile);

        var requestedModpackId = selectedProfile?.LocalModpackId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(requestedModpackId))
            requestedModpackId = _settings.SelectedModpackId;

        var version = selectedProfile is not null
            ? new MinecraftVersion { Id = selectedProfile.GameVersion, Type = "release" }
            : MainVersionCombo.SelectedItem as MinecraftVersion;
        if (version is null)
        {
            SetGameLaunchProgress("Сначала выбери версию Minecraft или создай игровой профиль через кнопку с коробкой.", 0d);
            return;
        }

        var nickname = QuickNicknameBox.Text.Trim();
        if (nickname.Length is < 3 or > 16 ||
            nickname.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            SetGameLaunchProgress(
                "Исправь игровой ник: нужно 3–16 латинских символов, цифр или _.",
                0d);
            QuickNicknameBox.Focus();
            return;
        }

        var loader = selectedProfile?.Loader ?? GetSelectedMainLoader();
        var maximumRamMb = Math.Clamp(
            (int)Math.Round(RamSlider.Value / 512d) * 512,
            1024,
            16384);
        var resolutionIndex = Math.Clamp(
            (int)Math.Round(ResolutionSlider.Value),
            0,
            ResolutionPresets.Length - 1);
        var resolution = ResolutionPresets[resolutionIndex];

        _isLaunchingGame = true;
        PlayButton.IsEnabled = false;
        GameLaunchProgressPanel.Visibility = Visibility.Visible;
        SetGameLaunchProgress($"Подготавливаю Minecraft {version.Id} · {loader}…", null);

        try
        {
            var profile = selectedProfile ?? await _profileService.GetOrCreateProfileAsync(
                version,
                loader,
                loaderVersion: string.Empty,
                maximumRamMb: maximumRamMb,
                localModpackId: requestedModpackId);

            if (selectedProfile is not null &&
                string.IsNullOrWhiteSpace(profile.LocalModpackId) &&
                !string.IsNullOrWhiteSpace(requestedModpackId))
            {
                profile.LocalModpackId = requestedModpackId;
            }

            profile.MaximumRamMb = maximumRamMb;

            if (!profile.IsInstalled || string.IsNullOrWhiteSpace(profile.InstalledVersionId))
            {
                SetGameLaunchProgress(
                    "Первичная установка. Для загрузки Minecraft нужен интернет.",
                    null);

                var progress = new Progress<GameInstallProgress>(update =>
                    SetGameLaunchProgress(update.Message, update.Percentage));

                var installedId = await _gameService.InstallProfileAsync(profile, progress);
                profile.InstalledVersionId = installedId;
                profile.IsInstalled = true;
            }

            if (!string.IsNullOrWhiteSpace(profile.LocalModpackId))
            {
                var pack = _localModpacks.FirstOrDefault(item =>
                    string.Equals(item.Id, profile.LocalModpackId, StringComparison.Ordinal));

                if (pack is null)
                {
                    var refreshedPacks = await _modpackService.GetAllAsync();
                    _localModpacks.Clear();
                    foreach (var refreshedPack in refreshedPacks)
                        _localModpacks.Add(refreshedPack);
                    pack = _localModpacks.FirstOrDefault(item =>
                        string.Equals(item.Id, profile.LocalModpackId, StringComparison.Ordinal));
                }

                if (pack is null)
                {
                    throw new InvalidOperationException(
                        "Локальная сборка этого профиля не найдена. Верни ZIP в библиотеку «Сборки» и обнови список.");
                }

                var workspaceFingerprint = _modpackService.GetWorkspaceFingerprint(pack);
                if (!string.IsNullOrEmpty(workspaceFingerprint) &&
                    !string.Equals(
                        workspaceFingerprint,
                        pack.WorkspaceFingerprint,
                        StringComparison.Ordinal))
                {
                    SetGameLaunchProgress($"Обновляю архив сборки «{pack.Name}» из рабочей папки…", null);
                    await _modpackService.RebuildArchiveAsync(pack);
                }

                var archiveFingerprint = await _modpackService.GetArchiveFingerprintAsync(pack);
                var expectedModCount = await _modpackService.GetArchiveModJarCountAsync(pack);
                var modsDirectory = Path.Combine(profile.GameDirectory, "mods");
                var installedModCount = _modpackService.GetInstalledModJarCount(profile.GameDirectory);
                var shouldApplyPack =
                    !string.Equals(
                        profile.AppliedModpackFingerprint,
                        archiveFingerprint,
                        StringComparison.Ordinal) ||
                    !Directory.Exists(modsDirectory) ||
                    installedModCount != expectedModCount;

                if (shouldApplyPack)
                {
                    SetGameLaunchProgress(
                        $"Синхронизирую сборку «{pack.Name}»: ожидается модов .jar — {expectedModCount}…",
                        null);
                    await _modpackService.ApplyArchiveToGameDirectoryAsync(
                        pack,
                        profile.GameDirectory);

                    installedModCount = _modpackService.GetInstalledModJarCount(profile.GameDirectory);
                    if (installedModCount != expectedModCount)
                    {
                        throw new InvalidOperationException(
                            $"Не все моды попали в игровой профиль. В сборке найдено .jar: {expectedModCount}, " +
                            $"в папке mods установлено: {installedModCount}. Папка: {modsDirectory}");
                    }

                    profile.AppliedModpackUpdatedAtUtc = pack.UpdatedAtUtc;
                    profile.AppliedModpackFingerprint = archiveFingerprint;
                }

                SetGameLaunchProgress(
                    expectedModCount > 0
                        ? $"Сборка «{pack.Name}» установлена: {installedModCount} модов. Папка: {modsDirectory}"
                        : $"В архиве «{pack.Name}» не найдено .jar модов. Папка профиля: {modsDirectory}",
                    100d);
            }

            await _profileService.SaveAsync(profile);

            SetGameLaunchProgress(
                $"Запускаю профиль «{profile.Name}» · Minecraft {profile.GameVersion} · {profile.Loader}…",
                null);
            var gameProcess = await _gameService.BuildLaunchProcessAsync(
                profile,
                nickname,
                resolution.Width,
                resolution.Height,
                FullscreenCheckBox.IsChecked == true);

            gameProcess.EnableRaisingEvents = true;
            _activeGameProcess = gameProcess;
            gameProcess.Exited += (_, _) => HandleGameProcessExited(gameProcess);

            if (!gameProcess.Start())
            {
                _activeGameProcess = null;
                gameProcess.Dispose();
                throw new InvalidOperationException("Windows не смогла запустить игровой процесс Minecraft.");
            }

            _isLauncherHiddenForGame = true;
            Hide();

            SetGameLaunchProgress(
                $"Minecraft {version.Id} · {loader} запущена. Можно играть без интернета.",
                100d);
            SetStatus($"Запущено: Minecraft {version.Id} · {loader} · {nickname}");
        }
        catch (Exception ex)
        {
            SetGameLaunchProgress("Не удалось запустить Minecraft: " + ex.Message, 0d);
            MessageBox.Show(
                "Не удалось запустить Minecraft.\n\n" + ex.Message +
                "\n\nДля первого запуска нужно подключение к интернету, чтобы скачать игровые файлы и Java. После установки можно играть офлайн.",
                "Vector — ошибка запуска",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _isLaunchingGame = false;
            PlayButton.IsEnabled = true;
        }
    }

    private void HandleGameProcessExited(Process gameProcess)
    {
        int? exitCode = null;
        try
        {
            exitCode = gameProcess.ExitCode;
        }
        catch (InvalidOperationException)
        {
            // The process may already be detached while Windows is shutting down.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Exit information is optional; the launcher still needs to be restored.
        }

        if (Dispatcher.HasShutdownStarted)
        {
            gameProcess.Dispose();
            return;
        }

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ReferenceEquals(_activeGameProcess, gameProcess))
                _activeGameProcess = null;

            gameProcess.Dispose();

            if (_isShuttingDown)
                return;

            SetGameLaunchProgress(
                exitCode.HasValue
                    ? $"Minecraft закрыта · код {exitCode.Value}."
                    : "Minecraft закрыта.",
                100d);

            if (_isLauncherHiddenForGame)
            {
                _isLauncherHiddenForGame = false;
                Show();
                WindowState = WindowState.Normal;
                Activate();
                Focus();
            }
        }));
    }

    private void SetGameLaunchProgress(string message, double? percentage)
    {
        GameLaunchProgressPanel.Visibility = Visibility.Visible;
        GameLaunchStatusText.Text = message;

        if (percentage.HasValue)
        {
            GameLaunchProgressBar.IsIndeterminate = false;
            GameLaunchProgressBar.Value = Math.Clamp(percentage.Value, 0d, 100d);
        }
        else
        {
            GameLaunchProgressBar.IsIndeterminate = true;
        }
    }

    private void UpdateMainSummary()
    {
        var version = MainVersionCombo.SelectedItem as MinecraftVersion;

        if (version is not null)
        {
            _draftSelectedVersionId = version.Id;
            PlayButton.ToolTip = $"Minecraft {version.Id}";
        }
    }

    private void SetStatus(string message)
    {
        MainVersionCombo.ToolTip = message;
        PlayButton.ToolTip = message;
    }

    private void WindowDrag_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Route Alt+F4 and every other normal close path through the same fade.
        if (!_isShuttingDown)
        {
            e.Cancel = true;
            BeginShutdownSequence();
            return;
        }

        base.OnClosing(e);
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) =>
        BeginShutdownSequence();

    private void BeginShutdownSequence()
    {
        if (_isShuttingDown)
            return;

        _isShuttingDown = true;
        SetCursorGlowEnabled(false);
        IsEnabled = false;
        PlayShutdownSound();

        // Fade the actual window, not a black overlay: the whole launcher
        // gradually disappears instead of being covered and then closed.
        ShutdownOverlay.BeginAnimation(UIElement.OpacityProperty, null);
        ShutdownOverlay.Visibility = Visibility.Collapsed;

        var fadeOut = new DoubleAnimation(1d, 0d, TimeSpan.FromMilliseconds(1200d))
        {
            FillBehavior = FillBehavior.HoldEnd,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        fadeOut.Completed += (_, _) => Close();
        BeginAnimation(UIElement.OpacityProperty, fadeOut);
    }

    private void PlayShutdownSound()
    {
        try
        {
            _shutdownSoundStream = new MemoryStream(CreateShutdownSoundWave(), writable: false);
            _shutdownSoundPlayer = new SoundPlayer(_shutdownSoundStream);
            _shutdownSoundPlayer.Load();
            _shutdownSoundPlayer.Play();
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось воспроизвести звук выключения.", ex);
        }
    }

    private static byte[] CreateShutdownSoundWave()
    {
        const int sampleRate = 22050;
        const int sampleCount = (int)(sampleRate * 0.88d);
        const int bytesPerSample = 2;
        var dataLength = sampleCount * bytesPerSample;
        var wave = new byte[44 + dataLength];

        Encoding.ASCII.GetBytes("RIFF").CopyTo(wave, 0);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4, 4), 36 + dataLength);
        Encoding.ASCII.GetBytes("WAVE").CopyTo(wave, 8);
        Encoding.ASCII.GetBytes("fmt ").CopyTo(wave, 12);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22, 2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28, 4), sampleRate * bytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32, 2), bytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34, 2), 16);
        Encoding.ASCII.GetBytes("data").CopyTo(wave, 36);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40, 4), dataLength);

        // A quiet descending D-minor arpeggio: three rounded notes with no click,
        // each entering gently and naturally fading into the next.
        var notes = new[]
        {
            (Frequency: 440d, Start: 0.00d, Gain: 0.060d),
            (Frequency: 349.23d, Start: 0.14d, Gain: 0.057d),
            (Frequency: 293.66d, Start: 0.28d, Gain: 0.054d)
        };

        for (var index = 0; index < sampleCount; index++)
        {
            var time = index / (double)sampleRate;
            var mixedSample = 0d;

            foreach (var note in notes)
            {
                var localTime = time - note.Start;
                if (localTime < 0d)
                    continue;

                var attack = 1d - Math.Exp(-localTime * 36d);
                var release = Math.Exp(-localTime * 4.7d);
                var envelope = attack * release;

                // Slight pitch drift and a very quiet second harmonic soften the tone.
                var glide = 1d - 0.035d * Math.Min(1d, localTime / 0.58d);
                var phase = 2d * Math.PI * note.Frequency * glide * localTime;
                var bellTone = Math.Sin(phase) + Math.Sin(phase * 2d) * 0.055d;
                mixedSample += bellTone * envelope * note.Gain;
            }

            var sample = Math.Clamp(mixedSample, -0.16d, 0.16d);
            var pcm = (short)Math.Round(sample * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(
                wave.AsSpan(44 + index * bytesPerSample, bytesPerSample),
                pcm);
        }

        return wave;
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        UpdateDrawingCursorPreview();

        if (!_cursorGlowEnabled ||
            CursorGlowCanvas.Visibility != Visibility.Visible ||
            CursorGlowCanvas.ActualWidth <= 0 ||
            CursorGlowCanvas.ActualHeight <= 0)
        {
            return;
        }

        var position = e.GetPosition(CursorGlowCanvas);
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y))
            return;

        Canvas.SetLeft(CursorPointerGlow, position.X - CursorPointerGlow.Width / 2d);
        Canvas.SetTop(CursorPointerGlow, position.Y - CursorPointerGlow.Height / 2d);
        CursorPointerGlow.Opacity = 0.86d;

        var pointerSource = e.OriginalSource as DependencyObject;
        if (IsCursorOverElement(pointerSource, VectorLogoImage) ||
            IsCursorOverElement(pointerSource, DrawingDockPanel))
        {
            ClearCursorTrailHistory();
            _cursorGlowHasLastPosition = false;
            _cursorGlowNeedsRendering = false;
            CursorPointerGlow.Opacity = 0d;
            CursorGlowCanvas.Opacity = 1d;
            return;
        }

        var moveTimestamp = Stopwatch.GetTimestamp();
        var movementPaused = _cursorLastMoveTimestamp != 0 &&
            Stopwatch.GetElapsedTime(_cursorLastMoveTimestamp, moveTimestamp).TotalMilliseconds >= 72d;
        _cursorLastMoveTimestamp = moveTimestamp;

        if (IsCursorOverInteractiveControl(pointerSource))
        {
            ClearCursorTrailHistory();
            _cursorGlowHasLastPosition = false;
            _cursorGlowNeedsRendering = false;
            CursorGlowCanvas.Opacity = 1d;
            return;
        }

        if (movementPaused)
            ResetCursorTrailForFreshMovement();

        if (_cursorGlowHasLastPosition)
        {
            var dx = position.X - _cursorGlowLastPosition.X;
            var dy = position.Y - _cursorGlowLastPosition.Y;
            if ((dx * dx) + (dy * dy) > 0.20d)
                AddCursorTrailSample(position);
        }
        else
        {
            AddCursorTrailSample(position);
        }

        _cursorGlowLastPosition = position;
        _cursorGlowHasLastPosition = true;
        CursorGlowCanvas.Opacity = 1d;

        RebuildCursorTrailVisuals();
        _cursorGlowNeedsRendering = _cursorTrailVisibleLength > 0.8d;
        if (_cursorGlowNeedsRendering)
            StartMagneticRenderLoop();
    }

    private static bool IsCursorOverElement(DependencyObject? element, DependencyObject target)
    {
        while (element is not null)
        {
            if (ReferenceEquals(element, target))
                return true;

            element = element is Visual || element is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return false;
    }

    private static bool IsCursorOverInteractiveControl(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is Button or ComboBox)
                return true;

            element = element is Visual || element is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return false;
    }

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;

        // Close the floating AI chat on any click outside its own panel.
        // Do not mark the event handled; the clicked launcher control keeps its click.
        if (_isAiChatOpen &&
            (source is null ||
             (!IsCursorOverElement(source, AiChatPanel) &&
              !IsCursorOverElement(source, AiChatLauncherButton))))
        {
            CloseAiChatPanel();
        }

        if (!_drawingDockOpen)
            return;

        if (source is not null && IsCursorOverElement(source, DrawingDockPanel))
            return;

        // Do not handle the click: the launcher control or drawing canvas underneath
        // still receives it after the dock starts closing.
        CloseDrawingDock();
    }

    private void Window_PreviewMouseLeave(object sender, MouseEventArgs e)
    {
        DrawingCursorPreview.Visibility = Visibility.Collapsed;
        DrawingCanvas.Cursor = Cursors.Arrow;
        CursorPointerGlow.Opacity = 0d;

        if (!_cursorGlowEnabled || _cursorTrailVisibleLength <= 0.5d)
            return;

        _cursorLastMoveTimestamp = Stopwatch.GetTimestamp() - Stopwatch.Frequency;
        _cursorGlowHasLastPosition = false;
        _cursorGlowNeedsRendering = true;
        StartMagneticRenderLoop();
    }

    private void UpdateCursorGlow(double deltaSeconds)
    {
        if (!_cursorGlowEnabled || !_cursorGlowNeedsRendering)
            return;

        var idleMilliseconds = _cursorLastMoveTimestamp == 0
            ? 1000d
            : Stopwatch.GetElapsedTime(_cursorLastMoveTimestamp).TotalMilliseconds;

        // The trail contracts from its far end after movement stops.
        if (idleMilliseconds >= 55d)
            _cursorTrailVisibleLength = Math.Max(
                0d,
                _cursorTrailVisibleLength - deltaSeconds * CursorTrailIdleFadeSpeed);

        RebuildCursorTrailVisuals();

        if (_cursorTrailVisibleLength <= 0.8d)
        {
            ClearCursorTrailHistory();
            _cursorGlowNeedsRendering = false;
            _cursorGlowHasLastPosition = false;
        }
    }

    private void InitializeCursorTrailVisuals()
    {
        // Only vector line segments are added to the transparent canvas:
        // no bitmap effects, blur surfaces, rectangles or cursor replacement.
        for (var index = 0; index < CursorTrailVisualSegmentCount; index++)
        {
            var geometry = new System.Windows.Media.LineGeometry();
            var path = new System.Windows.Shapes.Path
            {
                Data = geometry,
                Stroke = new SolidColorBrush(Color.FromArgb(0x76, 0x63, 0xD8, 0xF2)),
                StrokeThickness = 1d,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Opacity = 0d,
                IsHitTestVisible = false,
                SnapsToDevicePixels = false
            };

            _cursorTrailGlowGeometries[index] = geometry;
            _cursorTrailGlowPaths[index] = path;
            CursorGlowCanvas.Children.Add(path);
        }

        for (var index = 0; index < CursorTrailVisualSegmentCount; index++)
        {
            var geometry = new System.Windows.Media.LineGeometry();
            var path = new System.Windows.Shapes.Path
            {
                Data = geometry,
                Stroke = new SolidColorBrush(Color.FromArgb(0xD0, 0xD8, 0xF5, 0xFF)),
                StrokeThickness = 1d,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Opacity = 0d,
                IsHitTestVisible = false,
                SnapsToDevicePixels = false
            };

            _cursorTrailCoreGeometries[index] = geometry;
            _cursorTrailCorePaths[index] = path;
            CursorGlowCanvas.Children.Add(path);
        }
    }

    private void ResetCursorTrailForFreshMovement()
    {
        _cursorGlowHasLastPosition = false;
        ClearCursorTrailHistory();
    }

    private void SetCursorGlowEnabled(bool enabled)
    {
        _cursorGlowEnabled = enabled;
        _cursorLastMoveTimestamp = 0;
        CursorGlowCanvas.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        _cursorGlowHasLastPosition = false;
        _cursorGlowNeedsRendering = false;
        CursorGlowCanvas.Opacity = enabled ? 1d : 0d;
        CursorPointerGlow.Opacity = 0d;
        ClearCursorTrailHistory();
    }

    private void ClearCursorTrailHistory()
    {
        _cursorTrailHistoryStart = 0;
        _cursorTrailHistoryCount = 0;
        _cursorTrailVisibleLength = 0d;

        foreach (var path in _cursorTrailGlowPaths)
            if (path is not null)
                path.Opacity = 0d;

        foreach (var path in _cursorTrailCorePaths)
            if (path is not null)
                path.Opacity = 0d;
    }

    private void AddCursorTrailSample(Point position)
    {
        if (_cursorTrailHistoryCount > 0)
        {
            var last = GetCursorTrailSample(_cursorTrailHistoryCount - 1);
            var dx = position.X - last.X;
            var dy = position.Y - last.Y;
            if ((dx * dx) + (dy * dy) < 0.55d)
                return;
        }

        if (_cursorTrailHistoryCount == CursorTrailHistoryCapacity)
        {
            _cursorTrailHistoryStart = (_cursorTrailHistoryStart + 1) % CursorTrailHistoryCapacity;
            _cursorTrailHistoryCount--;
        }

        var writeIndex = (_cursorTrailHistoryStart + _cursorTrailHistoryCount) % CursorTrailHistoryCapacity;
        _cursorTrailHistory[writeIndex] = position;
        _cursorTrailHistoryCount++;
        _cursorTrailVisibleLength = Math.Min(CursorTrailRibbonLength, GetCursorTrailLength());
    }

    private Point GetCursorTrailSample(int logicalIndex)
    {
        var index = (_cursorTrailHistoryStart + logicalIndex) % CursorTrailHistoryCapacity;
        return _cursorTrailHistory[index];
    }

    private double GetCursorTrailLength()
    {
        var length = 0d;
        for (var index = _cursorTrailHistoryCount - 1; index > 0; index--)
        {
            var current = GetCursorTrailSample(index);
            var previous = GetCursorTrailSample(index - 1);
            var dx = current.X - previous.X;
            var dy = current.Y - previous.Y;
            length += Math.Sqrt((dx * dx) + (dy * dy));
        }

        return length;
    }

    private bool TryGetCursorTrailPoint(double distanceFromCursor, out Point point)
    {
        point = default;
        if (_cursorTrailHistoryCount == 0)
            return false;

        var remaining = Math.Max(0d, distanceFromCursor);
        var newer = GetCursorTrailSample(_cursorTrailHistoryCount - 1);

        for (var index = _cursorTrailHistoryCount - 1; index > 0; index--)
        {
            var older = GetCursorTrailSample(index - 1);
            var dx = older.X - newer.X;
            var dy = older.Y - newer.Y;
            var segmentLength = Math.Sqrt((dx * dx) + (dy * dy));

            if (segmentLength > 0.001d)
            {
                if (remaining <= segmentLength)
                {
                    var amount = remaining / segmentLength;
                    point = new Point(
                        newer.X + dx * amount,
                        newer.Y + dy * amount);
                    return true;
                }

                remaining -= segmentLength;
            }

            newer = older;
        }

        if (remaining <= 0.001d)
        {
            point = GetCursorTrailSample(0);
            return true;
        }

        return false;
    }

    private void RebuildCursorTrailVisuals()
    {
        if (_cursorTrailHistoryCount < 2)
        {
            ClearCursorTrailVisualsOnly();
            return;
        }

        var trailLength = Math.Min(_cursorTrailVisibleLength, GetCursorTrailLength());
        if (trailLength < 0.8d)
        {
            ClearCursorTrailVisualsOnly();
            return;
        }

        for (var index = 0; index < CursorTrailVisualSegmentCount; index++)
        {
            var progress = (index + 1d) / CursorTrailVisualSegmentCount;
            var distanceToFarEnd = trailLength * (1d - index / (double)CursorTrailVisualSegmentCount);
            var distanceToNearEnd = trailLength * (1d - (index + 1d) / CursorTrailVisualSegmentCount);

            if (!TryGetCursorTrailPoint(distanceToFarEnd, out var farPoint) ||
                !TryGetCursorTrailPoint(distanceToNearEnd, out var nearPoint))
            {
                _cursorTrailGlowPaths[index].Opacity = 0d;
                _cursorTrailCorePaths[index].Opacity = 0d;
                continue;
            }

            var dx = nearPoint.X - farPoint.X;
            var dy = nearPoint.Y - farPoint.Y;
            if ((dx * dx) + (dy * dy) < 0.01d)
            {
                _cursorTrailGlowPaths[index].Opacity = 0d;
                _cursorTrailCorePaths[index].Opacity = 0d;
                continue;
            }

            _cursorTrailGlowGeometries[index].StartPoint = farPoint;
            _cursorTrailGlowGeometries[index].EndPoint = nearPoint;
            _cursorTrailCoreGeometries[index].StartPoint = farPoint;
            _cursorTrailCoreGeometries[index].EndPoint = nearPoint;

            var taper = Math.Pow(progress, 2.05d);
            var coreWidth = 0.35d + progress * 2.0d;
            _cursorTrailGlowPaths[index].StrokeThickness = coreWidth + 2.4d * progress;
            _cursorTrailCorePaths[index].StrokeThickness = coreWidth;
            _cursorTrailGlowPaths[index].Opacity = 0.17d * taper;
            _cursorTrailCorePaths[index].Opacity = 0.48d * taper;
        }
    }

    private void ClearCursorTrailVisualsOnly()
    {
        foreach (var path in _cursorTrailGlowPaths)
            path.Opacity = 0d;

        foreach (var path in _cursorTrailCorePaths)
            path.Opacity = 0d;
    }

    // All buttons share one lightweight magnetic motion controller.
    private sealed class MagneticButtonState
    {
        public required ScaleTransform Scale { get; init; }
        public required TranslateTransform Translation { get; init; }
        public ScaleTransform? ContentScale { get; init; }
        public SkewTransform? ContentSkew { get; init; }
        public TranslateTransform? ContentTranslation { get; init; }
        public double TargetContentScaleX { get; set; } = 1;
        public double TargetContentScaleY { get; set; } = 1;
        public double TargetContentSkewX { get; set; }
        public double TargetContentSkewY { get; set; }
        public double TargetContentX { get; set; }
        public double TargetContentY { get; set; }
        public double PointerNormalizedX { get; set; }
        public double PointerNormalizedY { get; set; }
        public double TargetScaleX { get; set; } = 1;
        public double TargetScaleY { get; set; } = 1;
        public double TargetX { get; set; }
        public double TargetY { get; set; }
        public bool IsHovered { get; set; }
        public bool IsPressed { get; set; }
    }

    private void MagneticButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            AttachButtonAudio(button);
            AttachMagneticButton(button);
        }
    }

    private bool IsInsideDrawerOverlay(DependencyObject element)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (ReferenceEquals(current, DrawerOverlay))
                return true;

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void AttachButtonAudio(Button button)
    {
        if (!_buttonAudioAttached.Add(button))
            return;

        // Hover remains attached to each button; press sounds are handled once
        // through the bubbling ButtonBase.Click event on the window.
        button.MouseEnter += ButtonAudio_MouseEnter;
    }

    private void ButtonAudio_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Button button && button.IsEnabled)
            _buttonSoundService?.PlayHover();
    }

    private void ButtonAudio_Click(object sender, RoutedEventArgs e)
    {
        if (e.Source is ButtonBase button && button.IsEnabled)
            _buttonSoundService?.PlayPress();
    }

    private void AttachMagneticEffects(DependencyObject parent)
    {
        if (parent is Button button)
        {
            AttachButtonAudio(button);
            AttachMagneticButton(button);
        }
        else if (parent is ComboBox comboBox)
            AttachMagneticComboBox(comboBox);
        else if (parent is Border border &&
                 string.Equals(border.Tag?.ToString(), "MagneticNicknameField", StringComparison.Ordinal))
            AttachMagneticSurface(border);

        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
            AttachMagneticEffects(VisualTreeHelper.GetChild(parent, index));
    }

    private void AttachMagneticButton(Button button)
    {
        if (string.Equals(button.Tag?.ToString(), "NoMagnetic", StringComparison.Ordinal) ||
            _magneticStates.ContainsKey(button))
        {
            return;
        }

        var scale = new ScaleTransform(1, 1);
        var translation = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translation);

        button.RenderTransformOrigin = new Point(0.5, 0.5);
        button.RenderTransform = group;
        button.ApplyTemplate();

        var contentScale = button.Template.FindName("ButtonContentScale", button) as ScaleTransform;
        var contentSkew = button.Template.FindName("ButtonContentSkew", button) as SkewTransform;
        var contentTranslation = button.Template.FindName("ButtonContentTranslation", button) as TranslateTransform;

        var state = new MagneticButtonState
        {
            Scale = scale,
            Translation = translation,
            ContentScale = contentScale,
            ContentSkew = contentSkew,
            ContentTranslation = contentTranslation
        };
        _magneticStates.Add(button, state);

        button.MouseEnter += MagneticButton_MouseEnter;
        button.MouseMove += MagneticButton_MouseMove;
        button.MouseLeave += MagneticButton_MouseLeave;
        button.PreviewMouseLeftButtonDown += MagneticButton_MouseDown;
        button.PreviewMouseLeftButtonUp += MagneticButton_MouseUp;
    }

    private void AttachMagneticSurface(Border surface)
    {
        if (_magneticStates.ContainsKey(surface))
            return;

        var scale = new ScaleTransform(1d, 1d);
        var translation = new TranslateTransform();
        var transform = new TransformGroup();
        transform.Children.Add(scale);
        transform.Children.Add(translation);
        surface.RenderTransformOrigin = new Point(0.5d, 0.5d);
        surface.RenderTransform = transform;

        var state = new MagneticButtonState { Scale = scale, Translation = translation };
        _magneticStates.Add(surface, state);
        surface.MouseEnter += MagneticSurface_MouseEnter;
        surface.MouseMove += MagneticSurface_MouseMove;
        surface.MouseLeave += MagneticSurface_MouseLeave;
        surface.PreviewMouseLeftButtonDown += MagneticSurface_MouseDown;
        surface.PreviewMouseLeftButtonUp += MagneticSurface_MouseUp;
    }

    private void MagneticSurface_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not Border surface || !_magneticStates.TryGetValue(surface, out var state))
            return;

        state.IsHovered = true;
        state.IsPressed = false;
        state.TargetScaleX = 1.012d;
        state.TargetScaleY = 1.035d;
        _movingMagneticStates.Add(state);
        UpdateQuickNicknameSurfaceAppearance(true);
        StartMagneticRenderLoop();
    }

    private void MagneticSurface_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Border surface ||
            !_magneticStates.TryGetValue(surface, out var state) ||
            surface.ActualWidth <= 0d || surface.ActualHeight <= 0d)
            return;

        var point = e.GetPosition(surface);
        var nx = Math.Clamp((point.X / surface.ActualWidth - 0.5d) * 2d, -1d, 1d);
        var ny = Math.Clamp((point.Y / surface.ActualHeight - 0.5d) * 2d, -1d, 1d);
        state.PointerNormalizedX = nx;
        state.PointerNormalizedY = ny;
        state.TargetX = nx * 1.8d;
        state.TargetY = ny;
        state.TargetScaleX = state.IsPressed ? 0.995d : 1.012d + Math.Abs(nx) * 0.004d;
        state.TargetScaleY = state.IsPressed ? 0.995d : 1.035d + Math.Abs(ny) * 0.006d;

        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticSurface_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not Border surface || !_magneticStates.TryGetValue(surface, out var state))
            return;

        state.IsHovered = false;
        state.IsPressed = false;
        ResetMagneticTarget(state);
        _movingMagneticStates.Add(state);
        UpdateQuickNicknameSurfaceAppearance(QuickNicknameBox.IsKeyboardFocusWithin);
        StartMagneticRenderLoop();
    }

    private void MagneticSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border surface || !_magneticStates.TryGetValue(surface, out var state))
            return;

        state.IsPressed = true;
        state.TargetScaleX = 0.995d;
        state.TargetScaleY = 0.995d;
        state.TargetX *= 0.45d;
        state.TargetY *= 0.45d;
        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticSurface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border surface || !_magneticStates.TryGetValue(surface, out var state))
            return;

        state.IsPressed = false;
        state.TargetScaleX = state.IsHovered ? 1.012d : 1d;
        state.TargetScaleY = state.IsHovered ? 1.035d : 1d;
        if (!state.IsHovered)
        {
            state.TargetX = 0d;
            state.TargetY = 0d;
            UpdateQuickNicknameSurfaceAppearance(QuickNicknameBox.IsKeyboardFocusWithin);
        }

        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void UpdateQuickNicknameSurfaceAppearance(bool highlighted)
    {
        if (QuickNicknameSurface is null)
            return;

        var accent = GetEffectiveAccentColor();
        QuickNicknameSurface.BorderBrush = new SolidColorBrush(
            highlighted ? accent : Color.FromRgb(82, 82, 82));
        QuickNicknameSurface.Background = new SolidColorBrush(
            highlighted ? Color.FromRgb(42, 42, 42) : Color.FromRgb(32, 32, 32));

        if (QuickNicknameSurface.Effect is DropShadowEffect glow)
        {
            glow.Color = accent;
            glow.Opacity = highlighted ? 0.48d : 0.08d;
            glow.BlurRadius = highlighted ? 20d : 13d;
        }
    }

    private void AttachMagneticComboBox(ComboBox comboBox)
    {
        if (_magneticStates.ContainsKey(comboBox))
            return;

        var scale = new ScaleTransform(1, 1);
        var translation = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translation);

        comboBox.RenderTransformOrigin = new Point(0.5, 0.5);
        comboBox.RenderTransform = group;

        var state = new MagneticButtonState
        {
            Scale = scale,
            Translation = translation
        };
        _magneticStates.Add(comboBox, state);

        comboBox.MouseEnter += MagneticComboBox_MouseEnter;
        comboBox.MouseMove += MagneticComboBox_MouseMove;
        comboBox.MouseLeave += MagneticComboBox_MouseLeave;
        comboBox.PreviewMouseLeftButtonDown += MagneticComboBox_MouseDown;
        comboBox.PreviewMouseLeftButtonUp += MagneticComboBox_MouseUp;
    }

    private void MagneticComboBox_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not ComboBox comboBox ||
            !_magneticStates.TryGetValue(comboBox, out var state))
            return;

        state.IsHovered = true;
        state.IsPressed = false;
        state.TargetScaleX = comboBox.IsDropDownOpen ? 1.03 : 1.022;
        state.TargetScaleY = comboBox.IsDropDownOpen ? 1.026 : 1.018;
        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticComboBox_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not ComboBox comboBox ||
            !_magneticStates.TryGetValue(comboBox, out var state) ||
            comboBox.ActualWidth <= 0 ||
            comboBox.ActualHeight <= 0)
            return;

        var point = e.GetPosition(comboBox);
        var nx = Math.Clamp((point.X / comboBox.ActualWidth - 0.5) * 2, -1, 1);
        var ny = Math.Clamp((point.Y / comboBox.ActualHeight - 0.5) * 2, -1, 1);

        state.PointerNormalizedX = nx;
        state.PointerNormalizedY = ny;

        var travelX = Math.Clamp(comboBox.ActualWidth * 0.024, 2d, 4.6d);
        var travelY = Math.Clamp(comboBox.ActualHeight * 0.075, 1.5d, 3.2d);
        state.TargetX = nx * travelX;
        state.TargetY = ny * travelY;
        state.TargetScaleX = state.IsPressed ? 0.989 : 1.022 + Math.Abs(nx) * 0.008;
        state.TargetScaleY = state.IsPressed ? 0.989 : 1.018 + Math.Abs(ny) * 0.006;

        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticComboBox_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not ComboBox comboBox ||
            !_magneticStates.TryGetValue(comboBox, out var state))
            return;

        state.IsHovered = false;
        state.IsPressed = false;
        ResetMagneticTarget(state);
        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticComboBox_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ComboBox comboBox ||
            !_magneticStates.TryGetValue(comboBox, out var state))
            return;

        _buttonSoundService?.PlayPress();
        state.IsPressed = true;
        state.TargetScaleX = 0.989;
        state.TargetScaleY = 0.989;
        state.TargetX *= 0.55;
        state.TargetY *= 0.55;
        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticComboBox_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ComboBox comboBox ||
            !_magneticStates.TryGetValue(comboBox, out var state))
            return;

        state.IsPressed = false;
        if (state.IsHovered)
        {
            state.TargetScaleX = comboBox.IsDropDownOpen ? 1.03 : 1.022;
            state.TargetScaleY = comboBox.IsDropDownOpen ? 1.026 : 1.018;
        }
        else
        {
            ResetMagneticTarget(state);
        }

        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not Button button || !_magneticStates.TryGetValue(button, out var state))
            return;

        state.IsHovered = true;
        state.IsPressed = false;
        var insideDrawer = IsInsideDrawerOverlay(button);
        var roundWindowButton = string.Equals(button.Tag?.ToString(), "RoundWindowButton", StringComparison.Ordinal);
        var roundFolderButton = string.Equals(button.Tag?.ToString(), "RoundFolderButton", StringComparison.Ordinal);
        state.TargetScaleX = insideDrawer
            ? 1.014
            : roundWindowButton ? 1.04 : roundFolderButton ? 1.045 : 1.028;
        state.TargetScaleY = insideDrawer
            ? 1.012
            : roundWindowButton ? state.TargetScaleX : roundFolderButton ? 1.04 : 1.023;
        if (insideDrawer || roundWindowButton || roundFolderButton)
        {
            state.TargetX = 0;
            state.TargetY = 0;
            ResetMagneticContentTarget(state);
        }
        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticButton_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Button button ||
            !_magneticStates.TryGetValue(button, out var state) ||
            button.ActualWidth <= 0 ||
            button.ActualHeight <= 0)
            return;

        var point = e.GetPosition(button);
        var nx = Math.Clamp((point.X / button.ActualWidth - 0.5) * 2, -1, 1);
        var ny = Math.Clamp((point.Y / button.ActualHeight - 0.5) * 2, -1, 1);

        var insideDrawer = IsInsideDrawerOverlay(button);
        var roundWindowButton = string.Equals(button.Tag?.ToString(), "RoundWindowButton", StringComparison.Ordinal);
        var roundFolderButton = string.Equals(button.Tag?.ToString(), "RoundFolderButton", StringComparison.Ordinal);

        if (roundWindowButton)
        {
            var uniformScale = state.IsPressed
                ? 0.988
                : 1.04 + Math.Min(Math.Sqrt(nx * nx + ny * ny) * 0.006, 0.012);
            state.TargetScaleX = uniformScale;
            state.TargetScaleY = uniformScale;
            state.TargetX = 0;
            state.TargetY = 0;
            ResetMagneticContentTarget(state);
        }
        else
        {
            var travelX = insideDrawer
                ? Math.Clamp(button.ActualWidth * 0.010, 0.65, 2.2)
                : roundFolderButton
                    ? Math.Clamp(button.ActualWidth * 0.052, 2.5, 5.4)
                    : Math.Clamp(button.ActualWidth * 0.030, 2.2, 7.5);
            var travelY = insideDrawer
                ? Math.Clamp(button.ActualHeight * 0.040, 0.7, 1.8)
                : roundFolderButton
                    ? Math.Clamp(button.ActualHeight * 0.15, 2.2, 5.2)
                    : Math.Clamp(button.ActualHeight * 0.12, 1.8, 4.8);
            state.TargetX = nx * travelX;
            state.TargetY = ny * travelY;
            state.TargetScaleX = insideDrawer
                ? state.IsPressed ? 0.995 : 1.014 + Math.Abs(nx) * 0.004
                : state.IsPressed ? 0.988 : roundFolderButton
                    ? 1.045 + Math.Abs(nx) * 0.012
                    : 1.026 + Math.Abs(nx) * 0.010;
            state.TargetScaleY = insideDrawer
                ? state.IsPressed ? 0.995 : 1.012 + Math.Abs(ny) * 0.004
                : state.IsPressed ? 0.988 : roundFolderButton
                    ? 1.040 + Math.Abs(ny) * 0.010
                    : 1.022 + Math.Abs(ny) * 0.008;
            state.PointerNormalizedX = nx;
            state.PointerNormalizedY = ny;
            if (insideDrawer)
                ResetMagneticContentTarget(state);
            else
                UpdateMagneticContentTarget(state, button, nx, ny, state.IsPressed);
        }

        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticButton_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not Button button || !_magneticStates.TryGetValue(button, out var state))
            return;

        state.IsHovered = false;
        state.IsPressed = false;
        ResetMagneticTarget(state);
        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticButton_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button button || !_magneticStates.TryGetValue(button, out var state))
            return;

        state.IsPressed = true;
        var insideDrawer = IsInsideDrawerOverlay(button);
        var roundWindowButton = string.Equals(button.Tag?.ToString(), "RoundWindowButton", StringComparison.Ordinal);
        if (!roundWindowButton && !insideDrawer)
            UpdateMagneticContentTarget(state, button, state.PointerNormalizedX, state.PointerNormalizedY, pressed: true);
        else
            ResetMagneticContentTarget(state);
        state.TargetScaleX = insideDrawer ? 0.995 : 0.988;
        state.TargetScaleY = insideDrawer ? 0.995 : roundWindowButton ? 0.988 : 0.986;
        if (roundWindowButton)
        {
            state.TargetX = 0;
            state.TargetY = 0;
        }
        else
        {
            var movementRetention = insideDrawer ? 0.28 : 0.55;
            state.TargetX *= movementRetention;
            state.TargetY *= movementRetention;
        }
        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private void MagneticButton_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button button || !_magneticStates.TryGetValue(button, out var state))
            return;

        state.IsPressed = false;
        if (state.IsHovered)
        {
            var insideDrawer = IsInsideDrawerOverlay(button);
            var roundWindowButton = string.Equals(button.Tag?.ToString(), "RoundWindowButton", StringComparison.Ordinal);
            var roundFolderButton = string.Equals(button.Tag?.ToString(), "RoundFolderButton", StringComparison.Ordinal);
            state.TargetScaleX = insideDrawer
                ? 1.014
                : roundWindowButton ? 1.04 : roundFolderButton ? 1.045 : 1.028;
            state.TargetScaleY = insideDrawer
                ? 1.012
                : roundWindowButton ? state.TargetScaleX : roundFolderButton ? 1.04 : 1.023;
            if (insideDrawer || roundWindowButton)
                ResetMagneticContentTarget(state);
            else
                UpdateMagneticContentTarget(state, button, state.PointerNormalizedX, state.PointerNormalizedY, pressed: false);
        }
        else
        {
            ResetMagneticTarget(state);
        }

        _movingMagneticStates.Add(state);
        StartMagneticRenderLoop();
    }

    private static void ResetMagneticTarget(MagneticButtonState state)
    {
        state.TargetScaleX = 1;
        state.TargetScaleY = 1;
        state.TargetX = 0;
        state.TargetY = 0;
        ResetMagneticContentTarget(state);
    }

    private static void ResetMagneticContentTarget(MagneticButtonState state)
    {
        state.TargetContentScaleX = 1;
        state.TargetContentScaleY = 1;
        state.TargetContentSkewX = 0;
        state.TargetContentSkewY = 0;
        state.TargetContentX = 0;
        state.TargetContentY = 0;
    }

    private static void UpdateMagneticContentTarget(
        MagneticButtonState state,
        Button button,
        double nx,
        double ny,
        bool pressed)
    {
        if (state.ContentScale is null)
            return;

        state.TargetContentScaleX = pressed ? 0.994d : 1.008d + Math.Abs(nx) * 0.030d;
        state.TargetContentScaleY = pressed ? 0.994d : 1.006d + Math.Abs(ny) * 0.018d;
        state.TargetContentSkewX = pressed ? 0d : ny * 1.15d;
        state.TargetContentSkewY = pressed ? 0d : nx * 0.90d;
        state.TargetContentX = pressed
            ? 0d
            : nx * Math.Clamp(button.ActualWidth * 0.0105d, 0.65d, 1.25d);
        state.TargetContentY = pressed ? 0d : ny * 0.55d;
    }

    private void StartMagneticRenderLoop()
    {
        if (_renderSubscribed ||
            (_movingMagneticStates.Count == 0 && !_cursorGlowNeedsRendering))
            return;

        _lastRenderingTime = TimeSpan.Zero;
        CompositionTarget.Rendering += MagneticRender;
        _renderSubscribed = true;
    }

    private void MagneticRender(object? sender, EventArgs e)
    {
        var renderingTime = e is RenderingEventArgs args
            ? args.RenderingTime
            : _lastRenderingTime + TimeSpan.FromSeconds(1d / 60d);

        var delta = _lastRenderingTime == TimeSpan.Zero
            ? 1d / 60d
            : Math.Clamp((renderingTime - _lastRenderingTime).TotalSeconds, 1d / 240d, 1d / 30d);
        _lastRenderingTime = renderingTime;

        UpdateCursorGlow(delta);

        var smoothing = 1d - Math.Exp(-delta * 17d);
        _settledMagneticStates.Clear();

        foreach (var state in _movingMagneticStates)
        {
            state.Scale.ScaleX += (state.TargetScaleX - state.Scale.ScaleX) * smoothing;
            state.Scale.ScaleY += (state.TargetScaleY - state.Scale.ScaleY) * smoothing;
            state.Translation.X += (state.TargetX - state.Translation.X) * smoothing;
            state.Translation.Y += (state.TargetY - state.Translation.Y) * smoothing;

            var distance =
                Math.Abs(state.Scale.ScaleX - state.TargetScaleX) +
                Math.Abs(state.Scale.ScaleY - state.TargetScaleY) +
                Math.Abs(state.Translation.X - state.TargetX) +
                Math.Abs(state.Translation.Y - state.TargetY);

            if (state.ContentScale is { } contentScale)
            {
                contentScale.ScaleX += (state.TargetContentScaleX - contentScale.ScaleX) * smoothing;
                contentScale.ScaleY += (state.TargetContentScaleY - contentScale.ScaleY) * smoothing;
                distance += Math.Abs(contentScale.ScaleX - state.TargetContentScaleX);
                distance += Math.Abs(contentScale.ScaleY - state.TargetContentScaleY);
            }

            if (state.ContentSkew is { } contentSkew)
            {
                contentSkew.AngleX += (state.TargetContentSkewX - contentSkew.AngleX) * smoothing;
                contentSkew.AngleY += (state.TargetContentSkewY - contentSkew.AngleY) * smoothing;
                distance += Math.Abs(contentSkew.AngleX - state.TargetContentSkewX) * 0.01d;
                distance += Math.Abs(contentSkew.AngleY - state.TargetContentSkewY) * 0.01d;
            }

            if (state.ContentTranslation is { } contentTranslation)
            {
                contentTranslation.X += (state.TargetContentX - contentTranslation.X) * smoothing;
                contentTranslation.Y += (state.TargetContentY - contentTranslation.Y) * smoothing;
                distance += Math.Abs(contentTranslation.X - state.TargetContentX);
                distance += Math.Abs(contentTranslation.Y - state.TargetContentY);
            }

            if (distance < 0.006)
            {
                state.Scale.ScaleX = state.TargetScaleX;
                state.Scale.ScaleY = state.TargetScaleY;
                state.Translation.X = state.TargetX;
                state.Translation.Y = state.TargetY;
                if (state.ContentScale is { } settledContentScale)
                {
                    settledContentScale.ScaleX = state.TargetContentScaleX;
                    settledContentScale.ScaleY = state.TargetContentScaleY;
                }
                if (state.ContentSkew is { } settledContentSkew)
                {
                    settledContentSkew.AngleX = state.TargetContentSkewX;
                    settledContentSkew.AngleY = state.TargetContentSkewY;
                }
                if (state.ContentTranslation is { } settledContentTranslation)
                {
                    settledContentTranslation.X = state.TargetContentX;
                    settledContentTranslation.Y = state.TargetContentY;
                }
                _settledMagneticStates.Add(state);
            }
        }

        foreach (var state in _settledMagneticStates)
            _movingMagneticStates.Remove(state);
        _settledMagneticStates.Clear();

        if (_movingMagneticStates.Count == 0 && !_cursorGlowNeedsRendering)
        {
            CompositionTarget.Rendering -= MagneticRender;
            _renderSubscribed = false;
        }
    }

    private static void ShowError(string title, Exception exception)
    {
        MessageBox.Show(
            $"{exception.Message}\n\nЕсли ошибка повторяется, сохрани текст ошибки для диагностики.",
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
