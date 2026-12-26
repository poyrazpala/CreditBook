using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Data.Converters;
using Avalonia.Media;
using CreditBook.Core;

namespace CreditBook.UI.Converters;

/// <summary>Turns a customer name into a short monogram: "Ahmet Yılmaz" → "AY", "Ali" → "AL".</summary>
public sealed class InitialsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var name = (value as string)?.Trim();
        if (string.IsNullOrEmpty(name)) return "?";
        var parts = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var textInfo = CultureInfo.GetCultureInfo("tr-TR").TextInfo;
        if (parts.Length == 1)
        {
            var word = parts[0];
            return textInfo.ToUpper(word.Length >= 2 ? word[..2] : word);
        }
        return textInfo.ToUpper($"{parts[0][0]}{parts[^1][0]}");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Soft, deterministic pastel avatar tints keyed by the customer name.</summary>
public sealed class AvatarBackgroundConverter : IValueConverter
{
    private static readonly SolidColorBrush[] Backgrounds =
    [
        new(Color.Parse("#E6EDE7")), // sage
        new(Color.Parse("#EAE3D7")), // stone
        new(Color.Parse("#E4E7EF")), // indigo
        new(Color.Parse("#F1E7D2")), // amber
        new(Color.Parse("#EFE1E3")), // rose
        new(Color.Parse("#E2EAEA")), // teal mist
        new(Color.Parse("#EAE6EF")), // lilac
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Backgrounds[AvatarTint.Index(value as string, Backgrounds.Length)];

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Matching legible ink for the monogram initials.</summary>
public sealed class AvatarForegroundConverter : IValueConverter
{
    private static readonly SolidColorBrush[] Foregrounds =
    [
        new(Color.Parse("#35544A")), // sage
        new(Color.Parse("#5C4F3A")), // stone
        new(Color.Parse("#3F4A63")), // indigo
        new(Color.Parse("#6B5430")), // amber
        new(Color.Parse("#6B4045")), // rose
        new(Color.Parse("#31514F")), // teal mist
        new(Color.Parse("#4E4560")), // lilac
    ];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Foregrounds[AvatarTint.Index(value as string, Foregrounds.Length)];

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

internal static class AvatarTint
{
    /// <summary>FNV-1a keeps the tint stable between runs, unlike string.GetHashCode.</summary>
    public static int Index(string? name, int count)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var character in name ?? "")
            {
                hash ^= character;
                hash *= 16777619u;
            }
            return (int)(hash % (uint)count);
        }
    }
}

/// <summary>Payment-history score wording: ≥80 İyi, ≥50 Orta, below that Dikkat.</summary>
public sealed class ScoreLabelConverter : IValueConverter
{
    public const int Good = 80, Medium = 50;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var score = value switch
        {
            int number => number,
            double number => (int)number,
            decimal number => (int)number,
            _ => (int?)null,
        };
        return score switch
        {
            null => "—",
            >= Good => "İyi",
            >= Medium => "Orta",
            _ => "Dikkat",
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Highlights active pills by comparing the bound filter with the parameter.</summary>
public sealed class StringEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Shows the amber overdue dot when a customer id appears in the overdue set.</summary>
public sealed class CustomerHasOverdueConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values.Count >= 2 && values[0] is int id && values[1] is IReadOnlySet<int> overdue && overdue.Contains(id);
    }
}

/// <summary>True when the row's customer id is the one under the search cursor.</summary>
public sealed class SameIdConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count == 2 && values[0] is int id && values[1] is int cursor && id == cursor;
}

/// <summary>
/// Splits a phone number so that its last four digits stand out: same-named customers differ there.
/// The parameter is the text for a missing number; a shorter number is left as it is.
/// </summary>
public sealed class PhoneSegmentsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var phone = value as string;
        if (string.IsNullOrWhiteSpace(phone)) return new[] { new TextSegment(parameter as string ?? "") };
        var digits = 0;
        for (var i = phone.Length - 1; i >= 0; i--)
            if (char.IsDigit(phone[i]) && ++digits == 4)
                return new[] { new TextSegment(phone[..i]), new TextSegment(phone[i..], true) };
        return new[] { new TextSegment(phone) };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
