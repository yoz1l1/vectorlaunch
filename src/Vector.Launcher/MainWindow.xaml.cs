using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using CmlLib.Core.Auth;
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
    private readonly MicrosoftAccountService _accountService = new();
    private readonly SettingsService _settingsService = new();

    private LauncherSettings _settings = new();
    private MSession? _session;
    private Process? _gameProcess;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();

        VersionsGrid.ItemsSource = _visibleVersions;
        ProfilesGrid.ItemsSource = _profiles;

        AddActivity("Vector запущен.");
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadSettingsAsync();
        await RefreshProfilesAsync();
        await LoadVersionsAsync();
        await RestoreAccountAsync();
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
            "Modpacks" => ("Сборки Vector", "Твоя коллекция подготовленных модпаков"),
            "Downloads" => ("Загрузки", "Состояние установки и игровых файлов"),
            "AI" => ("Vector AI", "Помощник по лаунчеру и диагностике Minecraft"),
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

    private async Task RestoreAccountAsync()
    {
        try
        {
            _session = await _accountService.TryRestoreSessionAsync();
            UpdateAccountStatus();
        }
        catch
        {
            _session = null;
            UpdateAccountStatus();
        }
    }

    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        if (_session is not null)
        {
            var answer = MessageBox.Show(
                "Выйти из Microsoft-аккаунта в Vector?",
                "Vector — выход из аккаунта",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                await _accountService.SignOutAsync();
                _session = null;
                UpdateAccountStatus();
                AddActivity("Выполнен выход из Microsoft-аккаунта.");
            }
            catch (Exception ex)
            {
                ShowError("Не удалось выйти из аккаунта", ex);
            }

            return;
        }

        await SignInAsync();
    }

    private async Task<MSession> SignInAsync()
    {
        SetBusy(true, "Открываю авторизацию Microsoft...");

        try
        {
            _session = await _accountService.AuthenticateAsync();
            UpdateAccountStatus();
            AddActivity($"Вход выполнен: {_session.Username}");
            StatusText.Text = $"Выполнен вход: {_session.Username}";
            return _session;
        }
        catch (Exception ex)
        {
            _session = null;
            UpdateAccountStatus();

            MessageBox.Show(
                "Не удалось выполнить вход через Microsoft. Проверь интернет-подключение и наличие Microsoft Edge WebView2 Runtime. " +
                "У аккаунта должен быть доступ к Minecraft: Java Edition.\n\n" + ex.Message,
                "Vector — ошибка авторизации",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            throw;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void UpdateAccountStatus()
    {
        if (_session is null)
        {
            AccountStatusText.Text = "Аккаунт не подключён";
            LoginButton.Content = "Войти через Microsoft";
        }
        else
        {
            AccountStatusText.Text = _session.Username;
            LoginButton.Content = "Выйти";
        }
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
        PlaySelectedButton.IsEnabled = hasProfile && !_isBusy;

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

    private async void PlaySelected_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not LauncherProfile profile || _isBusy)
        {
            return;
        }

        SetBusy(true, "Подготовка запуска Minecraft...");

        try
        {
            // Official Microsoft authentication is required for a normal Java Edition session.
            _session ??= await _accountService.AuthenticateAsync();
            UpdateAccountStatus();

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

            DownloadProgressBar.IsIndeterminate = true;
            DownloadPercentText.Text = "Проверка";
            DownloadStatusText.Text = $"Проверяю файлы Minecraft {profile.GameVersion}...";

            await _gameService.InstallVanillaAsync(profile, progress);

            profile.IsInstalled = true;
            profile.MaximumRamMb = _settings.MaximumRamMb;
            await _profileService.SaveAsync(profile);
            ProfilesGrid.Items.Refresh();

            StatusText.Text = "Собираю параметры запуска...";
            var process = await _gameService.BuildProcessAsync(
                profile,
                _session,
                _settings.MaximumRamMb);

            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    var exitCode = SafeGetExitCode(process);
                    StatusText.Text = $"Minecraft завершил работу (код {exitCode}).";
                    DownloadStatusText.Text = $"Последний запуск завершился с кодом {exitCode}.";
                    AddActivity($"Minecraft завершил работу. Код: {exitCode}.");
                    PlaySelectedButton.IsEnabled = ProfilesGrid.SelectedItem is LauncherProfile;
                });
            };

            if (!process.Start())
            {
                throw new InvalidOperationException("Windows не смогла запустить игровой процесс Java.");
            }

            _gameProcess = process;
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 100;
            DownloadPercentText.Text = "Готово";
            DownloadStatusText.Text = $"Minecraft {profile.GameVersion} запущен.";
            StatusText.Text = $"Игра запущена: {profile.Name}";
            AddActivity($"Запущен Minecraft {profile.GameVersion}.");
            ShowPage("Profiles");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось запустить Minecraft", ex);
        }
        finally
        {
            SetBusy(false);
            PlaySelectedButton.IsEnabled = ProfilesGrid.SelectedItem is LauncherProfile;
        }
    }

    private static string SafeGetExitCode(Process process)
    {
        try
        {
            return process.ExitCode.ToString();
        }
        catch
        {
            return "неизвестно";
        }
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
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
            _settings.MaximumRamMb = Math.Clamp(ramMb, 1024, 16384);
            await _settingsService.SaveAsync(_settings);
            AddActivity($"Сохранён лимит памяти: {_settings.MaximumRamMb / 1024.0:0.#} ГБ.");
            StatusText.Text = "Настройки сохранены.";
            MessageBox.Show(
                "Настройки сохранены. Новое значение памяти будет использоваться при следующем запуске игры.",
                "Vector",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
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
        LoginButton.IsEnabled = !busy;
        CreateProfileButton.IsEnabled = !busy && VersionsGrid.SelectedItem is MinecraftVersion;
        InstallSelectedButton.IsEnabled = !busy && ProfilesGrid.SelectedItem is LauncherProfile;
        PlaySelectedButton.IsEnabled = !busy && ProfilesGrid.SelectedItem is LauncherProfile;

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
            $"{exception.Message}\n\nПодробный журнал не содержит токенов авторизации. Если ошибка повторяется, сохрани её текст для диагностики.",
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
