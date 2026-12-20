using System.Windows;
using System.Windows.Controls;

namespace Vector.Launcher;

public partial class MainWindow : Window
{
    private static readonly Dictionary<string, (string Title, string Subtitle, string Description)> Pages =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Home"] = ("Главная", "Твоя игровая библиотека начинается здесь", string.Empty),
            ["Instances"] = ("Игровые профили", "Управление версиями и конфигурациями Minecraft", "Здесь будут находиться независимые игровые профили: Vanilla, Forge, Fabric и NeoForge. У каждого профиля будут свои моды, настройки и версия Java."),
            ["Modpacks"] = ("Сборки", "Твоя коллекция модифицированного Minecraft", "Здесь появится каталог подготовленных сборок Vector, установка, обновление и проверка файлов модпака."),
            ["Downloads"] = ("Загрузки", "Состояние файлов и игровых компонентов", "Здесь будут отображаться загрузки Minecraft, библиотек, Java и файлов сборок."),
            ["AI"] = ("Vector AI", "Помощник по лаунчеру и диагностике Minecraft", "ИИ-помощник сможет разбирать журналы запуска и crash-report, объяснять вероятные причины ошибок и предлагать безопасные способы исправления."),
            ["Settings"] = ("Настройки", "Персонализация и параметры Vector", "Здесь появятся настройки оформления, языка, каталогов игры, Java и выделяемой оперативной памяти.")
        };

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Navigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key)
        {
            return;
        }

        if (!Pages.TryGetValue(key, out var page))
        {
            return;
        }

        PageTitle.Text = page.Title;
        PageSubtitle.Text = page.Subtitle;

        var isHome = string.Equals(key, "Home", StringComparison.OrdinalIgnoreCase);
        HomeDashboard.Visibility = isHome ? Visibility.Visible : Visibility.Collapsed;
        PlaceholderPanel.Visibility = isHome ? Visibility.Collapsed : Visibility.Visible;

        PlaceholderTitle.Text = page.Title;
        PlaceholderDescription.Text = page.Description;
        StatusText.Text = isHome
            ? "Vector готов к разработке"
            : $"Раздел «{page.Title}» запланирован";
    }
}
