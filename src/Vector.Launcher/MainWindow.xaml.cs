using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Vector.Launcher.Models;
using Vector.Launcher.Services;

namespace Vector.Launcher;

public partial class MainWindow : Window
{
    private static readonly Dictionary<string, (string Title, string Subtitle, string Description)> Pages =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Home"] = ("Главная", "Твоя игровая библиотека начинается здесь", string.Empty),
            ["Instances"] = ("Игровые профили", "Версии Minecraft и отдельные игровые профили", string.Empty),
            ["Modpacks"] = ("Сборки", "Твоя коллекция модифицированного Minecraft", "Здесь появится каталог подготовленных сборок Vector, их установка, обновление и проверка файлов модпака."),
            ["Downloads"] = ("Загрузки", "Состояние файлов и игровых компонентов", "Здесь будут отображаться загрузки Minecraft, библиотек, Java и файлов сборок."),
            ["AI"] = ("Vector AI", "Помощник по лаунчеру и диагностике Minecraft", "ИИ-помощник сможет разбирать журналы запуска и crash-report, объяснять вероятные причины ошибок и предлагать способы исправления."),
            ["Settings"] = ("Настройки", "Персонализация и параметры Vector", "Здесь появятся настройки оформления, языка, каталогов игры, Java и выделяемой оперативной памяти.")
        };

    private readonly ObservableCollection<MinecraftVersion> _allVersions = [];
    private readonly ObservableCollection<MinecraftVersion> _visibleVersions = [];
    private readonly MinecraftVersionService _versionService = new();
    private readonly ProfileService _profileService = new();

    public MainWindow()
    {
        InitializeComponent();
        VersionsGrid.ItemsSource = _visibleVersions;
    }

    private void Navigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key ||
            !Pages.TryGetValue(key, out var page))
        {
            return;
        }

        ShowPage(key, page.Title, page.Subtitle, page.Description);
    }

    private void OpenVersions_Click(object sender, RoutedEventArgs e)
    {
        if (Pages.TryGetValue("Instances", out var page))
        {
            ShowPage("Instances", page.Title, page.Subtitle, page.Description);
        }
    }

    private void ShowPage(string key, string title, string subtitle, string description)
    {
        PageTitle.Text = title;
        PageSubtitle.Text = subtitle;

        var isHome = string.Equals(key, "Home", StringComparison.OrdinalIgnoreCase);
        var isVersions = string.Equals(key, "Instances", StringComparison.OrdinalIgnoreCase);

        HomeDashboard.Visibility = isHome ? Visibility.Visible : Visibility.Collapsed;
        VersionsPanel.Visibility = isVersions ? Visibility.Visible : Visibility.Collapsed;
        PlaceholderPanel.Visibility = !isHome && !isVersions ? Visibility.Visible : Visibility.Collapsed;

        PlaceholderTitle.Text = title;
        PlaceholderDescription.Text = description;
        StatusText.Text = isHome
            ? "Vector готов к работе"
            : isVersions
                ? "Каталог версий Minecraft"
                : $"Раздел «{title}» появится в следующих обновлениях";
    }

    private async void LoadVersions_Click(object sender, RoutedEventArgs e)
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
            StatusText.Text = $"Список Minecraft обновлён: {_allVersions.Count:N0} версий";
        }
        catch (HttpRequestException ex)
        {
            VersionCountText.Text = "Не удалось загрузить список";
            StatusText.Text = "Ошибка соединения с сервером Minecraft";
            MessageBox.Show(
                $"Не удалось получить список версий Minecraft. Проверь подключение к интернету.\n\nПодробности: {ex.Message}",
                "Vector — ошибка загрузки",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (TaskCanceledException)
        {
            VersionCountText.Text = "Превышено время ожидания";
            StatusText.Text = "Сервер Minecraft не ответил вовремя";
            MessageBox.Show(
                "Сервер версий Minecraft не ответил в течение отведённого времени. Попробуй ещё раз.",
                "Vector — тайм-аут",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            VersionCountText.Text = "Ошибка обработки списка";
            StatusText.Text = "Не удалось обработать список версий";
            MessageBox.Show(
                $"Произошла непредвиденная ошибка.\n\n{ex.Message}",
                "Vector — ошибка",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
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
        var selectedFilter = (VersionFilterCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "release";
        var search = VersionSearchBox.Text.Trim();

        var filtered = _allVersions.Where(version =>
            (selectedFilter == "all" || string.Equals(version.Type, selectedFilter, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(search) || version.Id.Contains(search, StringComparison.OrdinalIgnoreCase)));

        _visibleVersions.Clear();
        foreach (var version in filtered)
        {
            _visibleVersions.Add(version);
        }

        VersionCountText.Text = _allVersions.Count == 0
            ? "Список ещё не загружен"
            : $"Показано {_visibleVersions.Count:N0} из {_allVersions.Count:N0}";
    }

    private void VersionSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (VersionsGrid.SelectedItem is MinecraftVersion version)
        {
            SelectedVersionText.Text = $"Выбрана версия {version.Id} · {version.DisplayType}";
            CreateProfileButton.IsEnabled = true;
        }
        else
        {
            SelectedVersionText.Text = "Сначала выбери версию в списке";
            CreateProfileButton.IsEnabled = false;
        }
    }

    private async void CreateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (VersionsGrid.SelectedItem is not MinecraftVersion version)
        {
            return;
        }

        CreateProfileButton.IsEnabled = false;

        try
        {
            var profile = await _profileService.CreateVanillaProfileAsync(version);
            StatusText.Text = $"Профиль создан: {profile.Name}";

            MessageBox.Show(
                $"Профиль успешно создан.\n\nНазвание: {profile.Name}\nВерсия: {profile.GameVersion}\nПапка: {profile.DirectoryPath}\n\nПока сохранены только настройки профиля. Файлы Minecraft будут загружаться на следующем этапе разработки.",
                "Vector — профиль создан",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (IOException ex)
        {
            StatusText.Text = "Не удалось сохранить профиль";
            MessageBox.Show(
                $"Не удалось создать папку профиля. Проверь доступ к папке пользователя.\n\n{ex.Message}",
                "Vector — ошибка сохранения",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            CreateProfileButton.IsEnabled = VersionsGrid.SelectedItem is MinecraftVersion;
        }
    }
}
