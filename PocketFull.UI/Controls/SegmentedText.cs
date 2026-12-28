using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using PocketFull.Core;

namespace PocketFull.UI.Controls;

/// <summary>A TextBlock whose strong parts are bold, optionally in their own colour.</summary>
public sealed class SegmentedText : TextBlock
{
    public static readonly StyledProperty<IReadOnlyList<TextSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<SegmentedText, IReadOnlyList<TextSegment>?>(nameof(Segments));
    public static readonly StyledProperty<IBrush?> StrongForegroundProperty =
        AvaloniaProperty.Register<SegmentedText, IBrush?>(nameof(StrongForeground));

    public IReadOnlyList<TextSegment>? Segments { get => GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public IBrush? StrongForeground { get => GetValue(StrongForegroundProperty); set => SetValue(StrongForegroundProperty, value); }

    // Styles written for TextBlock (caption sizes and colours) apply here too.
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SegmentsProperty && change.Property != StrongForegroundProperty) return;
        var inlines = Inlines ??= new InlineCollection();
        inlines.Clear();
        foreach (var segment in Segments ?? [])
        {
            var run = new Run(segment.Text);
            if (segment.Strong)
            {
                run.FontWeight = FontWeight.Bold;
                if (StrongForeground is { } brush) run.Foreground = brush;
            }
            inlines.Add(run);
        }
    }
}
