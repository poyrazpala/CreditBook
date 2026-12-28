using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace PocketFull.UI.Converters;

/// <summary>Payment-history score wording: ≥80 İyi, ≥50 Orta, below that Dikkat.</summary>
public sealed class ScoreLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        int score => score >= 80 ? "İyi" : score >= 50 ? "Orta" : "Dikkat",
        _ => "—",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when the customer id (first value) is in the set (second value); a third value only re-triggers.</summary>
public sealed class ContainsIdConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count >= 2 && values[0] is int id && values[1] is IReadOnlySet<int> set && set.Contains(id);
}

/// <summary>Binds an entry date to a CalendarDatePicker; an emptied picker leaves the date as it was.</summary>
public sealed class CalendarDateConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTimeOffset date ? date.Date : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime date ? new DateTimeOffset(date.Date) : BindingOperations.DoNothing;
}
