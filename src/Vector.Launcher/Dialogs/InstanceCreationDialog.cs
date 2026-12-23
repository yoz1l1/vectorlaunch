using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vector.Launcher.Models;

namespace Vector.Launcher.Dialogs;

public sealed class InstanceCreationDialog : Window
{
    private readonly ComboBox _packBox;
    private readonly TextBox _nameBox;
    private readonly TextBox _versionBox;
    private readonly ComboBox _loaderBox;
    private readonly TextBlock _packInfoText;
    private string _suggestedName = string.Empty;

    public LocalModpack SelectedPack => (LocalModpack)_packBox.SelectedItem!;
    public string InstanceName => _nameBox.Text.Trim();
    public string MinecraftVersion => _versionBox.Text.Trim();
    public string Loader => _loaderBox.SelectedItem?.ToString() ?? "Vanilla";

    public InstanceCreationDialog(IReadOnlyList<LocalModpack> packs)
    {
        if (packs.Count == 0)
            throw new ArgumentException("Для создания профиля нужна хотя бы одна локальная сборка.", nameof(packs));

        Title = "Новый игровой профиль · Vector";
        Width = 560;
        Height = 590;
        MinWidth = 520;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brush("#151515");
        Foreground = Brush("#F2F2F2");
        FontFamily = new FontFamily("Segoe UI");

        _nameBox = MakeTextBox(48);
        _versionBox = MakeTextBox(32);
        _loaderBox = new ComboBox
        {
            Height = 42,
            Padding = new Thickness(11, 7, 11, 7),
            Background = Brush("#202020"),
            Foreground = Brush("#F2F2F2"),
            BorderBrush = Brush("#4A4A4A"),
            BorderThickness = new Thickness(1),
            FontSize = 13,
            ItemsSource = new[] { "Vanilla", "Fabric", "Forge", "NeoForge", "Quilt" },
            ItemContainerStyle = MakeComboItemStyle()
        };
        _packBox = new ComboBox
        {
            Height = 46,
            Padding = new Thickness(11, 8, 11, 8),
            Background = Brush("#202020"),
            Foreground = Brush("#F2F2F2"),
            BorderBrush = Brush("#4A4A4A"),
            BorderThickness = new Thickness(1),
            FontSize = 13,
            ItemsSource = packs,
            DisplayMemberPath = "Name",
            ItemContainerStyle = MakeComboItemStyle()
        };
        _packInfoText = new TextBlock
        {
            FontSize = 11,
            Foreground = Brush("#A0A0A0"),
            Margin = new Thickness(2, 7, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };

        var content = new StackPanel { Margin = new Thickness(27, 24, 27, 22) };
        content.Children.Add(new TextBlock
        {
            Text = "СОЗДАТЬ ИГРОВОЙ ПРОФИЛЬ",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        });
        content.Children.Add(new TextBlock
        {
            Text = "Это отдельная папка Minecraft. Моды, шейдеры, ресурспаки и настройки не смешиваются с другими профилями.",
            FontSize = 12,
            Foreground = Brush("#AFAFAF"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 19)
        });

        content.Children.Add(Label("СКАЧАННАЯ СБОРКА"));
        content.Children.Add(_packBox);
        content.Children.Add(_packInfoText);
        content.Children.Add(Label("НАЗВАНИЕ ПРОФИЛЯ"));
        content.Children.Add(_nameBox);
        content.Children.Add(new TextBlock
        {
            Text = "Название можно придумать любое. Оно будет отображаться в списке возле кнопки с коробкой.",
            FontSize = 10.5,
            Foreground = Brush("#888888"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 6, 0, 16)
        });
        content.Children.Add(Label("ВЕРСИЯ MINECRAFT"));
        content.Children.Add(_versionBox);
        content.Children.Add(new TextBlock
        {
            Text = "Например, 1.20.1 или 1.21.4. Для установки выбранная версия должна быть доступна в официальном манифесте Minecraft.",
            FontSize = 10.5,
            Foreground = Brush("#888888"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 6, 0, 15)
        });
        content.Children.Add(Label("ЗАГРУЗЧИК МОДОВ"));
        content.Children.Add(_loaderBox);

        var buttons = new Grid { Margin = new Thickness(0, 22, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cancel = MakeButton("Отмена", "#252525", "#555555");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 6, 0);
        var create = MakeButton("Создать профиль", "#3A3A3A", "#858585");
        create.IsDefault = true;
        create.Margin = new Thickness(6, 0, 0, 0);
        create.Click += (_, _) => Confirm();
        Grid.SetColumn(create, 1);
        buttons.Children.Add(cancel);
        buttons.Children.Add(create);
        content.Children.Add(buttons);

        Content = new Border
        {
            Background = Brush("#171717"),
            BorderBrush = Brush("#555555"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(19),
            Child = content
        };

        _packBox.SelectionChanged += (_, _) => SyncPackDefaults();
        Loaded += (_, _) =>
        {
            _packBox.SelectedIndex = 0;
            SyncPackDefaults();
            _nameBox.Focus();
            _nameBox.SelectAll();
        };
    }

    private void SyncPackDefaults()
    {
        if (_packBox.SelectedItem is not LocalModpack pack)
            return;

        var currentName = _nameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(currentName) ||
            string.Equals(currentName, _suggestedName, StringComparison.Ordinal))
            _nameBox.Text = pack.Name;
        _suggestedName = pack.Name;

        _versionBox.Text = string.IsNullOrWhiteSpace(pack.MinecraftVersion)
            ? "1.20.1"
            : pack.MinecraftVersion;
        _loaderBox.SelectedItem = _loaderBox.Items
            .Cast<string>()
            .FirstOrDefault(loader => string.Equals(loader, pack.Loader, StringComparison.OrdinalIgnoreCase))
            ?? "Vanilla";
        _packInfoText.Text = $"{pack.DisplayFileName}  ·  {pack.DisplaySize}  ·  создана {pack.DisplayCreatedAt}";
    }

    private void Confirm()
    {
        if (_packBox.SelectedItem is not LocalModpack)
        {
            MessageBox.Show(this, "Выбери скачанную сборку.", "Vector", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (InstanceName.Length is < 2 or > 48)
        {
            MessageBox.Show(this, "Название профиля должно содержать от 2 до 48 символов.", "Vector", MessageBoxButton.OK, MessageBoxImage.Information);
            _nameBox.Focus();
            return;
        }

        if (MinecraftVersion.Length is < 2 or > 32 ||
            MinecraftVersion.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_' or '+')))
        {
            MessageBox.Show(this, "Проверь идентификатор версии Minecraft.", "Vector", MessageBoxButton.OK, MessageBoxImage.Information);
            _versionBox.Focus();
            return;
        }

        if (Loader is not ("Vanilla" or "Fabric" or "Forge" or "NeoForge" or "Quilt"))
        {
            MessageBox.Show(this, "Выбери поддерживаемый загрузчик.", "Vector", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }

    private static Style MakeComboItemStyle()
    {
        var style = new Style(typeof(ComboBoxItem));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Brush("#F0F0F0")));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brush("#222222")));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 8, 10, 8)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        var highlighted = new Trigger
        {
            Property = ComboBoxItem.IsHighlightedProperty,
            Value = true
        };
        highlighted.Setters.Add(new Setter(Control.BackgroundProperty, Brush("#3A3A3A")));
        style.Triggers.Add(highlighted);
        return style;
    }

    private static TextBox MakeTextBox(int maxLength) => new()
    {
        MaxLength = maxLength,
        Height = 43,
        Padding = new Thickness(11, 8, 11, 8),
        Background = Brush("#202020"),
        Foreground = Brush("#F2F2F2"),
        BorderBrush = Brush("#4A4A4A"),
        BorderThickness = new Thickness(1),
        FontSize = 13,
        CaretBrush = Brushes.White,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static TextBlock Label(string value) => new()
    {
        Text = value,
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brush("#B5B5B5"),
        Margin = new Thickness(1, 0, 0, 7)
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

    private static SolidColorBrush Brush(string value) =>
        new((Color)ColorConverter.ConvertFromString(value)!);
}
