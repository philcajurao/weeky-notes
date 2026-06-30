using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using weeky_notes.Services;
using weeky_notes.ViewModels;
using weeky_notes.Views;

namespace weeky_notes;

public partial class App : Application
{
    // ── Singleton service held at app-level so it can be disposed on exit ──────
    private DatabaseService? _databaseService;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Create the database service once; it opens the SQLite connection
            // and ensures the Notes table exists.
            _databaseService = new DatabaseService();

            var viewModel = new MainWindowViewModel(_databaseService);

            desktop.MainWindow = new MainWindow
            {
                DataContext = viewModel,
            };

            // Perform a final save before the process exits when the user
            // closes the window or calls File → Exit.
            desktop.ShutdownRequested += (_, _) =>
            {
                viewModel.ExitCommand.Execute(null);
            };

            // Dispose the DB connection after Avalonia has finished shutting down.
            desktop.Exit += (_, _) =>
            {
                _databaseService?.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
