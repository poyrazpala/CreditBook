using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using PocketFull.Storage;
using PocketFull.UI.ViewModels;
using PocketFull.UI.Views;

namespace PocketFull.UI;

internal enum Appearance
{
    Light,
    Dark,
    System
}

public partial class App : Application
{
    private LedgerSession? _session;
    private readonly string _appearancePath;
    private readonly string _textSizePath;

    internal Appearance CurrentAppearance { get; private set; }

    // The theme's templates draw placeholders half transparent (about 2:1 contrast). A style cannot
    // override a value set inside a template, so the part is corrected when the template is applied.
    static App()
    {
        CalendarDates.KeepEmptiedDates();
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<TextBox>((_, e) => ShowPlaceholder(e, "PART_Placeholder"));
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<ComboBox>((_, e) => ShowPlaceholder(e, "PlaceholderTextBlock"));
    }

    private static void ShowPlaceholder(TemplateAppliedEventArgs e, string part)
    {
        if (e.NameScope.Find<TextBlock>(part) is not { } placeholder) return;
        placeholder.Opacity = 1;
        placeholder.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("MutedBrush"));
    }

    public App() : this(Path.ChangeExtension(PocketFullDbContext.DefaultDatabasePath(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)), ".theme"))
    {
    }

    internal App(string appearancePath)
    {
        _appearancePath = appearancePath;
        _textSizePath = Path.ChangeExtension(appearancePath, ".textsize");
    }

    internal bool LargeText { get; private set; }

    internal void ChangeTextSize(bool large)
    {
        if (LargeText == large) return;
        ApplyTextSize(large);
        SavePreference(_textSizePath, large ? "large" : "normal");
    }

    private void ApplyTextSize(bool large)
    {
        LargeText = large;
        var extra = large ? 2d : 0d;
        Resources["TextSmall"] = 12 + extra;
        Resources["TextButton"] = 13 + extra;
        Resources["TextBody"] = 14 + extra;
        Resources["TextHeading"] = 16 + extra;
        Resources["TextAmount"] = 22 + extra;
        Resources["TextTitle"] = 26 + extra;
        Resources["TextBalance"] = 36 + 2 * extra;
    }

    public override void Initialize()
    {
        // Amounts are entered in Turkish format, so they are shown that way on every system language.
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        AvaloniaXamlLoader.Load(this);
        ApplyAppearance(ReadAppearance());
        ApplyTextSize(ReadPreference(_textSizePath) == "large");
    }

    internal void ChangeAppearance(Appearance appearance)
    {
        if (CurrentAppearance == appearance) return;
        ApplyAppearance(appearance);
        SavePreference(_appearancePath, appearance.ToString().ToLowerInvariant());
    }

    private static void SavePreference(string path, string value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporaryPath, value);
                File.Move(temporaryPath, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save a display preference: {0}", exception.Message);
        }
    }

    private Appearance ReadAppearance() => ReadPreference(_appearancePath) switch
    {
        "light" => Appearance.Light,
        "dark" => Appearance.Dark,
        _ => Appearance.System
    };

    private static string? ReadPreference(string path)
    {
        try { return File.ReadAllText(path).Trim(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
    }

    private void ApplyAppearance(Appearance appearance)
    {
        CurrentAppearance = appearance;
        RequestedThemeVariant = appearance switch
        {
            Appearance.Light => ThemeVariant.Light,
            Appearance.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = new MainWindowViewModel(() => (_session ??= new LedgerSession(PocketFullDbContext.GetDatabasePath())).Ledger);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            // The phone server stops first, so nothing writes after the ledger lock is released.
            desktop.Exit += (_,_) => { viewModel.ShutdownPhone(); _session?.Dispose(); };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
