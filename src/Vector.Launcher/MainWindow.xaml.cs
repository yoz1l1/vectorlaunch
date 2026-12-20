using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using Vector.Launcher.Models;
using Vector.Launcher.Services;

namespace Vector.Launcher;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<MinecraftVersion> _allVersions = [];
    private readonly ObservableCollection<MinecraftVersion> _visibleVersions = [];
    private readonly ObservableCollection<LauncherProfile> _profiles = [];

    private readonly MinecraftVersionService _versionService = new();
    private readonly ProfileService _profileService = new();
    private readonly MinecraftGameService _gameService = new();
    private readonly SettingsService _settingsService = new();
    private readonly LocalModpackService _modpackService = new();
    private readonly VectorAssistantService _assistantService = new();
    private readonly ObservableCollection<LocalModpack> _localModpacks = [];

    private LauncherSettings _settings = new();
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();

        VersionsGrid.ItemsSource = _visibleVersions;
        ProfilesGrid.ItemsSource = _profiles;
        ModpacksGrid.ItemsSource = _localModpacks;

        AddActivity("Vector запущен.");
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadSettingsAsync();
        await RefreshProfilesAsync();
        await RefreshModpacksAsync();
        await LoadVersionsAsync();
    }

    private void Navigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key)
        {
            return;
        }

        ShowPage(key);
    }

    private void ShowPage(string key)
    {
        HomeDashboard.Visibility = key == "Home" ? Visibility.Visible : Visibility.Collapsed;
        ProfilesPanel.Visibility = key == "Profiles" ? Visibility.Visible : Visibility.Collapsed;
        VersionsPanel.Visibility = key == "Versions" ? Visibility.Visible : Visibility.Collapsed;
        ModpacksPanel.Visibility = key == "Modpacks" ? Visibility.Visible : Visibility.Collapsed;
        DownloadsPanel.Visibility = key == "Downloads" ? Visibility.Visible : Visibility.Collapsed;
        AiPanel.Visibility = key == "AI" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = key == "Settings" ? Visibility.Visible : Visibility.Collapsed;

        (PageTitle.Text, PageSubtitle.Text) = key switch
        {
            "Home" => ("Главная", "Твоя игровая библиотека начинается здесь"),
            "Profiles" => ("Игровые профили", "Твои версии Minecraft и отдельные игровые папки"),
            "Versions" => ("Версии Minecraft", "Официальный каталог версий Mojang"),
            "Modpacks" => ("Сборки сообщества", "Локальная библиотека и подготовка архивов"),
            "Downloads" => ("Загрузки", "Состояние установки и игровых файлов"),
            "AI" => ("Vector AI", "Локальные подсказки и диагностика журналов"),
            "Settings" => ("Настройки", "Производительность и параметры запуска"),
            _ => ("Vector", "Minecraft Launcher")
        };

        StatusText.Text = key switch
        {
            "Profiles" => $"{_profiles.Count} игровых профилей",
            "Versions" => _allVersions.Count == 0 ? "Каталог ещё не загружен" : $"{_allVersions.Count:N0} версий в каталоге",
            "Downloads" => "Состояние игровых загрузок",
            _ => "Vector готов к работе"
        };
    }

    private void OpenVersions_Click(object sender, RoutedEventArgs e)
    {
        ShowPage("Versions");
    }

    private async Task LoadSettingsAsync()
    {
        try
        {
            _settings = await _settingsService.LoadAsync();
            SelectRamSetting(_settings.MaximumRamMb);
            PlayerNicknameBox.Text = _settings.PlayerNickname;
            PlayerNicknameText.Text = _settings.PlayerNickname;
            WelcomeText.Text = $"Добро пожаловать, {_settings.PlayerNickname}";
        }
        catch (Exception ex)
        {
            AddActivity($"Не удалось загрузить настройки: {ex.Message}");
        }
    }

    private void SelectRamSetting(int maximumRamMb)
    {
        foreach (var item in MaxRamComboBox.Items.OfType<ComboBoxItem>())
        {
            if (int.TryParse(item.Tag?.ToString(), out var value) && value == maximumRamMb)
            {
                MaxRamComboBox.SelectedItem = item;
                return;
            }
        }

        MaxRamComboBox.SelectedIndex = 1;
    }

    private async void CreateModpack_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Выбери папку с файлами сборки", Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            SetBusy(true, "Создаю архив сборки...");
            var pack = await _modpackService.CreateFromFolderAsync(dialog.FolderName);
            _localModpacks.Insert(0, pack);
            AddActivity($"Создан локальный архив: {pack.Name}.");
            StatusText.Text = $"Сборка сохранена: {pack.Name}";
        }
        catch (Exception ex) { ShowError("Не удалось создать архив сборки", ex); }
        finally { SetBusy(false); }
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
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            SetBusy(true, "Импортирую архив...");
            var pack = await _modpackService.ImportArchiveAsync(dialog.FileName);
            _localModpacks.Insert(0, pack);
            AddActivity($"Импортирован архив сборки: {pack.Name}.");
            StatusText.Text = $"Архив импортирован: {pack.Name}";
        }
        catch (Exception ex) { ShowError("Не удалось импортировать ZIP", ex); }
        finally { SetBusy(false); }
    }

    private async void RefreshModpacks_Click(object sender, RoutedEventArgs e) => await RefreshModpacksAsync();

    private async Task RefreshModpacksAsync()
    {
        try
        {
            var packs = await _modpackService.GetAllAsync();
            _localModpacks.Clear();
            foreach (var pack in packs) _localModpacks.Add(pack);
        }
        catch (Exception ex) { ShowError("Не удалось загрузить локальную библиотеку сборок", ex); }
    }

    private void AskAssistant_Click(object sender, RoutedEventArgs e)
    {
        AiResultText.Text = _assistantService.Answer(AiQuestionBox.Text);
        AddActivity("Использован локальный помощник Vector AI.");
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
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > 20L * 1024L * 1024L)
                throw new InvalidDataException("Файл больше 20 МБ. Выбери отдельный журнал поменьше.");
            SetBusy(true, "Анализирую журнал локально...");
            var logText = await File.ReadAllTextAsync(dialog.FileName);
            AiResultText.Text = _assistantService.Diagnose(logText, dialog.FileName);
            AddActivity($"Локально проанализирован файл: {Path.GetFileName(dialog.FileName)}.");
            StatusText.Text = "Анализ журнала завершён.";
            ShowPage("AI");
        }
        catch (Exception ex) { ShowError("Не удалось проанализировать журнал", ex); }
        finally { SetBusy(false); }
    }

    private async void LoadVersions_Click(object sender, RoutedEventArgs e)
    {
        await LoadVersionsAsync();
    }

    private async Task LoadVersionsAsync()
    {
        LoadVersionsButton.IsEnabled = false;
        VersionCountText.Text = "Загружаю список...";
        StatusText.Text = "Получение официального списка версий Minecraft...";

        try
        {
            var versions = await _versionService.GetVersionsAsync();
            _allVersions.Clear();

            foreach (var version in versions)
            {
                _allVersions.Add(version);
            }

            ApplyVersionFilters();
            HomeVersionCountText.Text = $"{_allVersions.Count:N0} версий Minecraft";
            StatusText.Text = $"Каталог обновлён: {_allVersions.Count:N0} версий";
            AddActivity($"Загружен каталог Minecraft: {_allVersions.Count:N0} версий.");
        }
        catch (HttpRequestException ex)
        {
            VersionCountText.Text = "Не удалось загрузить список";
            StatusText.Text = "Ошибка соединения с сервером Minecraft";
            AddActivity("Не удалось загрузить каталог Minecraft.");
            MessageBox.Show(
                "Не удалось получить каталог версий Minecraft. Проверь интернет-подключение.\n\n" + ex.Message,
                "Vector — ошибка загрузки",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (TaskCanceledException)
        {
            VersionCountText.Text = "Превышено время ожидания";
            StatusText.Text = "Сервер Minecraft не ответил вовремя";
            MessageBox.Show(
                "Сервер версий Minecraft не ответил вовремя. Попробуй ещё раз.",
                "Vector — тайм-аут",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            VersionCountText.Text = "Ошибка обработки списка";
            StatusText.Text = "Не удалось обработать список версий";
            ShowError("Не удалось обработать каталог Minecraft", ex);
        }
        finally
        {
            LoadVersionsButton.IsEnabled = true;
        }
    }

    private void VersionFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized)
        {
            ApplyVersionFilters();
        }
    }

    private void VersionSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized)
        {
            ApplyVersionFilters();
        }
    }

    private void ApplyVersionFilters()
    {
        var filter = (VersionFilterCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "release";
        var search = VersionSearchBox.Text.Trim();

        var filtered = _allVersions.Where(version =>
            (filter == "all" || string.Equals(version.Type, filter, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(search) ||
             version.Id.Contains(search, StringComparison.OrdinalIgnoreCase)));

        _visibleVersions.Clear();

        foreach (var version in filtered)
        {
            _visibleVersions.Add(version);
        }

        VersionCountText.Text = _allVersions.Count == 0
            ? "Список не загружен"
            : $"Показано {_visibleVersions.Count:N0} из {_allVersions.Count:N0}";
    }

    private void VersionSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (VersionsGrid.SelectedItem is MinecraftVersion version)
        {
            SelectedVersionText.Text = $"Выбрана версия {version.Id} · {version.DisplayType}";
            CreateProfileButton.IsEnabled = !_isBusy;
        }
        else
        {
            SelectedVersionText.Text = "Выбери версию для создания профиля";
            CreateProfileButton.IsEnabled = false;
        }
    }

    private async void CreateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (VersionsGrid.SelectedItem is not MinecraftVersion version || _isBusy)
        {
            return;
        }

        SetBusy(true, "Создаю игровой профиль...");

        try
        {
            var profile = await _profileService.CreateVanillaProfileAsync(
                version,
                _settings.MaximumRamMb);

            _profiles.Insert(0, profile);
            ProfilesGrid.SelectedItem = profile;
            ProfilesGrid.ScrollIntoView(profile);
            UpdateCounts();
            AddActivity($"Создан профиль {profile.Name}.");
            ShowPage("Profiles");
            StatusText.Text = $"Профиль создан: {profile.Name}";
        }
        catch (Exception ex)
        {
            ShowError("Не удалось создать профиль", ex);
        }
        finally
        {
            SetBusy(false);
            CreateProfileButton.IsEnabled = VersionsGrid.SelectedItem is MinecraftVersion;
        }
    }

    private async Task RefreshProfilesAsync()
    {
        try
        {
            var profiles = await _profileService.GetProfilesAsync();
            _profiles.Clear();

            foreach (var profile in profiles)
            {
                _profiles.Add(profile);
            }

            UpdateCounts();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось загрузить игровые профили", ex);
        }
    }

    private void UpdateCounts()
    {
        HomeProfileCountText.Text = _profiles.Count == 1
            ? "1 игровой профиль"
            : $"{_profiles.Count} игровых профилей";
    }

    private void ProfilesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var profile = ProfilesGrid.SelectedItem as LauncherProfile;
        var hasProfile = profile is not null;

        InstallSelectedButton.IsEnabled = hasProfile && !_isBusy;
        PlaySelectedButton.IsEnabled = false;

        if (profile is null)
        {
            SelectedProfileText.Text = "Выбери профиль, чтобы установить или запустить игру.";
            return;
        }

        SelectedProfileText.Text = $"{profile.Name} · {profile.DisplayStatus}";
    }

    private async void InstallSelected_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not LauncherProfile profile || _isBusy)
        {
            return;
        }

        await InstallProfileAsync(profile);
    }

    private async Task InstallProfileAsync(LauncherProfile profile)
    {
        SetBusy(true, $"Подготовка Minecraft {profile.GameVersion}...");
        ShowPage("Downloads");
        DownloadProgressBar.IsIndeterminate = true;
        DownloadProgressBar.Value = 0;
        DownloadPercentText.Text = "Подготовка";

        try
        {
            var progress = new Progress<GameInstallProgress>(update =>
            {
                DownloadStatusText.Text = update.Message;
                StatusText.Text = update.Message;

                if (update.Percentage.HasValue)
                {
                    DownloadProgressBar.IsIndeterminate = false;
                    DownloadProgressBar.Value = update.Percentage.Value;
                    DownloadPercentText.Text = $"{update.Percentage.Value:0}%";
                }
                else
                {
                    DownloadProgressBar.IsIndeterminate = true;
                    DownloadPercentText.Text = "Проверка";
                }
            });

            await _gameService.InstallVanillaAsync(profile, progress);

            profile.IsInstalled = true;
            profile.MaximumRamMb = _settings.MaximumRamMb;
            await _profileService.SaveAsync(profile);

            ProfilesGrid.Items.Refresh();
            SelectedProfileText.Text = $"{profile.Name} · Установлен";
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 100;
            DownloadPercentText.Text = "100%";
            DownloadStatusText.Text = $"Minecraft {profile.GameVersion} установлен и готов к запуску.";
            StatusText.Text = $"Установка завершена: {profile.Name}";
            AddActivity($"Minecraft {profile.GameVersion} установлен.");
        }
        catch (Exception ex)
        {
            DownloadProgressBar.IsIndeterminate = false;
            DownloadStatusText.Text = "Установка завершилась ошибкой.";
            DownloadPercentText.Text = "Ошибка";
            ShowError("Не удалось установить Minecraft", ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        var nickname = PlayerNicknameBox.Text.Trim();
        if (nickname.Length is < 3 or > 16 ||
            nickname.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            MessageBox.Show(
                "Никнейм должен содержать 3–16 символов: латинские буквы, цифры или подчёркивание.",
                "Vector — локальный профиль",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (MaxRamComboBox.SelectedItem is not ComboBoxItem item ||
            !int.TryParse(item.Tag?.ToString(), out var ramMb))
        {
            MessageBox.Show(
                "Выбери корректный объём оперативной памяти.",
                "Vector — настройки",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            _settings.PlayerNickname = nickname;
            _settings.MaximumRamMb = Math.Clamp(ramMb, 1024, 16384);
            await _settingsService.SaveAsync(_settings);
            PlayerNicknameText.Text = nickname;
            WelcomeText.Text = $"Добро пожаловать, {nickname}";
            AddActivity($"Сохранён локальный никнейм: {nickname}.");
            AddActivity($"Сохранён лимит памяти: {_settings.MaximumRamMb / 1024.0:0.#} ГБ.");
            StatusText.Text = "Настройки сохранены.";
        }
        catch (Exception ex)
        {
            ShowError("Не удалось сохранить настройки", ex);
        }
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _isBusy = busy;

        LoadVersionsButton.IsEnabled = !busy;
        CreateModpackButton.IsEnabled = !busy;
        ImportModpackButton.IsEnabled = !busy;
        RefreshModpacksButton.IsEnabled = !busy;
        CreateProfileButton.IsEnabled = !busy && VersionsGrid.SelectedItem is MinecraftVersion;
        InstallSelectedButton.IsEnabled = !busy && ProfilesGrid.SelectedItem is LauncherProfile;
        PlaySelectedButton.IsEnabled = false;

        if (!string.IsNullOrWhiteSpace(message))
        {
            StatusText.Text = message;
        }
    }

    private void AddActivity(string message)
    {
        ActivityList.Items.Insert(0, $"{DateTime.Now:HH:mm:ss}  {message}");

        while (ActivityList.Items.Count > 40)
        {
            ActivityList.Items.RemoveAt(ActivityList.Items.Count - 1);
        }
    }

    private static void ShowError(string title, Exception exception)
    {
        MessageBox.Show(
            $"{exception.Message}\n\nЕсли ошибка повторяется, сохрани её текст для диагностики.",
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
