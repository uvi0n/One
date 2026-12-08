using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class CalendarMonthTests
{
    [Theory]
    [InlineData(2026, 12, 9, 5, 2, 2)]
    [InlineData(2024, 2, 29, 5, 5, 3)]
    [InlineData(2026, 8, 31, 6, 6, 0)]
    public void RendersMondayFirstMonthAndHighlightsToday(int year, int month, int day, int weeks, int row, int column)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var culture = CultureInfo.GetCultureInfo("ru-RU");
                var card = MainWindow.MakeCalendarMonth(new DateTime(year, month, day), culture);
                var calendar = Assert.IsType<Grid>(card.Children[1]);
                Assert.Equal(weeks + 1, calendar.RowDefinitions.Count);
                Assert.Equal(7 + DateTime.DaysInMonth(year, month), calendar.Children.Count);
                var monday = Assert.IsType<TextBlock>(calendar.Children[0]);
                Assert.Equal(culture.DateTimeFormat.GetShortestDayName(DayOfWeek.Monday).ToUpper(culture), monday.Text);
                var today = Assert.Single(calendar.Children.OfType<Border>());
                Assert.Equal(row, Grid.GetRow(today));
                Assert.Equal(column, Grid.GetColumn(today));
                Assert.Equal(day.ToString(culture), Assert.IsType<TextBlock>(today.Child).Text);
                card.Measure(new Size(580, 300));
                card.Arrange(new Rect(0, 0, 580, card.DesiredSize.Height));
                Assert.InRange(card.ActualHeight, 100, 145);
            }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        error?.Throw();
    }
}
