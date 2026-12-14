using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>A live widget and its read-only preview use the same controls and sizing.</summary>
internal sealed class OneWidgetSurface : Border
{
    private readonly List<Action<DateTime, MediaSnapshot?, WeatherData?, SystemStats.Snapshot?>> _refresh = [];
    private readonly bool _english;
    private readonly Func<string, Style?> _style;
    private readonly FontFamily? _icons;
    private string Tr(string ru, string en) => _english ? en : ru;

    public OneWidgetSurface(OneWidgetLayout layout, bool english, Func<string, Style?> style, FontFamily? icons,
                            Action? open = null, Action? play = null, Action? next = null)
    {
        _english = english;
        _style = style;
        _icons = icons;
        Width = layout.Width;
        Height = layout.Height;
        Padding = new Thickness(10, 4, 10, 10);
        IsHitTestVisible = open != null;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);

        var rows = new StackPanel();
        Child = rows;
        var header = new DockPanel { Height = 30, Background = Brushes.Transparent };
        var openLabel = Tr("Открыть One", "Open One");
        var headerButton = Button(openLabel + "  ›", openLabel, open);
        headerButton.Padding = new Thickness(8, 2, 8, 2);
        headerButton.FontSize = 10.5;
        headerButton.Height = 27;
        DockPanel.SetDock(headerButton, Dock.Right);
        header.Children.Add(headerButton);
        var name = Label("One", 13, true, "Fg2");
        name.Margin = new Thickness(7, 0, 0, 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        if (open != null)
        {
            name.Cursor = Cursors.SizeAll;
            name.ToolTip = Tr("Перетащи, чтобы передвинуть One", "Drag to move One");
        }
        header.Children.Add(name);
        rows.Children.Add(header);

        var grid = new Grid();
        // Keep spacing outside of the equal-width columns, so the two cards line up with a wide card.
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        rows.Children.Add(grid);
        var positions = layout.Positions();
        for (int i = 0; i < layout.Tiles.Count; i++)
        {
            var tile = layout.Tiles[i];
            var (row, col, span) = positions[i];
            while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(74) });
            var card = new Border { CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 3, 0, 3) };
            card.SetResourceReference(BackgroundProperty, "ChipBg");
            Grid.SetRow(card, row); Grid.SetColumn(card, col * 2); Grid.SetColumnSpan(card, span == 2 ? 3 : 1);
            card.Child = tile.Kind == "music" ? Music(open, play, next) : Information(tile.Kind, open);
            grid.Children.Add(card);
        }
    }

    public void ShowData(DateTime now, MediaSnapshot? media, WeatherData? weather, SystemStats.Snapshot? system)
    {
        foreach (var refresh in _refresh) refresh(now, media, weather, system);
    }

    private FrameworkElement Music(Action? open, Action? play, Action? next)
    {
        var line = new Grid { Margin = new Thickness(4) };
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var playLabel = Tr("Воспроизвести", "Play");
        var pauseLabel = Tr("Пауза", "Pause");
        var playButton = GlyphButton("\uE768", playLabel, play);
        var nextButton = GlyphButton("\uE893", Tr("Следующий трек", "Next track"), next);
        Grid.SetColumn(playButton, 1); Grid.SetColumn(nextButton, 2);
        line.Children.Add(playButton); line.Children.Add(nextButton);

        var image = new Image { Width = 36, Height = 36, Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        image.Clip = new RectangleGeometry(new Rect(0, 0, 36, 36), 8, 8);
        var glyph = Icon("\uE8D6", 16);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        var artwork = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center, Child = new Grid { Children = { glyph, image } },
        };
        artwork.SetResourceReference(BackgroundProperty, "TrackBg");
        var title = Label("", 13, true);
        var artist = Label("", 10.5, false, "Fg2");
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, artist } };
        var body = new DockPanel();
        body.Children.Add(artwork);
        body.Children.Add(texts);
        var openButton = CardButton(body, Tr("Музыка · открыть One", "Music · open One"), open);
        line.Children.Insert(0, openButton);
        _refresh.Add((_, media, _, _) =>
        {
            Put(title, media?.Title ?? Tr("Музыка не играет", "No music playing"));
            Put(artist, media == null ? Tr("Открыть One", "Open One") : string.IsNullOrWhiteSpace(media.Artist) ? media.SourceApp : media.Artist);
            if (!ReferenceEquals(image.Source, media?.Art))
            {
                image.Source = media?.Art;
                image.Visibility = media?.Art == null ? Visibility.Collapsed : Visibility.Visible;
            }
            bool playing = media?.IsPlaying == true;
            Put((TextBlock)playButton.Content, playing ? "\uE769" : "\uE768");
            string label = playing ? pauseLabel : playLabel;
            if (!Equals(playButton.ToolTip, label)) SetButtonLabel(playButton, label);
            playButton.IsEnabled = nextButton.IsEnabled = media != null;
        });
        return line;
    }

    private FrameworkElement Information(string kind, Action? open)
    {
        var (label, glyph) = kind switch
        {
            "clock" => (Tr("Часы", "Clock"), "\uE917"),
            "calendar" => (Tr("Календарь", "Calendar"), "\uE787"),
            "weather" => (Tr("Погода", "Weather"), "\uE706"),
            _ => (Tr("Система", "System"), "\uE950"),
        };
        var cap = Label(label, 10, false, "Fg2");
        var value = Label("—", 13, true);
        var detail = Label("", 10, false, "Fg2");
        var icon = Icon(glyph, 15);
        icon.Width = 24;
        icon.Margin = new Thickness(0, 0, 4, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var body = new DockPanel { Children = { icon, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { cap, value, detail } } } };
        var button = CardButton(body, label + " · " + Tr("открыть One", "open One"), open);
        _refresh.Add((now, _, weather, system) =>
        {
            var (primary, secondary) = kind switch
            {
                "clock" => (now.ToString("t", Loc.Culture), now.ToString("dddd", Loc.Culture)),
                "calendar" => (now.ToString("d MMMM", Loc.Culture), now.ToString("dddd", Loc.Culture)),
                "weather" => (weather == null ? "—" : $"{weather.Temp:0.#}°", weather?.Place ?? Tr("Нет данных", "Unavailable")),
                _ => system == null ? ("—", Tr("Нет данных", "Unavailable")) : ($"CPU {system.Cpu:0}%", $"RAM {system.Ram:0}%"),
            };
            Put(value, primary); Put(detail, secondary);
        });
        return button;
    }

    private Button GlyphButton(string glyph, string name, Action? click)
    {
        var button = Button(Icon(glyph, 14), name, click);
        button.Width = 28;
        button.Height = 36;
        return button;
    }

    private Button CardButton(object content, string label, Action? click)
    {
        var button = Button(content, label, click);
        if (_style("SpaceRow") is { } style) button.Style = style;
        button.Padding = new Thickness(5, 2, 4, 2);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        return button;
    }

    private Button Button(object content, string label, Action? click)
    {
        var button = new Button
        {
            Content = content, Cursor = Cursors.Hand, Focusable = click != null, IsTabStop = click != null,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(3),
        };
        if (_style("GhostPill") is { } style) button.Style = style;
        SetButtonLabel(button, label);
        if (click != null) button.Click += (_, _) => click();
        return button;
    }

    private static void SetButtonLabel(Button button, string name)
    {
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
    }

    private TextBlock Icon(string text, double size)
    {
        var icon = Label(text, size, false, "Fg2");
        if (_icons != null) icon.FontFamily = _icons;
        return icon;
    }

    private static void Put(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    private static TextBlock Label(string text, double size, bool semibold, string fg = "Fg")
    {
        var label = new TextBlock { Text = text, FontSize = size, FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty, fg);
        return label;
    }
}
