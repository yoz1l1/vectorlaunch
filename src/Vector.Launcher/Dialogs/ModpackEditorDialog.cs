using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Vector.Launcher.Dialogs;

public sealed class ModpackEditorDialog : Window
{
    private readonly TextBox _nameBox;
    private readonly TextBox _descriptionBox;
    private readonly CheckBox _publishCheckBox;

    public string PackName => _nameBox.Text.Trim();
    public string PackDescription => _descriptionBox.Text.Trim();
    public bool IsPublicRequested => _publishCheckBox.IsEnabled && _publishCheckBox.IsChecked == true;

    public ModpackEditorDialog(string title, string name, string description, bool publicationAvailable = false)
    {
        Title = title;
        Width = 620;
        Height = 590;
        MinWidth = 540;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("#151515");
        Foreground = Brush("#F0F0F0");
        FontFamily = new FontFamily("Segoe UI");
        ShowInTaskbar = false;

        _nameBox = new TextBox
        {
            Text = name,
            MaxLength = 48,
            Height = 44,
            Padding = new Thickness(12, 9, 12, 9),
            Background = Brush("#202020"),
            Foreground = Brush("#F2F2F2"),
            BorderBrush = Brush("#4A4A4A"),
            BorderThickness = new Thickness(1),
            FontSize = 14,
            CaretBrush = Brushes.White,
            VerticalContentAlignment = VerticalAlignment.Center
        };

        _descriptionBox = new TextBox
        {
            Text = description,
            MaxLength = 1200,
            Height = 142,
            Padding = new Thickness(12),
            Background = Brush("#202020"),
            Foreground = Brush("#F2F2F2"),
            BorderBrush = Brush("#4A4A4A"),
            BorderThickness = new Thickness(1),
            FontSize = 13,
            CaretBrush = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        _publishCheckBox = new CheckBox
        {
            IsEnabled = publicationAvailable,
            IsChecked = false,
            Foreground = Brush("#E5E5E5"),
            FontSize = 13,
            Content = "Опубликовать сборку в общем каталоге",
            Margin = new Thickness(0, 0, 0, 7)
        };

        var content = new StackPanel { Margin = new Thickness(27, 24, 27, 23) };
        content.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 0, 0, 7)
        });
        content.Children.Add(new TextBlock
        {
            Text = "Задай название и описание. Сборка сохранится локально; публикация не включается автоматически.",
            FontSize = 12,
            Foreground = Brush("#AFAFAF"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 21)
        });

        content.Children.Add(Label("НАЗВАНИЕ СБОРКИ"));
        content.Children.Add(_nameBox);
        content.Children.Add(Label("ОПИСАНИЕ АВТОРА"));
        content.Children.Add(_descriptionBox);
        content.Children.Add(new TextBlock
        {
            Text = "До 1200 символов. Расскажи, какие моды входят в сборку и для чего она подходит.",
            FontSize = 11,
            Foreground = Brush("#929292"),
            Margin = new Thickness(0, 7, 0, 18),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(Label("ПУБЛИКАЦИЯ"));
        content.Children.Add(_publishCheckBox);
        content.Children.Add(new TextBlock
        {
            Text = publicationAvailable
                ? "Публикация будет выполнена только после отдельного подтверждения."
                : "Общий каталог ещё не подключён. Сборка останется личной и не будет отправлена в сеть.",
            FontSize = 11,
            Foreground = Brush("#D8B77F"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 19)
        });

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cancel = MakeButton("Отмена", "#252525", "#777777");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 6, 0);
        var save = MakeButton("Сохранить сборку", "#454545", "#A0A0A0");
        save.IsDefault = true;
        save.Margin = new Thickness(6, 0, 0, 0);
        save.Click += (_, _) => Confirm();
        Grid.SetColumn(save, 1);
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        content.Children.Add(buttons);

        Content = new Border
        {
            Background = Brush("#151515"),
            BorderBrush = Brush("#555555"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Child = content
        };

        Loaded += (_, _) =>
        {
            _nameBox.Focus();
            _nameBox.SelectAll();
        };
    }

    private void Confirm()
    {
        if (string.IsNullOrWhiteSpace(PackName))
        {
            MessageBox.Show(this, "Укажи название сборки.", "Vector", MessageBoxButton.OK, MessageBoxImage.Information);
            _nameBox.Focus();
            return;
        }

        if (PackName.Length > 48 || PackDescription.Length > 1200)
        {
            MessageBox.Show(this, "Проверь длину названия и описания.", "Vector", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brush("#AFAFAF"),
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

    private static SolidColorBrush Brush(string value)
    {
        var converter = new ColorConverter();
        var color = (Color)converter.ConvertFromString(value)!;
        return new SolidColorBrush(color);
    }
}