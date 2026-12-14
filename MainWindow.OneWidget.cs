using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

public partial class MainWindow
{
    private bool IsOneWidgetStyle => _settings.OneWidgetStyle;
    private OneWidgetLayout? _oneWidgetLayout;
    private OneWidgetLayout WidgetLayout => _oneWidgetLayout ??= OneWidgetLayout.Normalize(_settings.OneWidgetLayout);
    private Viewbox? _oneWidgetView, _oneWidgetPreviewHost;
    private OneWidgetSurface? _oneWidgetLive, _oneWidgetPreview;
    private Button? _oneWidgetChoice;
    private StackPanel? _oneWidgetEditor, _oneWidgetRows;
    private readonly Dictionary<string, Button> _oneWidgetOptions = [];
    private readonly Dictionary<string, Button> _oneWidgetSizes = [];
    private readonly Dictionary<string, Button> _oneWidgetRowButtons = [];
    private bool OneWidgetEnglish => Loc.Lang == "en";
    private string WidgetText(string ru, string en) => OneWidgetEnglish ? en : ru;
    private bool OneWidgetNeedsStats => IsOneWidgetStyle && WidgetLayout.Tiles.Any(t => t.Kind == "system") &&
        (_oneWidgetView?.IsVisible == true || _oneWidgetPreviewHost?.IsVisible == true);

    private Size OneWidgetSize()
    {
        double maxWidth = _edgeArea.Width > 0 ? Math.Max(1, _edgeArea.Width / UiScale - 22) : WidgetLayout.Width;
        double maxHeight = _edgeArea.Height > 0 ? Math.Max(1, (_edgeArea.Height - IslandTopMargin) / UiScale - 20) : WidgetLayout.Height;
        double scale = Math.Min(1, Math.Min(maxWidth / WidgetLayout.Width, maxHeight / WidgetLayout.Height));
        var size = new Size(WidgetLayout.Width * scale, WidgetLayout.Height * scale);
        if (_oneWidgetView != null)
        {
            if (_oneWidgetView.Width != size.Width) _oneWidgetView.Width = size.Width;
            if (_oneWidgetView.Height != size.Height) _oneWidgetView.Height = size.Height;
        }
        return size;
    }

    private FrameworkElement ActiveCompactView => IsOneWidgetStyle && _oneWidgetView != null ? _oneWidgetView : CompactView;

    private void ApplyOneWidgetStyle()
    {
        if (IsOneWidgetStyle && _oneWidgetView == null)
        {
            _oneWidgetView = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
            IslandContent.Children.Insert(IslandContent.Children.IndexOf(CompactView) + 1, _oneWidgetView);
            BuildOneWidgetLive();
        }

        if (IsOneWidgetStyle)
        {
            CompactView.Visibility = Visibility.Collapsed;
            LiveDots.Visibility = Visibility.Collapsed;
            if (_inlineNoticeShown) HideKeyPill();
        }
        else if (_oneWidgetView != null) _oneWidgetView.Visibility = Visibility.Collapsed;

        if (_mode == Mode.Compact) SetMode(Mode.Compact);
    }

    private OneWidgetSurface WidgetSurface(bool active) => new(WidgetLayout, OneWidgetEnglish,
        key => TryFindResource(key) as Style, TryFindResource("IconFont") as FontFamily,
        active ? OpenFromOneWidget : null,
        active ? async () => await _media.TogglePlayPause() : null,
        active ? async () => await _media.Next() : null);

    private void BuildOneWidgetLive()
    {
        if (_oneWidgetView == null) return;
        _oneWidgetView.Child = _oneWidgetLive = WidgetSurface(active: true);
        PaintOneWidget(_oneWidgetLive);
    }

    private void OpenFromOneWidget()
    {
        if (_mode != Mode.Compact || _editMode || _atelier) return;
        _expandDelay.Stop();
        OpenSmart();
    }

    private void PaintOneWidget(OneWidgetSurface surface)
    {
        var weather = _lastWeather;
        if (weather != null && !string.Equals(weather.City, _settings.City.Trim(), StringComparison.OrdinalIgnoreCase))
            weather = null;
        surface.ShowData(DateTime.Now, _lastMedia, weather, StatsNow);
    }

    private void UpdateOneWidget()
    {
        if (_oneWidgetView?.IsVisible == true && _oneWidgetLive != null) PaintOneWidget(_oneWidgetLive);
        if (_oneWidgetPreviewHost?.IsVisible == true && _oneWidgetPreview != null) PaintOneWidget(_oneWidgetPreview);
    }

    private string WidgetName(string id) => id switch
    {
        "music" => WidgetText("Музыка", "Music"),
        "clock" => WidgetText("Часы", "Clock"),
        "calendar" => WidgetText("Календарь", "Calendar"),
        "weather" => WidgetText("Погода", "Weather"),
        _ => WidgetText("Система", "System"),
    };

