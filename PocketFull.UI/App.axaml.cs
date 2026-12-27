using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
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

    internal Appearance CurrentAppearance { get; private set; }

    public App() : this(Path.ChangeExtension(PocketFullDbContext.DefaultDatabasePath(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)), ".theme"))
    {
    }

    internal App(string appearancePath)
    {
        _appearancePath = appearancePath;
    }

    public override void Initialize()
    {
        // Amounts are entered in Turkish format, so they are shown that way on every system language.
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        AvaloniaXamlLoader.Load(this);
        ApplyAppearance(ReadAppearance());
    }

    internal void ChangeAppearance(Appearance appearance)
    {
        if (CurrentAppearance == appearance) return;
        ApplyAppearance(appearance);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_appearancePath)!);
            var temporaryPath = $"{_appearancePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporaryPath, appearance.ToString().ToLowerInvariant());
                File.Move(temporaryPath, _appearancePath, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save the appearance preference: {0}", exception.Message);
        }
    }

    private Appearance ReadAppearance()
    {
        try
        {
            return File.ReadAllText(_appearancePath).Trim() switch
            {
                "light" => Appearance.Light,
                "dark" => Appearance.Dark,
                _ => Appearance.System
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Appearance.System;
        }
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
