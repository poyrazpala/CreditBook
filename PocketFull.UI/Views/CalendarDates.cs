using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Linq;

namespace PocketFull.UI.Views;

/// <summary>How every date field of the app behaves.</summary>
internal static class CalendarDates
{
    /// <summary>An emptied field takes back its last date, so it always shows the day that will be saved.</summary>
    public static void KeepEmptiedDates() => CalendarDatePicker.SelectedDateProperty.Changed.AddClassHandler<CalendarDatePicker>((picker, e) =>
    {
        if (e.NewValue is null && e.OldValue is DateTime last) Dispatcher.UIThread.Post(() => picker.SelectedDate ??= last);
    });

    /// <summary>Esc with a calendar open closes the calendar and nothing else.</summary>
    public static void CloseOnEscape(Window window) => window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
    {
        if (e.Key != Key.Escape ||
            window.GetVisualDescendants().OfType<CalendarDatePicker>().FirstOrDefault(p => p.IsDropDownOpen) is not { } open) return;
        open.IsDropDownOpen = false;
        e.Handled = true;
    }, RoutingStrategies.Tunnel);

    /// <summary>
    /// Enter in the text of a closed date field: once the field has taken over the typed date, runs the action.
    /// A text that is not a date is left to the field, which puts the old date back.
    /// </summary>
    public static void OnTypedEnter(CalendarDatePicker picker, Action action)
    {
        string? typed = null;
        picker.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            typed = e.Key == Key.Enter && !picker.IsDropDownOpen ? (e.Source as TextBox)?.Text : null, RoutingStrategies.Tunnel);
        picker.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (typed is null || !DateTime.TryParse(typed, CultureInfo.CurrentCulture, out var date) || picker.SelectedDate?.Date != date.Date) return;
            typed = null;
            e.Handled = true;
            action();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }
}
