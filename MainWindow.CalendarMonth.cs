using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    private Border? _calendarMonthCard;
    private DateTime _calendarMonthDate;
    private string? _calendarMonthCulture;
    private System.Windows.Threading.DispatcherTimer? _calendarMonthTimer;

    private void RefreshCalendarMonth()
    {
        if (_calendarMonthCard == null)
        {
            _calendarMonthCard = new Border
            {
                Style = (Style)FindResource("Tile"),
                Margin = new Thickness(0, 0, 0, 10)
            };
            CalendarContent.Children.Insert(0, _calendarMonthCard);
            _calendarMonthTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMinutes(1)
            };
            _calendarMonthTimer.Tick += (_, _) => RefreshCalendarMonth();
            CalendarPage.IsVisibleChanged += (_, _) =>
            {
                if (CalendarPage.IsVisible) { RefreshCalendarMonth(); _calendarMonthTimer.Start(); }
                else _calendarMonthTimer.Stop();
            };
            Closed += (_, _) => _calendarMonthTimer.Stop();
            if (CalendarPage.IsVisible) _calendarMonthTimer.Start();
        }
        var today = DateTime.Today;
        var culture = Loc.Culture;
        if (_calendarMonthDate == today && _calendarMonthCulture == culture.Name) return;
        _calendarMonthDate = today;
        _calendarMonthCulture = culture.Name;
        _calendarMonthCard.Child = MakeCalendarMonth(today, culture);
    }

    internal static Grid MakeCalendarMonth(DateTime today, CultureInfo culture)
    {
        var red = new SolidColorBrush(Color.FromRgb(255, 69, 58));
        red.Freeze();
        TextBlock Text(string text, double size, FontWeight weight, string foreground = "Fg")
        {
            var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis };
            block.SetResourceReference(TextBlock.ForegroundProperty, foreground);
            return block;
        }
        var card = new Grid();
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.5, GridUnitType.Star) });
        AutomationProperties.SetName(card, today.ToString("D", culture));
        var date = new StackPanel { Margin = new Thickness(0, 2, 12, 0) };
        var weekday = Text(today.ToString("dddd", culture).ToUpper(culture), 12, FontWeights.SemiBold);
        weekday.Foreground = red;
        date.Children.Add(weekday);
        var bigDate = Text(today.Day.ToString(culture), 40, FontWeights.Light);
        bigDate.Margin = new Thickness(0, -3, 0, 0);
        date.Children.Add(bigDate);
        date.Children.Add(Text(today.ToString("MMMM", culture), 12, FontWeights.SemiBold));
        card.Children.Add(date);

        var month = new Grid();
        Grid.SetColumn(month, 1);
        card.Children.Add(month);
        for (int i = 0; i < 7; i++) month.ColumnDefinitions.Add(new ColumnDefinition());
        var first = new DateTime(today.Year, today.Month, 1);
        int start = ((int)first.DayOfWeek + 6) % 7;
        int days = DateTime.DaysInMonth(today.Year, today.Month);
        int weeks = (start + days + 6) / 7;
        for (int row = 0; row <= weeks; row++)
            month.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });

        for (int col = 0; col < 7; col++)
        {
            var dayOfWeek = (DayOfWeek)((col + 1) % 7);
            var heading = Text(culture.DateTimeFormat.GetShortestDayName(dayOfWeek).ToUpper(culture), 9, FontWeights.Bold, "Fg2");
            heading.HorizontalAlignment = HorizontalAlignment.Center;
            heading.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(heading, culture.DateTimeFormat.GetDayName(dayOfWeek));
            Grid.SetColumn(heading, col);
            month.Children.Add(heading);
        }
        for (int d = 1; d <= days; d++)
        {
            int index = start + d - 1;
            var day = Text(d.ToString(culture), 10, d == today.Day ? FontWeights.Bold : FontWeights.Normal, d < today.Day ? "Fg3" : "Fg");
            day.HorizontalAlignment = HorizontalAlignment.Center;
            day.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement cell = day;
            if (d == today.Day)
            {
                day.Foreground = Brushes.White;
                cell = new Border
                {
                    Background = red, CornerRadius = new CornerRadius(10), Width = 18, Height = 18,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = day
                };
                AutomationProperties.SetName(cell, L.F("Сегодня: {0}", today.ToString("D", culture)));
            }
            Grid.SetRow(cell, index / 7 + 1);
            Grid.SetColumn(cell, index % 7);
            month.Children.Add(cell);
        }
        return card;
    }
}
