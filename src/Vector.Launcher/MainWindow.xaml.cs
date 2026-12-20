using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Vector.Launcher.Models;
using Vector.Launcher.Services;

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
    private readonly Dictionary<Button, MagneticButtonState> _magneticStates = [];
    private readonly HashSet<MagneticButtonState> _movingMagneticStates = [];

    private readonly MinecraftVersionService _versionService = new();
    private readonly ProfileService _profileService = new();
    private readonly MinecraftGameService _gameService = new();
    private readonly SettingsService _settingsService = new();
    private readonly LocalModpackService _modpackService = new();
    private readonly VectorAssistantService _assistantService = new();
    private readonly QwenAgentService _qwenAgent = new();
    private AmbientAudioService? _audioService;

    private LauncherSettings _settings = new();
    private bool _isApplyingSettings;
    private bool _isDrawerOpen;
    private bool _isInstallingProfile;
    private bool _renderSubscribed;
    private string _activeDrawerPage = "Profile";
    private FrameworkElement? _activeDrawerPanel;
    private TimeSpan _lastRenderingTime;

    public MainWindow()
    {
        InitializeComponent();

        GameVersionCombo.ItemsSource = _releaseVersions;
        ModpacksItems.ItemsSource = _localModpacks;

        Closed += (_, _) =>
        {
            if (_renderSubscribed)
                CompositionTarget.Rendering -= MagneticRender;

            _audioService?.Dispose();
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Yield once so WPF can paint the main window before doing any startup work.
        SelectedVersionSummary.Text = "Vector готовится к работе…";
        await System.Windows.Threading.Dispatcher.Yield(
            System.Windows.Threading.DispatcherPriority.Background);

        try
        {
            AttachMagneticEffects(MainRoot);
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось подключить анимации кнопок.", ex);
        }

        // Local settings are loaded first. Network, media and library tasks run independently.
        await LoadSettingsAsync();
        UpdateMainSummary();
        DrawerOverlay.Visibility = Visibility.Collapsed;

        _ = LoadVersionsAsync();
        _ = RefreshModpacksAsync();
        _ = StartAmbientMusicSafelyAsync();
    }

    private async Task StartAmbientMusicSafelyAsync()
    {
        if (!_settings.AmbientMusicEnabled)
            return;

        try
        {
            _audioService ??= new AmbientAudioService();
            await _audioService.SetMusicEnabledAsync(
                true,
                _settings.MusicVolumePercent / 100d);
        }
        catch (Exception ex)
        {
            StartupLog.Write("Не удалось запустить фоновую музыку.", ex);
            if (AppearanceStatusText is not null)
                AppearanceStatusText.Text = "Музыка недоступна, лаунчер продолжает работу.";
        }
    }

    private async Task LoadSettingsAsync()
    {
        _isApplyingSettings = true;

        try
        {
            _settings = await _settingsService.LoadAsync();

            PlayerNicknameBox.Text = _settings.PlayerNickname;
            RamSlider.Value = Math.Clamp(_settings.MaximumRamMb, 1024, 16384);
            BackgroundDimSlider.Value = Math.Clamp(_settings.BackgroundDimPercent, 25, 90);
            FullscreenCheckBox.IsChecked = _settings.IsFullscreen;

            SelectResolution(_settings.GameWidth, _settings.GameHeight);
            SelectLoader(_settings.SelectedLoader);

            AmbientMusicCheckBox.IsChecked = _settings.AmbientMusicEnabled;
            MusicVolumeSlider.Value = Math.Clamp(_settings.MusicVolumePercent, 0, 30);

            WallpaperPathText.Text = string.IsNullOrWhiteSpace(_settings.WallpaperPath)
                ? "Стандартный фон Vector"
                : Path.GetFileName(_settings.WallpaperPath);

            await ApplyWallpaperAsync(_settings.WallpaperPath);
            UpdateRamLabel();
            UpdateResolutionLabel();
            UpdateDimLabel();
            UpdateMusicVolumeLabel();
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

            var selected = _releaseVersions.FirstOrDefault(v =>
                string.Equals(v.Id, _settings.SelectedVersionId, StringComparison.OrdinalIgnoreCase));

            GameVersionCombo.SelectedItem = selected ?? _releaseVersions.FirstOrDefault();

            if (GameVersionCombo.SelectedItem is MinecraftVersion selectedVersion)
            {
                _settings.SelectedVersionId = selectedVersion.Id;
                VersionDescriptionText.Text = $"{_releaseVersions.Count:N0} стабильных релизов в каталоге.";
                UpdateMainSummary();
            }
            else
            {
                VersionDescriptionText.Text = "Каталог версий пуст.";
            }
        }
        catch (HttpRequestException)
        {
            VersionDescriptionText.Text = "Не удалось загрузить версии. Проверь интернет-подключение.";
        }
        catch (TaskCanceledException)
        {
            VersionDescriptionText.Text = "Сервер версий не ответил вовремя.";
        }
        catch (Exception ex)
        {
            VersionDescriptionText.Text = "Ошибка каталога: " + ex.Message;
        }
    }

    private async Task RefreshModpacksAsync()
    {
        try
        {
            var packs = await _modpackService.GetAllAsync();
            _localModpacks.Clear();

            foreach (var pack in packs)
                _localModpacks.Add(pack);

            ModpacksEmptyText.Visibility = _localModpacks.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            SetStatus("Не удалось обновить библиотеку сборок: " + ex.Message);
        }
    }

    // Top navigation opens one focused panel at a time.
    private void TopNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string page)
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

        OpenDrawer(page);
    }

    private void OpenDrawer(string page)
    {
        _isDrawerOpen = true;
        DrawerOverlay.Visibility = Visibility.Visible;

        var panel = GetDrawerPanel(page);
        SetDrawerPageTitle(page);
        SetTopNavigationState(page);

        if (_activeDrawerPanel is not null)
            _activeDrawerPanel.Visibility = Visibility.Collapsed;

        _activeDrawerPage = page;
        _activeDrawerPanel = panel;
        panel.Visibility = Visibility.Visible;
        panel.Opacity = 0;
        SetPanelOffset(panel, 8);

        DrawerBackdrop.Opacity = 0;
        DrawerPanel.Opacity = 0;

        DrawerTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        DrawerTranslate.X = DrawerPanel.ActualWidth > 0
            ? DrawerPanel.ActualWidth + 24
            : 534;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        DrawerTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(470))
            {
                EasingFunction = ease
            });

        DrawerPanel.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(310))
            {
                EasingFunction = ease
            });

        DrawerBackdrop.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0.76, TimeSpan.FromMilliseconds(390))
            {
                EasingFunction = ease
            });

        AnimatePanelIn(panel);
    }

    private void SwitchDrawerPage(string page)
    {
        if (string.Equals(_activeDrawerPage, page, StringComparison.Ordinal))
            return;

        var previous = _activeDrawerPanel;
        var next = GetDrawerPanel(page);

        _activeDrawerPage = page;
        SetDrawerPageTitle(page);
        SetTopNavigationState(page);

        void ShowNextPanel()
        {
            if (!_isDrawerOpen || !string.Equals(_activeDrawerPage, page, StringComparison.Ordinal))
                return;

            if (previous is not null)
                previous.Visibility = Visibility.Collapsed;

            _activeDrawerPanel = next;
            next.Visibility = Visibility.Visible;
            next.Opacity = 0;
            SetPanelOffset(next, 9);
            AnimatePanelIn(next);
        }

        if (previous is null || previous.Visibility != Visibility.Visible)
        {
            ShowNextPanel();
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(135))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };

        fade.Completed += (_, _) => ShowNextPanel();

        previous.BeginAnimation(OpacityProperty, fade);
        GetPanelTransform(previous).BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(-5, TimeSpan.FromMilliseconds(135))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            });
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
        foreach (var button in new[] { TopAiButton, TopPacksButton, TopLookButton, TopProfileButton })
        {
            var selected = string.Equals(button.Tag?.ToString(), page, StringComparison.Ordinal);
            button.Background = selected
                ? new SolidColorBrush(Color.FromRgb(64, 48, 96))
                : new SolidColorBrush(Color.FromRgb(21, 23, 32));
            button.BorderBrush = selected
                ? new SolidColorBrush(Color.FromRgb(142, 108, 221))
                : new SolidColorBrush(Color.FromRgb(44, 45, 58));
        }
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

    private static void AnimatePanelIn(FrameworkElement panel)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        panel.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(285))
            {
                EasingFunction = ease
            });

        GetPanelTransform(panel).BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(345))
            {
                EasingFunction = ease
            });
    }

    private void CloseDrawer_Click(object sender, RoutedEventArgs e) => CloseDrawer();

    private void DrawerBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, DrawerBackdrop))
            CloseDrawer();
    }

    private void CloseDrawer()
    {
        if (!_isDrawerOpen)
            return;

        _isDrawerOpen = false;
        var width = DrawerPanel.ActualWidth > 0 ? DrawerPanel.ActualWidth + 28 : 538;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var slide = new DoubleAnimation(width, TimeSpan.FromMilliseconds(395))
        {
            EasingFunction = ease
        };

        slide.Completed += (_, _) =>
        {
            if (!_isDrawerOpen)
                DrawerOverlay.Visibility = Visibility.Collapsed;
        };

        DrawerTranslate.BeginAnimation(TranslateTransform.XProperty, slide);
        DrawerPanel.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = ease
            });
        DrawerBackdrop.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(320))
            {
                EasingFunction = ease
            });

        SetTopNavigationState(string.Empty);
    }

    private void GameVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GameVersionCombo is null || VersionDescriptionText is null)
            return;

        if (GameVersionCombo.SelectedItem is MinecraftVersion version)
        {
            VersionDescriptionText.Text = $"{version.DisplayType} · {version.DisplayReleaseTime}";
            UpdateMainSummary();
        }
    }

    private void Loader_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LoaderComboBox is null || LoaderDescriptionText is null)
            return;

        var loader = GetSelectedLoader();
        LoaderDescriptionText.Text = loader switch
        {
            "Fabric" => "Лёгкая основа для модов. Для дополнительного FPS можно отдельно добавить Sodium и Lithium.",
            "Forge" => "Большая экосистема модов. Доступность конкретной версии зависит от Forge installer.",
            "NeoForge" => "Современная ветка Forge для поддерживаемых версий Minecraft.",
            "Quilt" => "Альтернативный лёгкий загрузчик, совместимость модов нужно проверять отдельно.",
            _ => "Чистая версия Minecraft без модового загрузчика."
        };

        UpdateMainSummary();
    }

    private string GetSelectedLoader()
    {
        return (LoaderComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Vanilla";
    }

    private void SelectLoader(string? loader)
    {
        var selected = LoaderComboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item =>
                string.Equals(item.Tag?.ToString(), loader, StringComparison.OrdinalIgnoreCase));

        LoaderComboBox.SelectedItem = selected ??
            LoaderComboBox.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }

    private void RamSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RamValueText is not null)
            UpdateRamLabel();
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
    }

    private void UpdateDimLabel()
    {
        if (DimValueText is not null)
            DimValueText.Text = $"{BackgroundDimSlider.Value:0}%";
    }

    private void MusicVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MusicVolumeText is null)
            return;

        UpdateMusicVolumeLabel();
        if (!_isApplyingSettings)
            _audioService?.SetMusicVolume(MusicVolumeSlider.Value / 100d);
    }

    private void UpdateMusicVolumeLabel()
    {
        if (MusicVolumeText is not null)
            MusicVolumeText.Text = $"{MusicVolumeSlider.Value:0}%";
    }

    private async void AmbientMusic_Changed(object sender, RoutedEventArgs e)
    {
        // XAML can raise Checked/Unchecked while InitializeComponent is still
        // constructing controls. Ignore those early events; settings are loaded
        // explicitly after the window is ready.
        if (!IsLoaded ||
            _isApplyingSettings ||
            AmbientMusicCheckBox is null ||
            MusicVolumeSlider is null ||
            AppearanceStatusText is null)
        {
            return;
        }

        _settings.AmbientMusicEnabled = AmbientMusicCheckBox.IsChecked == true;
        _settings.MusicVolumePercent = (int)Math.Round(MusicVolumeSlider.Value);

        try
        {
            if (_settings.AmbientMusicEnabled)
            {
                _audioService ??= new AmbientAudioService();
                await _audioService.SetMusicEnabledAsync(
                    true,
                    _settings.MusicVolumePercent / 100d);
            }
            else if (_audioService is not null)
            {
                await _audioService.SetMusicEnabledAsync(
                    false,
                    _settings.MusicVolumePercent / 100d);
            }

            await _settingsService.SaveAsync(_settings);
            if (AppearanceStatusText is not null)
            {
                AppearanceStatusText.Text = _settings.AmbientMusicEnabled
                    ? "Фоновая музыка включена."
                    : "Фоновая музыка выключена.";
            }
        }
        catch (Exception ex)
        {
            if (AppearanceStatusText is not null)
                AppearanceStatusText.Text = "Не удалось изменить музыку: " + ex.Message;

            StartupLog.Write("Не удалось изменить настройку фоновой музыки.", ex);
        }
    }

    private async Task<bool> SaveProfileSettingsAsync()
    {
        var nickname = PlayerNicknameBox.Text.Trim();
        if (nickname.Length is < 3 or > 16 ||
            nickname.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
        {
            GameSettingsStatusText.Text =
                "Ник: 3–16 символов, только латинские буквы, цифры и подчёркивание.";
            return false;
        }

        if (GameVersionCombo.SelectedItem is not MinecraftVersion version)
        {
            GameSettingsStatusText.Text = "Выбери версию Minecraft.";
            return false;
        }

        var presetIndex = Math.Clamp(
            (int)Math.Round(ResolutionSlider.Value),
            0,
            ResolutionPresets.Length - 1);
        var resolution = ResolutionPresets[presetIndex];

        try
        {
            _settings.PlayerNickname = nickname;
            _settings.SelectedVersionId = version.Id;
            _settings.SelectedLoader = GetSelectedLoader();
            _settings.MaximumRamMb = Math.Clamp(
                (int)Math.Round(RamSlider.Value / 512d) * 512,
                1024,
                16384);
            _settings.GameWidth = resolution.Width;
            _settings.GameHeight = resolution.Height;
            _settings.IsFullscreen = FullscreenCheckBox.IsChecked == true;

            await _settingsService.SaveAsync(_settings);
            UpdateMainSummary();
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
        if (_isInstallingProfile)
            return;

        if (!await SaveProfileSettingsAsync())
            return;

        if (GameVersionCombo.SelectedItem is not MinecraftVersion version)
            return;

        _isInstallingProfile = true;
        ProfileInstallProgressBar.Value = 0;
        ProfileInstallProgressBar.IsIndeterminate = true;
        GameSettingsStatusText.Text = $"Создаю профиль {_settings.SelectedLoader} для Minecraft {version.Id}...";

        try
        {
            var loader = _settings.SelectedLoader;
            var profile = await _profileService.CreateProfileAsync(
                version,
                loader,
                loaderVersion: string.Empty,
                maximumRamMb: _settings.MaximumRamMb);

            var progress = new Progress<GameInstallProgress>(update =>
            {
                GameSettingsStatusText.Text = update.Message;

                if (update.Percentage.HasValue)
                {
                    ProfileInstallProgressBar.IsIndeterminate = false;
                    ProfileInstallProgressBar.Value = update.Percentage.Value;
                }
                else
                {
                    ProfileInstallProgressBar.IsIndeterminate = true;
                }
            });

            var installedId = await _gameService.InstallProfileAsync(profile, progress);
            profile.InstalledVersionId = installedId;
            profile.IsInstalled = true;
            profile.MaximumRamMb = _settings.MaximumRamMb;

            await _profileService.SaveAsync(profile);

            ProfileInstallProgressBar.IsIndeterminate = false;
            ProfileInstallProgressBar.Value = 100;
            GameSettingsStatusText.Text =
                $"{profile.Name} установлен. Игровой запуск пока не подключён.";
        }
        catch (Exception ex)
        {
            ProfileInstallProgressBar.IsIndeterminate = false;
            GameSettingsStatusText.Text =
                "Не удалось установить профиль: " + ex.Message;
        }
        finally
        {
            _isInstallingProfile = false;
        }
    }

    private async void BrowseWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выбери фон Vector",
            Filter = "Изображения PNG/JPG/BMP|*.png;*.jpg;*.jpeg;*.bmp",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var wallpaperDirectory = Path.Combine(appData, "VectorLauncher", "Wallpapers");
            Directory.CreateDirectory(wallpaperDirectory);

            var extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (extension is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
                throw new InvalidDataException("Выбери PNG, JPG или BMP.");

            var destination = Path.Combine(
                wallpaperDirectory,
                $"wallpaper-{Guid.NewGuid():N}{extension}");

            await Task.Run(() => File.Copy(dialog.FileName, destination, overwrite: false));
            await ApplyWallpaperAsync(destination);

            if (WallpaperImage.Source is null)
                throw new InvalidDataException("Изображение не удалось декодировать.");

            _settings.WallpaperPath = destination;
            WallpaperPathText.Text = Path.GetFileName(destination);
            AppearanceStatusText.Text = "Новый фон установлен. Нажми «Сохранить оформление».";
        }
        catch (Exception ex)
        {
            AppearanceStatusText.Text = "Не удалось установить фон: " + ex.Message;
        }
    }

    private void ResetWallpaper_Click(object sender, RoutedEventArgs e)
    {
        WallpaperImage.BeginAnimation(OpacityProperty, null);
        WallpaperImage.Source = null;
        WallpaperImage.Opacity = 0;
        WallpaperPathText.Text = "Стандартный фон Vector";
        _settings.WallpaperPath = string.Empty;
        AppearanceStatusText.Text = "Возвращён стандартный фон. Нажми «Сохранить оформление».";
    }

    private async Task ApplyWallpaperAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            WallpaperImage.Source = null;
            WallpaperImage.Opacity = 0;
            return;
        }

        try
        {
            // Decode and freeze the bitmap on a worker thread. Large wallpaper files
            // must not stall the WPF dispatcher during startup.
            var bitmap = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                image.DecodePixelWidth = 1920;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            });

            WallpaperImage.BeginAnimation(OpacityProperty, null);
            WallpaperImage.Source = bitmap;
            WallpaperImage.Opacity = 0;
            WallpaperImage.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(450))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }
        catch (Exception ex)
        {
            StartupLog.Write($"Не удалось загрузить фон: {path}", ex);
            WallpaperImage.Source = null;
            WallpaperImage.Opacity = 0;

            if (AppearanceStatusText is not null)
                AppearanceStatusText.Text = "Не удалось открыть изображение: " + ex.Message;
        }
    }

    private async void SaveAppearance_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings.WallpaperPath = WallpaperImage.Source is null
                ? string.Empty
                : _settings.WallpaperPath;

            _settings.BackgroundDimPercent = (int)Math.Round(BackgroundDimSlider.Value);
            _settings.AmbientMusicEnabled = AmbientMusicCheckBox.IsChecked == true;
            _settings.MusicVolumePercent = (int)Math.Round(MusicVolumeSlider.Value);

            await _settingsService.SaveAsync(_settings);

            if (_settings.AmbientMusicEnabled)
            {
                _audioService ??= new AmbientAudioService();
                await _audioService.SetMusicEnabledAsync(
                    true,
                    _settings.MusicVolumePercent / 100d);
            }
            else if (_audioService is not null)
            {
                await _audioService.SetMusicEnabledAsync(
                    false,
                    _settings.MusicVolumePercent / 100d);
            }

            AppearanceStatusText.Text = "Оформление сохранено.";
        }
        catch (Exception ex)
        {
            AppearanceStatusText.Text = "Не удалось сохранить: " + ex.Message;
        }
    }

    private async void CreateModpack_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выбери папку с файлами сборки",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var pack = await _modpackService.CreateFromFolderAsync(dialog.FolderName);
            _localModpacks.Insert(0, pack);
            ModpacksEmptyText.Visibility = Visibility.Collapsed;
            SetStatus($"Архив сборки «{pack.Name}» создан.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось создать архив сборки", ex);
        }
    }

    private async void ImportModpack_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Импортировать архив сборки",
            Filter = "ZIP-архивы (*.zip)|*.zip",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var pack = await _modpackService.ImportArchiveAsync(dialog.FileName);
            _localModpacks.Insert(0, pack);
            ModpacksEmptyText.Visibility = Visibility.Collapsed;
            SetStatus($"Архив «{pack.Name}» импортирован.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось импортировать ZIP", ex);
        }
    }

    private async void AskAssistant_Click(object sender, RoutedEventArgs e)
    {
        var prompt = AiQuestionBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
        {
            AiResultText.Text = "Напиши вопрос, и я помогу.";
            return;
        }

        AskAssistantButton.IsEnabled = false;
        AiWorkingText.Text = "Qwen отвечает…";
        AiStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(232, 183, 105));

        try
        {
            AiResultText.Text = await _qwenAgent.AskAsync(prompt);
            AiStatusText.Text = "Qwen обработала запрос и выгрузила модель из памяти.";
            AiStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(92, 207, 159));
        }
        catch (Exception ex)
        {
            AiResultText.Text = _assistantService.Answer(prompt) +
                                Environment.NewLine + Environment.NewLine +
                                "Qwen сейчас недоступна: " + ex.Message +
                                Environment.NewLine +
                                "Установи Ollama и нажми «Скачать модель Qwen», чтобы включить локальную модель.";
            AiStatusText.Text = "Базовый локальный помощник активен. Qwen пока не подключена.";
            AiStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(119, 125, 141));
        }
        finally
        {
            AiWorkingText.Text = string.Empty;
            AskAssistantButton.IsEnabled = true;
        }
    }

    private async void AnalyzeLog_Click(object sender, RoutedEventArgs e)
    {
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

            AskAssistantButton.IsEnabled = false;
            AiWorkingText.Text = "Анализирую журнал…";

            try
            {
                AiResultText.Text = await _qwenAgent.AskAsync(
                    "Проанализируй журнал Minecraft. Найди наиболее вероятную причину сбоя и дай конкретные шаги исправления. Не выдумывай факты.",
                    context);

                AiStatusText.Text = "Журнал обработан локальной моделью Qwen.";
            }
            catch
            {
                AiResultText.Text = _assistantService.Diagnose(context, dialog.FileName) +
                                    Environment.NewLine + Environment.NewLine +
                                    "Для более подробного анализа установи Ollama и модель Qwen.";
            }
        }
        catch (Exception ex)
        {
            ShowError("Не удалось проанализировать журнал", ex);
        }
        finally
        {
            AskAssistantButton.IsEnabled = true;
            AiWorkingText.Text = string.Empty;
        }
    }

    private async void InstallQwen_Click(object sender, RoutedEventArgs e)
    {
        AiStatusText.Text = "Подготовка загрузки модели…";
        AiStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(232, 183, 105));

        try
        {
            var progress = new Progress<string>(message => AiStatusText.Text = message);
            await _qwenAgent.InstallModelAsync(progress);

            AiStatusText.Text = "Qwen установлена. Она будет запускаться только по твоему запросу.";
            AiStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(92, 207, 159));
        }
        catch (Exception ex)
        {
            AiStatusText.Text = ex.Message;
            AiStatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(218, 112, 112));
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
        }
        catch (Exception ex)
        {
            AiStatusText.Text = "Не удалось открыть сайт Ollama: " + ex.Message;
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        SetStatus("Игровой запуск пока не подключён. Локальный никнейм не является игровой сессией Minecraft.");
        MessageBox.Show(
            "Профили и игровые файлы можно подготовить, но запуск Minecraft пока отключён. Локальный никнейм не заменяет поддерживаемую игровую авторизацию.",
            "Vector — запуск игры",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void UpdateMainSummary()
    {
        if (GameVersionCombo is null || SelectedVersionSummary is null)
            return;

        var version = GameVersionCombo.SelectedItem as MinecraftVersion;
        var nickname = string.IsNullOrWhiteSpace(PlayerNicknameBox.Text)
            ? "VectorPlayer"
            : PlayerNicknameBox.Text.Trim();
        var loader = GetSelectedLoader();

        SelectedVersionSummary.Text = version is null
            ? $"{loader} · {nickname}"
            : $"{version.Id} · {loader} · {nickname}";
    }

    private void SetStatus(string message)
    {
        SelectedVersionSummary.ToolTip = message;
    }

    private void WindowDrag_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    // Lightweight spring animation: only moving buttons are updated per frame.
    private sealed class MagneticButtonState
    {
        public required ScaleTransform Scale { get; init; }
        public required SkewTransform Skew { get; init; }
        public required TranslateTransform Translation { get; init; }

        public double TargetScaleX { get; set; } = 1;
        public double TargetScaleY { get; set; } = 1;
        public double TargetSkewX { get; set; }
        public double TargetSkewY { get; set; }
        public double TargetX { get; set; }
        public double TargetY { get; set; }

        public double VelocityScaleX { get; set; }
        public double VelocityScaleY { get; set; }
        public double VelocitySkewX { get; set; }
        public double VelocitySkewY { get; set; }
        public double VelocityX { get; set; }
        public double VelocityY { get; set; }

        public bool IsHovered { get; set; }
        public bool IsPressed { get; set; }
    }

    private void AttachMagneticEffects(DependencyObject parent)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button button && !_magneticStates.ContainsKey(button))
            {
                var scale = new ScaleTransform(1, 1);
                var skew = new SkewTransform(0, 0);
                var translation = new TranslateTransform(0, 0);
                var group = new TransformGroup();
                group.Children.Add(scale);
                group.Children.Add(skew);
                group.Children.Add(translation);

                button.RenderTransformOrigin = new Point(0.5, 0.5);
                button.RenderTransform = group;

                var state = new MagneticButtonState
                {
                    Scale = scale,
                    Skew = skew,
                    Translation = translation
                };
                _magneticStates.Add(button, state);

                button.MouseEnter += MagneticButton_MouseEnter;
                button.MouseMove += MagneticButton_MouseMove;
                button.MouseLeave += MagneticButton_MouseLeave;
                button.PreviewMouseLeftButtonDown += MagneticButton_MouseDown;
                button.PreviewMouseLeftButtonUp += MagneticButton_MouseUp;
                button.Click += (_, _) => _audioService?.PlayClick();
            }

            AttachMagneticEffects(child);
        }
    }

    private void MagneticButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not Button button || !_magneticStates.TryGetValue(button, out var state))
            return;

        state.IsHovered = true;
        state.IsPressed = false;
        state.TargetScaleX = 1.055;
        state.TargetScaleY = 1.018;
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

        // Smaller controls move less; wide pill buttons get a stronger magnetic pull.
        var travelX = Math.Clamp(button.ActualWidth * 0.055, 3.5, 9.5);
        var travelY = Math.Clamp(button.ActualHeight * 0.12, 2.5, 6.5);

        state.TargetX = nx * travelX;
        state.TargetY = ny * travelY;
        state.TargetScaleX = state.IsPressed ? 0.975 : 1.045 + Math.Abs(nx) * 0.028;
        state.TargetScaleY = state.IsPressed ? 0.965 : 1.012 + Math.Abs(ny) * 0.018;
        state.TargetSkewX = ny * 2.2;
        state.TargetSkewY = -nx * 2.2;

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
        state.TargetScaleX = 0.975;
        state.TargetScaleY = 0.965;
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
            state.TargetScaleX = 1.055;
            state.TargetScaleY = 1.018;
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
        state.TargetSkewX = 0;
        state.TargetSkewY = 0;
        state.TargetX = 0;
        state.TargetY = 0;
    }

    private void StartMagneticRenderLoop()
    {
        if (_renderSubscribed || _movingMagneticStates.Count == 0)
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
        var settled = new List<MagneticButtonState>();

        // Only actively moving buttons are processed. Idle controls use no frame loop.
        foreach (var state in _movingMagneticStates)
        {
            var scaleX = state.Scale.ScaleX;
            var velocityScaleX = state.VelocityScaleX;
            SpringStep(ref scaleX, ref velocityScaleX, state.TargetScaleX, delta);
            state.Scale.ScaleX = scaleX;
            state.VelocityScaleX = velocityScaleX;

            var scaleY = state.Scale.ScaleY;
            var velocityScaleY = state.VelocityScaleY;
            SpringStep(ref scaleY, ref velocityScaleY, state.TargetScaleY, delta);
            state.Scale.ScaleY = scaleY;
            state.VelocityScaleY = velocityScaleY;

            var skewX = state.Skew.AngleX;
            var velocitySkewX = state.VelocitySkewX;
            SpringStep(ref skewX, ref velocitySkewX, state.TargetSkewX, delta);
            state.Skew.AngleX = skewX;
            state.VelocitySkewX = velocitySkewX;

            var skewY = state.Skew.AngleY;
            var velocitySkewY = state.VelocitySkewY;
            SpringStep(ref skewY, ref velocitySkewY, state.TargetSkewY, delta);
            state.Skew.AngleY = skewY;
            state.VelocitySkewY = velocitySkewY;

            var translateX = state.Translation.X;
            var velocityX = state.VelocityX;
            SpringStep(ref translateX, ref velocityX, state.TargetX, delta);
            state.Translation.X = translateX;
            state.VelocityX = velocityX;

            var translateY = state.Translation.Y;
            var velocityY = state.VelocityY;
            SpringStep(ref translateY, ref velocityY, state.TargetY, delta);
            state.Translation.Y = translateY;
            state.VelocityY = velocityY;

            var distance =
                Math.Abs(state.Scale.ScaleX - state.TargetScaleX) +
                Math.Abs(state.Scale.ScaleY - state.TargetScaleY) +
                Math.Abs(state.Skew.AngleX - state.TargetSkewX) +
                Math.Abs(state.Skew.AngleY - state.TargetSkewY) +
                Math.Abs(state.Translation.X - state.TargetX) +
                Math.Abs(state.Translation.Y - state.TargetY);

            var speed =
                Math.Abs(state.VelocityScaleX) +
                Math.Abs(state.VelocityScaleY) +
                Math.Abs(state.VelocitySkewX) +
                Math.Abs(state.VelocitySkewY) +
                Math.Abs(state.VelocityX) +
                Math.Abs(state.VelocityY);

            if (distance < 0.012 && speed < 0.08)
            {
                state.Scale.ScaleX = state.TargetScaleX;
                state.Scale.ScaleY = state.TargetScaleY;
                state.Skew.AngleX = state.TargetSkewX;
                state.Skew.AngleY = state.TargetSkewY;
                state.Translation.X = state.TargetX;
                state.Translation.Y = state.TargetY;
                state.VelocityScaleX = 0;
                state.VelocityScaleY = 0;
                state.VelocitySkewX = 0;
                state.VelocitySkewY = 0;
                state.VelocityX = 0;
                state.VelocityY = 0;
                settled.Add(state);
            }
        }

        foreach (var state in settled)
            _movingMagneticStates.Remove(state);

        if (_movingMagneticStates.Count == 0)
        {
            CompositionTarget.Rendering -= MagneticRender;
            _renderSubscribed = false;
        }
    }

    private static void SpringStep(ref double value, ref double velocity, double target, double delta)
    {
        // Critically damped spring: fast response, soft return, no abrupt snap.
        const double stiffness = 280;
        const double damping = 32;
        var acceleration = (target - value) * stiffness - velocity * damping;
        velocity += acceleration * delta;
        value += velocity * delta;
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
