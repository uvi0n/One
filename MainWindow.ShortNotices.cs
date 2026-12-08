using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    private Border? _inlineKeyHost;
    private Brush? _compactNoticeMask, _dotsNoticeMask;
    private bool _inlineNoticeShown;

    internal static bool UseInlineShortNotice(bool setting, bool folded, string kind, bool clickable) =>
        setting && folded && !clickable && kind is "caps" or "layout" or "volume" or "brightness";

    private void BuildShortNoticePlacementSetting()
    {
        if (LevelsSwitch.Parent is not StackPanel parent) return;
        LevelsSwitch.Content = L.T("Показывать громкость и яркость");
        var chooser = new StackPanel { Margin = new Thickness(0, 3, 0, 8) };
        chooser.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Muted"),
            Text = L.T("Где показывать короткие подсказки"),
            Margin = new Thickness(0, 0, 0, 5)
        });
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (bool inside in new[] { false, true })
        {
            var option = new RadioButton
            {
                Style = (Style)FindResource("Segment"),
                GroupName = "ShortNoticePlacement",
                Content = inside ? L.T("На острове") : L.T("Рядом с островом"),
                IsChecked = inside == _settings.ShortNoticesOnIsland
            };
            option.Checked += (_, _) =>
            {
                if (_settings.ShortNoticesOnIsland == inside) return;
                _settings.ShortNoticesOnIsland = inside;
                HideKeyPill();
                _settings.SaveSoon();
            };
            options.Children.Add(option);
        }
        chooser.Children.Add(options);
        parent.Children.Insert(1, chooser); // Immediately below the section caption.
    }

    private double InlineNoticeWidth
    {
        get
        {
            if (!_inlineNoticeShown || _inlineKeyHost == null) return 0;
            _inlineKeyHost.Measure(new Size(400, CompactHeight));
            return _inlineKeyHost.DesiredSize.Width + 22;
        }
    }

    private void ShowInlineShortNotice(bool again)
    {
        if (_keyPill == null || _keyLayer == null) return;
        if (_inlineKeyHost == null)
        {
            _inlineKeyHost = new Border
            {
                Height = CompactHeight, VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            IslandContent.Children.Add(_inlineKeyHost);
        }
        if (!_inlineNoticeShown)
        {
            // Share the notice's actual icon, wording and level bar, without the side pill's second background.
            var row = _keyPill.Child;
            _keyPill.Child = null;
            _inlineKeyHost.Child = row;
            _compactNoticeMask = CompactView.OpacityMask;
            _dotsNoticeMask = LiveDots.OpacityMask;
            CompactView.OpacityMask = LiveDots.OpacityMask = Brushes.Transparent;
            _inlineNoticeShown = true;
        }

        _keyPill.BeginAnimation(OpacityProperty, null);
        _keyPill.Opacity = 0;
        _inlineKeyHost.Visibility = Visibility.Visible;
        if (!again && !Motion.Reduced)
            _inlineKeyHost.BeginAnimation(OpacityProperty,
                new DoubleAnimation(.35, 1, TimeSpan.FromMilliseconds(140)) { FillBehavior = FillBehavior.Stop });
        if (_mode == Mode.Compact) MorphTo(PillSize(CompactWidth));
    }

    private bool HideInlineShortNotice(bool remeasure)
    {
        if (!_inlineNoticeShown || _inlineKeyHost == null || _keyPill == null) return false;
        _inlineNoticeShown = false;
        _inlineKeyHost.BeginAnimation(OpacityProperty, null);
        _inlineKeyHost.Visibility = Visibility.Collapsed;
        var row = _inlineKeyHost.Child;
        _inlineKeyHost.Child = null;
        _keyPill.Child = row;
        CompactView.OpacityMask = _compactNoticeMask;
        LiveDots.OpacityMask = _dotsNoticeMask;
        _compactNoticeMask = _dotsNoticeMask = null;
        if (remeasure && _mode == Mode.Compact && !_hidden && !_fullscreenHidden) MorphTo(PillSize(CompactWidth));
        return true;
    }
}
