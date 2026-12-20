using System.Collections.ObjectModel;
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
    private readonly ObservableCollection<MinecraftVersion> _releaseVersions = [];
    private readonly ObservableCollection<LocalModpack> _localModpacks = [];
    private readonly MinecraftVersionService _versionService = new();
    private readonly ProfileService _profileService = new();
    private readonly SettingsService _settingsService = new();
    private readonly LocalModpackService _modpackService = new();
    private readonly VectorAssistantService _assistantService = new();

    private LauncherSettings _settings = new();
    private bool _isDrawerOpen;
    private bool _isApplyingSettings;
    private string _activeDrawerTab = "Game";

    public MainWindow()
    {
        InitializeComponent();
        GameVersionCombo.ItemsSource = _releaseVersions;
        ModpacksItems.ItemsSource = _localModpacks;
        AttachMagneticEffects(this);
        ShowDrawerTab("Game", animate: false);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadSettingsAsync();
        await LoadVersionsAsync();
        await RefreshModpacksAsync();
        UpdateMainSummary();
        DrawerOverlay.Visibility = Visibility.Collapsed;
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
            WallpaperPathText.Text = string.IsNullOrWhiteSpace(_settings.WallpaperPath)
                ? "Стандартный фон Vector"
                : _settings.WallpaperPath;

            ApplyWallpaper(_settings.WallpaperPath);
            UpdateRamLabel();
            UpdateDimLabel();
        }
        catch (Exception ex)
        {
            SetStatus("Не удалось загрузить часть настроек: " + ex.Message);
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
            {
                _releaseVersions.Add(version);
            }

            var savedVersion = _releaseVersions.FirstOrDefault(v =>
                string.Equals(v.Id, _settings.SelectedVersionId, StringComparison.OrdinalIgnoreCase));

            GameVersionCombo.SelectedItem = savedVersion ?? _releaseVersions.FirstOrDefault();

            if (GameVersionCombo.SelectedItem is MinecraftVersion selected)
            {
                _settings.SelectedVersionId = selected.Id;
                GameSettingsStatusText.Text = $"{_releaseVersions.Count:N0} релизных версий загружено.";
            }
            else
            {
                GameSettingsStatusText.Text = "Каталог версий пуст.";
            }
        }
        catch (HttpRequestException)
        {
            GameSettingsStatusText.Text = "Не удалось загрузить версии. Проверь интернет и повтори запуск.";
        }
        catch (TaskCanceledException)
        {
            GameSettingsStatusText.Text = "Сервер версий не ответил вовремя.";
        }
        catch (Exception ex)
        {
            GameSettingsStatusText.Text = "Ошибка каталога: " + ex.Message;
        }
    }

    private async Task RefreshModpacksAsync()
    {
        try
        {
            var packs = await _modpackService.GetAllAsync();
            _localModpacks.Clear();
            foreach (var pack in packs)
            {
                _localModpacks.Add(pack);
            }

            ModpacksEmptyText.Visibility = _localModpacks.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            SetStatus("Не удалось обновить библиотеку сборок: " + ex.Message);
        }
    }

    private void ToggleDrawer_Click(object sender, RoutedEventArgs e)
    {
        if (_isDrawerOpen)
            CloseDrawer();
        else
            OpenDrawer();
    }

    private void OpenDrawer()
    {
        _isDrawerOpen = true;
        DrawerOverlay.Visibility = Visibility.Visible;
        ShowDrawerTab(_activeDrawerTab, animate: false);

        DrawerBackdrop.Opacity = 0;
        DrawerPanel.Opacity = 0;
        DrawerTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        DrawerTranslate.X = DrawerPanel.ActualWidth > 0 ? DrawerPanel.ActualWidth + 26 : 500;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DrawerTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
        DrawerPanel.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        DrawerBackdrop.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0.72, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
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
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        DrawerTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(DrawerPanel.ActualWidth + 30, TimeSpan.FromMilliseconds(270))
            {
                EasingFunction = ease
            });
        DrawerPanel.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(210)));
        DrawerBackdrop.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)));

        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(280)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_isDrawerOpen)
                DrawerOverlay.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }

    private void DrawerTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string tab)
            ShowDrawerTab(tab, animate: true);
    }

    private void ShowDrawerTab(string tab, bool animate)
    {
        _activeDrawerTab = tab;
        var panels = new Dictionary<string, UIElement>
        {
            ["Game"] = GameSettingsPanel,
            ["Look"] = LookSettingsPanel,
            ["Packs"] = PacksPanel,
            ["AI"] = AiPanel
        };

        if (!panels.TryGetValue(tab, out var nextPanel))
            nextPanel = GameSettingsPanel;

        foreach (var panel in panels.Values)
            panel.Visibility = Visibility.Collapsed;

        nextPanel.Visibility = Visibility.Visible;
        nextPanel.Opacity = animate ? 0 : 1;

        var activeBrush = new SolidColorBrush(Color.FromRgb(67, 51, 101));
        var inactiveBrush = new SolidColorBrush(Color.FromRgb(21, 23, 32));
        foreach (var button in DrawerTabsPanel.Children.OfType<Button>())
        {
            var selected = string.Equals(button.Tag?.ToString(), tab, StringComparison.Ordinal);
            button.Background = selected ? activeBrush : inactiveBrush;
            button.BorderBrush = selected
                ? new SolidColorBrush(Color.FromRgb(142, 108, 221))
                : new SolidColorBrush(Color.FromRgb(44, 45, 58));
            button.Foreground = selected ? Brushes.White : new SolidColorBrush(Color.FromRgb(176, 174, 188));
        }

        if (!animate)
            return;

        var transform = nextPanel.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform();
            nextPanel.RenderTransform = transform;
        }

        transform.Y = 10;
        nextPanel.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        transform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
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

        var mb = (int)Math.Round(RamSlider.Value / 512d) * 512;
        RamValueText.Text = mb >= 1024
            ? $"{mb / 1024d:0.#} ГБ"
            : $"{mb} МБ";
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

    private void SelectResolution(int width, int height)
    {
        var tag = $"{width}x{height}";
        var item = ScreenResolutionCombo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(x => string.Equals(x.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase));

        ScreenResolutionCombo.SelectedItem = item ??
            ScreenResolutionCombo.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(x => x.Tag?.ToString() == "1280x720");
    }

    private async void SaveGameSettings_Click(object sender, RoutedEventArgs e)
    {
        var nickname = PlayerNicknameBox.Text.Trim();
        if (nickname.Length is < 3 or > 16 ||
            nickname.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
        {
            GameSettingsStatusText.Text =
                "Ник: 3–16 символов, только латинские буквы, цифры и подчёркивание.";
            return;
        }

        if (GameVersionCombo.SelectedItem is not MinecraftVersion version)
        {
            GameSettingsStatusText.Text = "Выбери версию Minecraft из списка.";
            return;
        }

        if (ScreenResolutionCombo.SelectedItem is not ComboBoxItem resolution ||
            !TryParseResolution(resolution.Tag?.ToString(), out var width, out var height))
        {
            GameSettingsStatusText.Text = "Выбери разрешение из списка.";
            return;
        }

        try
        {
            _settings.PlayerNickname = nickname;
            _settings.SelectedVersionId = version.Id;
            _settings.MaximumRamMb = Math.Clamp(
                (int)Math.Round(RamSlider.Value / 512d) * 512, 1024, 16384);
            _settings.GameWidth = width;
            _settings.GameHeight = height;
            _settings.IsFullscreen = FullscreenCheckBox.IsChecked == true;

            await _settingsService.SaveAsync(_settings);
            UpdateMainSummary();
            GameSettingsStatusText.Text = "Настройки сохранены на этом компьютере.";
            SetStatus($"Сохранено: Minecraft {version.Id}, {_settings.MaximumRamMb / 1024d:0.#} ГБ.");
        }
        catch (Exception ex)
        {
            GameSettingsStatusText.Text = "Не удалось сохранить: " + ex.Message;
        }
    }

    private static bool TryParseResolution(string? value, out int width, out int height)
    {
        width = 0;
        height = 0;
        var parts = value?.Split('x');
        return parts is { Length: 2 } &&
               int.TryParse(parts[0], out width) &&
               int.TryParse(parts[1], out height) &&
               width is >= 640 and <= 7680 &&
               height is >= 480 and <= 4320;
    }

    private async void CreateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (GameVersionCombo.SelectedItem is not MinecraftVersion version)
        {
            GameSettingsStatusText.Text = "Сначала выбери версию Minecraft.";
            return;
        }

        try
        {
            _settings.MaximumRamMb = Math.Clamp((int)Math.Round(RamSlider.Value / 512d) * 512, 1024, 16384);
            _settings.SelectedVersionId = version.Id;
            _settings.IsFullscreen = FullscreenCheckBox.IsChecked == true;

            if (ScreenResolutionCombo.SelectedItem is ComboBoxItem resolution &&
                TryParseResolution(resolution.Tag?.ToString(), out var width, out var height))
            {
                _settings.GameWidth = width;
                _settings.GameHeight = height;
            }

            await _settingsService.SaveAsync(_settings);
            var profile = await _profileService.CreateVanillaProfileAsync(version, _settings.MaximumRamMb);
            GameSettingsStatusText.Text = $"Создан профиль «{profile.Name}». Настройки версии, памяти и разрешения сохранены.";
            UpdateMainSummary();
            SetStatus($"Создан профиль Minecraft {version.Id}.");
        }
        catch (Exception ex)
        {
            GameSettingsStatusText.Text = "Не удалось создать профиль: " + ex.Message;
        }
    }

    private void BrowseWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выбери фон Vector",
            Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.webp|Все файлы|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        ApplyWallpaper(dialog.FileName);
        WallpaperPathText.Text = dialog.FileName;
        _settings.WallpaperPath = dialog.FileName;
        AppearanceStatusText.Text = "Фон выбран. Нажми «Сохранить оформление».";
    }

    private void ResetWallpaper_Click(object sender, RoutedEventArgs e)
    {
        WallpaperImage.Source = null;
        WallpaperImage.Opacity = 0;
        WallpaperPathText.Text = "Стандартный фон Vector";
        _settings.WallpaperPath = string.Empty;
        AppearanceStatusText.Text = "Возвращён стандартный фон. Нажми «Сохранить оформление».";
    }

    private void ApplyWallpaper(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            WallpaperImage.Source = null;
            WallpaperImage.Opacity = 0;
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            bitmap.DecodePixelWidth = 1920;
            bitmap.EndInit();
            bitmap.Freeze();

            WallpaperImage.Source = bitmap;
            WallpaperImage.Opacity = 1;
        }
        catch (Exception ex)
        {
            WallpaperImage.Source = null;
            WallpaperImage.Opacity = 0;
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
            await _settingsService.SaveAsync(_settings);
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

    private void AskAssistant_Click(object sender, RoutedEventArgs e)
    {
        AiResultText.Text = _assistantService.Answer(AiQuestionBox.Text);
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
            AiResultText.Text = _assistantService.Diagnose(logText, dialog.FileName);
        }
        catch (Exception ex)
        {
            ShowError("Не удалось проанализировать журнал", ex);
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        SetStatus("Игровой запуск пока не подключён. Локальный никнейм не является игровой сессией Minecraft.");
        MessageBox.Show(
            "Настройки версии и профиля уже сохраняются, но игровой запуск пока отключён. Локальный никнейм не заменяет поддерживаемую игровую авторизацию.",
            "Vector — запуск игры",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void UpdateMainSummary()
    {
        var version = GameVersionCombo.SelectedItem as MinecraftVersion;
        var nickname = string.IsNullOrWhiteSpace(_settings.PlayerNickname)
            ? "VectorPlayer"
            : _settings.PlayerNickname;
        SelectedVersionSummary.Text = version is null
            ? nickname
            : $"{version.Id}   ·   {nickname}";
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

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void AttachMagneticEffects(DependencyObject parent)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is Button button)
            {
                button.MouseEnter += MagneticButton_MouseEnter;
                button.MouseMove += MagneticButton_MouseMove;
                button.MouseLeave += MagneticButton_MouseLeave;
                button.PreviewMouseLeftButtonDown += MagneticButton_MouseDown;
                button.PreviewMouseLeftButtonUp += MagneticButton_MouseUp;
                EnsureButtonTransform(button);
            }

            AttachMagneticEffects(child);
        }
    }

    private static TransformGroup EnsureButtonTransform(Button button)
    {
        if (button.RenderTransform is TransformGroup group &&
            group.Children.Count >= 2 &&
            group.Children[0] is ScaleTransform &&
            group.Children[1] is TranslateTransform)
            return group;

        group = new TransformGroup();
        group.Children.Add(new ScaleTransform(1, 1));
        group.Children.Add(new TranslateTransform(0, 0));
        button.RenderTransformOrigin = new Point(0.5, 0.5);
        button.RenderTransform = group;
        return group;
    }

    private static void AnimateValue(
        Animatable target,
        DependencyProperty property,
        double value,
        int milliseconds,
        IEasingFunction? easing = null)
    {
        target.BeginAnimation(property, new DoubleAnimation(value, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = easing ?? new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private void MagneticButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not Button button)
            return;

        var group = EnsureButtonTransform(button);
        var scale = (ScaleTransform)group.Children[0];
        AnimateValue(scale, ScaleTransform.ScaleXProperty, 1.035, 150,
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 });
        AnimateValue(scale, ScaleTransform.ScaleYProperty, 1.035, 150,
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 });
    }

    private void MagneticButton_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Button button || button.ActualWidth <= 0 || button.ActualHeight <= 0)
            return;

        var point = e.GetPosition(button);
        var tx = Math.Clamp((point.X / button.ActualWidth - 0.5) * 7, -3.5, 3.5);
        var ty = Math.Clamp((point.Y / button.ActualHeight - 0.5) * 7, -3.5, 3.5);
        var group = EnsureButtonTransform(button);
        var translation = (TranslateTransform)group.Children[1];

        AnimateValue(translation, TranslateTransform.XProperty, tx, 110);
        AnimateValue(translation, TranslateTransform.YProperty, ty, 110);
    }

    private void MagneticButton_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not Button button)
            return;

        var group = EnsureButtonTransform(button);
        var scale = (ScaleTransform)group.Children[0];
        var translation = (TranslateTransform)group.Children[1];
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.18 };

        AnimateValue(scale, ScaleTransform.ScaleXProperty, 1, 230, spring);
        AnimateValue(scale, ScaleTransform.ScaleYProperty, 1, 230, spring);
        AnimateValue(translation, TranslateTransform.XProperty, 0, 240, spring);
        AnimateValue(translation, TranslateTransform.YProperty, 0, 240, spring);
    }

    private void MagneticButton_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button button)
            return;
        var scale = (ScaleTransform)EnsureButtonTransform(button).Children[0];
        AnimateValue(scale, ScaleTransform.ScaleXProperty, 0.975, 75);
        AnimateValue(scale, ScaleTransform.ScaleYProperty, 0.975, 75);
    }

    private void MagneticButton_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button button)
            return;
        var scale = (ScaleTransform)EnsureButtonTransform(button).Children[0];
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 };
        AnimateValue(scale, ScaleTransform.ScaleXProperty, 1.035, 180, spring);
        AnimateValue(scale, ScaleTransform.ScaleYProperty, 1.035, 180, spring);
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