    private void BuildOneWidgetSettings()
    {
        if (_oneWidgetChoice != null || StyleDocked.Parent is not UniformGrid cards || cards.Parent is not StackPanel parent) return;
        _oneWidgetChoice = WidgetSettingButton(WidgetText("Виджет One", "One Widget"), () =>
        {
            SetPlacement("onewidget");
            RefreshLookControls();
        });
        _oneWidgetChoice.Height = 40;
        _oneWidgetChoice.FontSize = 13;
        _oneWidgetChoice.FontWeight = FontWeights.SemiBold;
        _oneWidgetChoice.SetResourceReference(Control.BackgroundProperty, "ChipBg");
        _oneWidgetChoice.HorizontalAlignment = HorizontalAlignment.Stretch;
        _oneWidgetChoice.Margin = new Thickness(0, 10, 0, 0);
        _oneWidgetChoice.ToolTip = WidgetText("Музыка или свой набор карточек вместо пилюли", "Music or a custom set of cards instead of the pill");
        parent.Children.Add(_oneWidgetChoice);
        var menuChoice = new MenuItem { Header = WidgetText("Виджет One", "One Widget"), Tag = "onewidget" };
        menuChoice.Click += PlacementItem_Click;
        PlacementMenu.Items.Add(menuChoice);

        _oneWidgetEditor = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        parent.Children.Add(_oneWidgetEditor);
        WidgetSettingLabel(_oneWidgetEditor, WidgetText("Как будет выглядеть One", "How One will look"), true);
        _oneWidgetPreviewHost = new Viewbox { MaxHeight = 210, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(0, 4, 0, 8) };
        var previewFrame = new Border { CornerRadius = new CornerRadius(17), Child = _oneWidgetPreviewHost, Margin = new Thickness(0, 6, 0, 8) };
        previewFrame.SetResourceReference(Border.BackgroundProperty, "ChipBg");
        _oneWidgetEditor.Children.Add(previewFrame);
        WidgetSettingLabel(_oneWidgetEditor, WidgetText("Нажми карточку, чтобы открыть One. Перетащи виджет за верхнюю полосу, чтобы передвинуть его.", "Click a card to open One. Drag the top strip to move the widget."));
        var presets = new WrapPanel { Margin = new Thickness(0, 7, 0, 4) };
        _oneWidgetEditor.Children.Add(presets);
        presets.Children.Add(WidgetSettingButton(WidgetText("Только музыка", "Music only"), () => SaveOneWidgetLayout(OneWidgetLayout.Music)));
        presets.Children.Add(WidgetSettingButton(WidgetText("Все карточки", "All cards"), () => SaveOneWidgetLayout(OneWidgetLayout.Dashboard)));
        WidgetSettingLabel(_oneWidgetEditor, WidgetText("Ширина виджета", "Widget width"), true);
        var sizes = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        _oneWidgetEditor.Children.Add(sizes);
        foreach (var (id, label) in new[] { ("small", WidgetText("Узкая", "Narrow")), ("normal", WidgetText("Обычная", "Regular")), ("large", WidgetText("Широкая", "Wide")) })
        {
            var button = WidgetSettingButton(label, () => SaveOneWidgetLayout(WidgetLayout.Resize(id)));
            sizes.Children.Add(button);
            _oneWidgetSizes[id] = button;
        }
        WidgetSettingLabel(_oneWidgetEditor, WidgetText("Карточки", "Cards"), true);
        var options = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        _oneWidgetEditor.Children.Add(options);
        foreach (var id in OneWidgetLayout.Catalog)
        {
            var button = WidgetSettingButton(WidgetName(id), () => SaveOneWidgetLayout(WidgetLayout.Toggle(id)));
            options.Children.Add(button);
            _oneWidgetOptions[id] = button;
        }
        _oneWidgetRows = new StackPanel();
        _oneWidgetEditor.Children.Add(_oneWidgetRows);
        RefreshOneWidgetSettings();
    }

