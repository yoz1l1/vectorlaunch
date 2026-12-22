using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Vector.Launcher.Dialogs;

public sealed class SupabaseConfigurationDialog : Window
{
    private readonly TextBox _urlBox;
    private readonly TextBox _keyBox;

    public string ProjectUrl => _urlBox.Text.Trim().TrimEnd('/');
    public string PublishableKey => _keyBox.Text.Trim();

    public SupabaseConfigurationDialog(string currentUrl, string currentKey)
    {
        Title = "Подключить каталог Vector";
        Width = 590;
        Height = 470;
        MinWidth = 540;
        MinHeight = 440;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#151515");
        Foreground = Brush("#F0F0F0");
        FontFamily = new FontFamily("Segoe UI");
        ShowInTaskbar = false;

        _urlBox = CreateTextBox(currentUrl);
        _keyBox = CreateTextBox(currentKey);

        var root = new StackPanel { Margin = new Thickness(27, 24, 27, 23) };
        root.Children.Add(new TextBlock
        {
            Text = "ПОДКЛЮЧЕНИЕ SUPABASE",
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 0, 0, 8)
        });
        root.Children.Add(new TextBlock
        {
            Text = "Укажи URL проекта и публичный publishable key из настроек Supabase. Секретный service-role key сюда вводить нельзя.",
            FontSize = 12,
            Foreground = Brush("#AFAFAF"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 20)
        });
        root.Children.Add(Label("PROJECT URL"));
        root.Children.Add(_urlBox);
        root.Children.Add(Label("PUBLISHABLE KEY"));
        root.Children.Add(_keyBox);
        root.Children.Add(new TextBlock
        {
            Text = "Поддерживается sb_publishable_ ключ. Legacy anon JWT принимается для совместимости. Настройки сохраняются в community-catalog.json внутри папки Vector.",
            FontSize = 11,
            Foreground = Brush("#929292"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 16)
        });

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cancel = MakeButton("Отмена", "#252525", "#777777");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 6, 0);
        var save = MakeButton("Сохранить", "#454545", "#A0A0A0");
        save.IsDefault = true;
        save.Margin = new Thickness(6, 0, 0, 0);
        save.Click += (_, _) => Confirm();
        Grid.SetColumn(save, 1);
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);

        root.Children.Add(new TextBlock
        {
            Text = "Не вставляй сюда секреты проекта. Vector использует этот ключ только для публичных клиентских запросов.",
            FontSize = 10,
            Foreground = Brush("#D8B77F"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(1, 15, 0, 0)
        });

        Content = new Border
        {
            Background = Brush("#151515"),
            BorderBrush = Brush("#555555"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Child = root
        };

        Loaded += (_, _) => _urlBox.Focus();
    }

    private void Confirm()
    {
        if (!Uri.TryCreate(ProjectUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            MessageBox.Show(this, "Project URL должен начинаться с https://.", "Vector",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _urlBox.Focus();
            return;
        }

        if (!(PublishableKey.StartsWith("sb_publishable_", StringComparison.Ordinal)
              || PublishableKey.StartsWith("eyJ", StringComparison.Ordinal)))
        {
            MessageBox.Show(this, "Нужен публичный publishable key (или legacy anon key). Не используй secret/service-role key.",
                "Vector", MessageBoxButton.OK, MessageBoxImage.Information);
            _keyBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private static TextBox CreateTextBox(string value) => new()
    {
        Text = value,
        Height = 44,
        Padding = new Thickness(12, 9, 12, 9),
        Background = Brush("#202020"),
        Foreground = Brush("#F2F2F2"),
        BorderBrush = Brush("#4A4A4A"),
        BorderThickness = new Thickness(1),
        FontSize = 13,
        CaretBrush = Brushes.White,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brush("#AFAFAF"),
        Margin = new Thickness(1, 14, 0, 7)
    };

    private static Button MakeButton(string text, string background, string border) => new()
    {
        Content = text,
        Height = 43,
        Background = Brush(background),
        Foreground = Brushes.White,
        BorderBrush = Brush(border),
        BorderThickness = new Thickness(1),
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Cursor = System.Windows.Input.Cursors.Hand
    };

    private static SolidColorBrush Brush(string value)
        => new((Color)ColorConverter.ConvertFromString(value));
}