    private static void WidgetSettingLabel(Panel host, string label, bool strong = false)
    {
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = strong ? 12 : 11,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 3, 0, 2) };
        text.SetResourceReference(TextBlock.ForegroundProperty, strong ? "Fg" : "Fg2");
        host.Children.Add(text);
    }

    private Button WidgetSettingButton(string label, Action click, string style = "ToolChip")
    {
        var button = new Button { Style = TryFindResource(style) as Style, Content = label, Focusable = true,
            Margin = new Thickness(0, 0, 5, 5), Padding = new Thickness(8, 4, 8, 4), MinHeight = 26 };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    private void RefreshOneWidgetSettings()
    {
        if (_oneWidgetChoice == null || _oneWidgetEditor == null) return;
        _oneWidgetChoice.Content = IsOneWidgetStyle ? "✓  " + WidgetText("Виджет One", "One Widget") : WidgetText("Виджет One", "One Widget");
        _oneWidgetChoice.SetResourceReference(Control.BorderBrushProperty, IsOneWidgetStyle ? "AccentBlue" : "TileStroke");
        AutomationProperties.SetItemStatus(_oneWidgetChoice, IsOneWidgetStyle ? WidgetText("Выбран", "Selected") : "");
        _oneWidgetEditor.Visibility = IsOneWidgetStyle ? Visibility.Visible : Visibility.Collapsed;
        HoverSwitch.IsEnabled = !IsOneWidgetStyle;
        var reason = WidgetText("В режиме «Виджет One» остров открывается нажатием", "In One Widget mode, the island opens on click");
        if (IsOneWidgetStyle) HoverSwitch.ToolTip = reason;
        else if (Equals(HoverSwitch.ToolTip, reason)) HoverSwitch.ClearValue(ToolTipProperty);
        System.Windows.Controls.ToolTipService.SetShowOnDisabled(HoverSwitch, IsOneWidgetStyle);
        if (IsOneWidgetStyle && _oneWidgetPreview == null) RebuildOneWidgetPreview();
    }

    private void SaveOneWidgetLayout(OneWidgetLayout layout)
    {
        if (ReferenceEquals(layout, WidgetLayout)) return;
        _settings.OneWidgetLayout = _oneWidgetLayout = OneWidgetLayout.Normalize(layout);
        _settings.Save();
        BuildOneWidgetLive();
        RebuildOneWidgetPreview();
        if (_mode == Mode.Compact) MorphTo(TargetSize(Mode.Compact));
        else if (_mode == Mode.Expanded) Remeasure();
    }

    private void RebuildOneWidgetPreview()
    {
        if (_oneWidgetPreviewHost == null || _oneWidgetRows == null) return;
        _oneWidgetPreviewHost.Child = _oneWidgetPreview = WidgetSurface(active: false);
        PaintOneWidget(_oneWidgetPreview);
        foreach (var (id, button) in _oneWidgetSizes)
            MarkWidgetSetting(button, WidgetLayout.Size == id, (string)AutomationProperties.GetName(button));
        foreach (var (id, button) in _oneWidgetOptions)
        {
            bool chosen = WidgetLayout.Tiles.Any(tile => tile.Kind == id);
            MarkWidgetSetting(button, chosen, WidgetName(id));
            // Keep the focused option keyboard-reachable; attempting to remove the last card is a no-op.
            button.ToolTip = chosen && WidgetLayout.Tiles.Count == 1 ? WidgetText("Оставь хотя бы одну карточку", "Keep at least one card") : null;
        }

        var restore = _oneWidgetRowButtons.FirstOrDefault(x => x.Value.IsKeyboardFocused).Key;
        _oneWidgetRows.Children.Clear();
        _oneWidgetRowButtons.Clear();
        for (int i = 0; i < WidgetLayout.Tiles.Count; i++)
        {
            int index = i;
            var tile = WidgetLayout.Tiles[i];
            var name = WidgetName(tile.Kind);
            var row = new WrapPanel { Margin = new Thickness(0, 1, 0, 2) };
            row.Children.Add(new TextBlock { Text = name, Width = 67, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center });
            Add("up", "↑", name + " · " + WidgetText("Поднять", "Move up"), () => SaveOneWidgetLayout(WidgetLayout.Move(index, -1)), index > 0);
            Add("down", "↓", name + " · " + WidgetText("Опустить", "Move down"), () => SaveOneWidgetLayout(WidgetLayout.Move(index, 1)), index + 1 < WidgetLayout.Tiles.Count);
            Add("width", tile.Wide ? WidgetText("Во всю строку", "Full row") : WidgetText("Полстроки", "Half row"),
                name + " · " + WidgetText("Изменить ширину", "Change width"), () => SaveOneWidgetLayout(WidgetLayout.Widen(index)), WidgetLayout.Tiles.Count > 1);
            _oneWidgetRows.Children.Add(row);

            void Add(string id, string text, string label, Action action, bool enabled)
            {
                var button = WidgetSettingButton(text, action);
                button.IsEnabled = enabled;
                button.ToolTip = label;
                AutomationProperties.SetName(button, label);
                row.Children.Add(button);
                _oneWidgetRowButtons[tile.Kind + "/" + id] = button;
            }
        }
        if (restore != null)
            Dispatcher.BeginInvoke(() =>
            {
                var key = restore.Split('/')[0];
                if (_oneWidgetRowButtons.TryGetValue(restore, out var same) && same.IsEnabled) same.Focus();
                else (_oneWidgetRowButtons.FirstOrDefault(x => x.Key.StartsWith(key + "/", StringComparison.Ordinal) && x.Value.IsEnabled).Value ?? _oneWidgetOptions[key]).Focus();
            }, DispatcherPriority.Input);
    }

    private void MarkWidgetSetting(Button button, bool selected, string title)
    {
        button.Content = selected ? "✓ " + title : title;
        button.SetResourceReference(Control.BorderBrushProperty, selected ? "AccentBlue" : "TrackBg");
        AutomationProperties.SetItemStatus(button, selected ? WidgetText("Выбрано", "Selected") : "");
    }
}
