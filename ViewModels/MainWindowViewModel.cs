using System;
using System.Text;
using System.Threading;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using weeky_notes.Services;

namespace weeky_notes.ViewModels;

/// <summary>
/// ViewModel for the main application window.
///
/// Responsibilities:
///   - Exposes the active day and its note content to the View via observable properties.
///   - Loads the correct note from SQLite whenever the user switches days.
///   - Saves the current note to SQLite on a 1-second debounce after each keystroke,
///     and immediately on any day switch so no content is ever lost.
///   - Keeps the StatusBar text up-to-date with load / save / idle states.
///   - Generates a formatted weekly summary report and exposes clipboard-copy support.
/// </summary>
public partial class MainWindowViewModel : ViewModelBase
{
    // ── Dependencies ───────────────────────────────────────────────────────────

    private readonly DatabaseService _db;

    // ── Auto-save debounce timer ───────────────────────────────────────────────
    // The timer is reset on every keystroke. It only fires 1 second after the
    // user stops typing, preventing a DB write on every single character.

    private Timer? _debounceTimer;
    private const int DebounceMs = 1000; // 1 second quiet period before save

    // ── Observable properties ──────────────────────────────────────────────────

    [ObservableProperty]
    private string _selectedDay = string.Empty;

    /// <summary>
    /// The raw text in the editor TextBox.
    /// The setter arms the debounce timer so each change schedules (or re-schedules)
    /// an auto-save without blocking the UI thread.
    /// </summary>
    private string _currentNoteContent = string.Empty;
    public string CurrentNoteContent
    {
        get => _currentNoteContent;
        set
        {
            // Only act if the content actually changed (avoids spurious saves on
            // programmatic loads triggering the setter).
            if (SetProperty(ref _currentNoteContent, value))
            {
                // Don't auto-save while we are in the middle of loading a day's note.
                if (!_isLoading)
                    ArmDebounceTimer();
            }
        }
    }

    [ObservableProperty]
    private string _statusMessage = "Ready";

    // ── Summary panel observable properties ───────────────────────────────────

    /// <summary>
    /// Controls whether the Summary panel is shown instead of the note editor.
    /// Bound to the IsVisible properties of both panels in the XAML.
    /// </summary>
    [ObservableProperty]
    private bool _isSummaryVisible;

    /// <summary>
    /// The compiled Markdown-formatted summary report.
    /// Bound to the read-only summary TextBox.
    /// </summary>
    [ObservableProperty]
    private string _weeklySummaryText = string.Empty;

    /// <summary>
    /// Feedback label shown beneath the Copy button ("Copied!" flash).
    /// </summary>
    [ObservableProperty]
    private string _copyButtonLabel = "Copy to Clipboard";

    // ── Active-tab highlight brushes ───────────────────────────────────────────
    // One brush per day keeps the binding simple — no value converter needed.

    private static readonly IBrush ActiveBrush   = new SolidColorBrush(Color.Parse("#27272A"));
    private static readonly IBrush SummaryBrush  = new SolidColorBrush(Color.Parse("#27272A"));
    private static readonly IBrush DefaultBrush  = Brushes.Transparent;

    [ObservableProperty] private IBrush _activeDayBackground_Monday    = DefaultBrush;
    [ObservableProperty] private IBrush _activeDayBackground_Tuesday   = DefaultBrush;
    [ObservableProperty] private IBrush _activeDayBackground_Wednesday = DefaultBrush;
    [ObservableProperty] private IBrush _activeDayBackground_Thursday  = DefaultBrush;
    [ObservableProperty] private IBrush _activeDayBackground_Friday    = DefaultBrush;
    [ObservableProperty] private IBrush _activeDayBackground_Summary   = DefaultBrush;

    // ── Internal state ─────────────────────────────────────────────────────────

    /// <summary>
    /// Guards against the <see cref="CurrentNoteContent"/> setter arming the debounce
    /// timer while we are programmatically populating the editor from the database.
    /// </summary>
    private bool _isLoading;

    // ── Constructor ────────────────────────────────────────────────────────────

    public MainWindowViewModel(DatabaseService db)
    {
        _db = db;

        // Open the app on today's working day, or Monday if it's a weekend.
        string today = DateTime.Now.DayOfWeek switch
        {
            System.DayOfWeek.Tuesday   => "Tuesday",
            System.DayOfWeek.Wednesday => "Wednesday",
            System.DayOfWeek.Thursday  => "Thursday",
            System.DayOfWeek.Friday    => "Friday",
            _                          => "Monday"   // Saturday, Sunday → Monday
        };

        // SelectDay performs the first DB load; call it to keep startup DRY.
        SelectDay(today);
    }

    // ── Commands ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Switches the active day.
    /// Saves the current day's content first, then loads the new day from the DB.
    /// </summary>
    [RelayCommand]
    private void SelectDay(string day)
    {
        // Save the currently-displayed note before leaving (covers the case where
        // the debounce timer hasn't fired yet).
        if (!string.IsNullOrEmpty(SelectedDay) && !IsSummaryVisible)
            FlushSave(SelectedDay, _currentNoteContent);

        // Hide the summary panel whenever a day tab is clicked.
        IsSummaryVisible = false;

        // Update sidebar highlight.
        SelectedDay = day;
        UpdateTabHighlights(day);

        // Load note from DB (suppressing the debounce guard).
        LoadNoteForDay(day);
    }

    /// <summary>Clears the active day's content in the editor and the database.</summary>
    [RelayCommand]
    private void ClearCurrentDay()
    {
        // Cancel any pending debounce first so it doesn't undo the clear.
        CancelDebounceTimer();

        _isLoading = true;
        CurrentNoteContent = string.Empty;
        _isLoading = false;

        // Persist the empty state immediately.
        FlushSave(SelectedDay, string.Empty);
        StatusMessage = $"{SelectedDay} cleared";
    }

    /// <summary>
    /// Generates the weekly summary report and switches to the Summary panel.
    /// Queries all five days from the database, then formats each as a Markdown section.
    /// </summary>
    [RelayCommand]
    private void GenerateWeeklyReport()
    {
        // Save any in-flight edits so the report reflects the very latest content.
        if (!IsSummaryVisible && !string.IsNullOrEmpty(SelectedDay))
        {
            CancelDebounceTimer();
            FlushSave(SelectedDay, _currentNoteContent);
        }

        StatusMessage = "Generating weekly summary…";

        try
        {
            var notes = _db.GetAllNotes();

            string weekLabel = GetIsoWeekLabel();
            var sb = new StringBuilder();

            sb.AppendLine($"weeky-notes — {weekLabel}");
            sb.AppendLine();

            var days = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" };

            foreach (var day in days)
            {
                var note = notes.Find(n =>
                    string.Equals(n.DayOfWeek, day, StringComparison.OrdinalIgnoreCase));

                sb.AppendLine($"•  {day}");

                if (note is null || string.IsNullOrWhiteSpace(note.Content))
                {
                    sb.AppendLine("   - No notes recorded.");
                }
                else
                {
                    var lines = note.Content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var line in lines)
                    {
                        var trimmedLine = line.Trim();
                        if (string.IsNullOrEmpty(trimmedLine)) continue;

                        // Clean up any existing bullet/list characters to avoid double bullets
                        var cleanLine = trimmedLine;
                        if (cleanLine.StartsWith("- ") || cleanLine.StartsWith("* ") || cleanLine.StartsWith("• "))
                        {
                            cleanLine = cleanLine.Substring(2);
                        }
                        else if (cleanLine.StartsWith("-") || cleanLine.StartsWith("*") || cleanLine.StartsWith("•"))
                        {
                            cleanLine = cleanLine.Substring(1);
                        }

                        sb.AppendLine($"   - {cleanLine.Trim()}");
                    }
                }
                sb.AppendLine();
            }

            WeeklySummaryText = sb.ToString().TrimEnd();

            // Switch to the summary panel.
            IsSummaryVisible = true;
            CopyButtonLabel  = "Copy to Clipboard";
            UpdateTabHighlights("Summary");
            StatusMessage = "weeky-notes summary ready";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Summary failed: {ex.Message}";
        }
    }

    /// <summary>
    /// Copies <see cref="WeeklySummaryText"/> to the system clipboard.
    /// Uses Avalonia's built-in clipboard API (async, but fire-and-forget is safe here).
    /// </summary>
    [RelayCommand]
    private async System.Threading.Tasks.Task CopyToClipboard()
    {
        try
        {
            // Retrieve the clipboard from the active top-level window.
            var clipboard = GetClipboard();
            if (clipboard is null)
            {
                StatusMessage = "Clipboard unavailable";
                return;
            }

            // Avalonia 12 clipboard API: wrap text in a DataTransferItem,
            // add it to a DataTransfer container, then push to the clipboard.
            var item = Avalonia.Input.DataTransferItem.CreateText(WeeklySummaryText);
            var data = new Avalonia.Input.DataTransfer();
            data.Add(item);
            await clipboard.SetDataAsync(data);

            // Flash the button label as confirmation.
            CopyButtonLabel = "Copied! ✓";
            StatusMessage   = "Summary copied to clipboard";

            // Reset the label after 2 seconds.
            await System.Threading.Tasks.Task.Delay(2000);
            CopyButtonLabel = "Copy to Clipboard";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Copy failed: {ex.Message}";
        }
    }

    /// <summary>
    /// Performs a final synchronous save and shuts down the application.
    /// Wired to File → Exit and to the window's Closing event in App.axaml.cs.
    /// </summary>
    [RelayCommand]
    public void Exit()
    {
        // Ensure any pending keystroke content is written before the process ends.
        CancelDebounceTimer();
        if (!IsSummaryVisible)
            FlushSave(SelectedDay, _currentNoteContent);

        if (Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    /// <summary>Placeholder — an About dialog will be added in a later step.</summary>
    [RelayCommand]
    private void About()
    {
        StatusMessage = "weeky-notes — lightweight offline note-taking app v1.0";
    }

    // ── Private helpers ────────────────────────────────────────────────────────

    /// <summary>
    /// Reads the note for <paramref name="day"/> from the database and
    /// populates the editor, skipping the debounce guard while doing so.
    /// </summary>
    private void LoadNoteForDay(string day)
    {
        StatusMessage = $"Loading {day}…";

        _isLoading = true;
        try
        {
            var note = _db.GetNoteByDay(day);
            CurrentNoteContent = note?.Content ?? string.Empty;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading {day}: {ex.Message}";
            return;
        }
        finally
        {
            _isLoading = false;
        }

        StatusMessage = string.IsNullOrEmpty(CurrentNoteContent)
            ? $"{day} — start typing to create a note"
            : $"{day} loaded";
    }

    /// <summary>
    /// Writes <paramref name="content"/> for <paramref name="day"/> to the database
    /// synchronously. Updates the StatusBar with "Saving…" → "Saved ✓" feedback.
    /// Safe to call from any thread (Dispatcher.UIThread.Post for StatusMessage).
    /// </summary>
    private void FlushSave(string day, string content)
    {
        if (string.IsNullOrEmpty(day)) return;

        SetStatus("Saving…");
        try
        {
            _db.SaveOrUpdateNote(day, content);
            SetStatus($"Saved  ✓  {DateTime.Now:HH:mm:ss}");
        }
        catch (Exception ex)
        {
            SetStatus($"Save failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Arms (or re-arms) the debounce timer.
    /// Each call postpones the actual save by another <see cref="DebounceMs"/> ms.
    /// </summary>
    private void ArmDebounceTimer()
    {
        StatusMessage = "Unsaved changes…";

        if (_debounceTimer is null)
        {
            // First keystroke since last save — create the timer.
            _debounceTimer = new Timer(OnDebounceElapsed, null, DebounceMs, Timeout.Infinite);
        }
        else
        {
            // Subsequent keystroke — reset the countdown.
            _debounceTimer.Change(DebounceMs, Timeout.Infinite);
        }
    }

    /// <summary>
    /// Invoked by the timer on a thread-pool thread after <see cref="DebounceMs"/> ms
    /// of silence. Captures the current content snapshot and saves it.
    /// </summary>
    private void OnDebounceElapsed(object? _)
    {
        // Snapshot on the timer thread; the actual DB call is quick enough to run here.
        string day     = SelectedDay;
        string content = _currentNoteContent;

        FlushSave(day, content);

        // The timer is one-shot (Infinite period) so it won't fire again until
        // ArmDebounceTimer re-arms it on the next keystroke.
    }

    /// <summary>Cancels any pending debounce without triggering a save.</summary>
    private void CancelDebounceTimer()
    {
        _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// Sets <see cref="StatusMessage"/> thread-safely.
    /// If called from the timer thread-pool thread, it marshals onto the UI thread.
    /// </summary>
    private void SetStatus(string message)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            StatusMessage = message;
        }
        else
        {
            Dispatcher.UIThread.Post(() => StatusMessage = message);
        }
    }

    /// <summary>
    /// Resets all tab background brushes, then sets the active one for <paramref name="day"/>.
    /// Passing "Summary" activates the summary button highlight.
    /// </summary>
    private void UpdateTabHighlights(string day)
    {
        ActiveDayBackground_Monday    = DefaultBrush;
        ActiveDayBackground_Tuesday   = DefaultBrush;
        ActiveDayBackground_Wednesday = DefaultBrush;
        ActiveDayBackground_Thursday  = DefaultBrush;
        ActiveDayBackground_Friday    = DefaultBrush;
        ActiveDayBackground_Summary   = DefaultBrush;

        switch (day)
        {
            case "Monday":    ActiveDayBackground_Monday    = ActiveBrush;  break;
            case "Tuesday":   ActiveDayBackground_Tuesday   = ActiveBrush;  break;
            case "Wednesday": ActiveDayBackground_Wednesday = ActiveBrush;  break;
            case "Thursday":  ActiveDayBackground_Thursday  = ActiveBrush;  break;
            case "Friday":    ActiveDayBackground_Friday    = ActiveBrush;  break;
            case "Summary":   ActiveDayBackground_Summary   = SummaryBrush; break;
        }
    }

    /// <summary>
    /// Returns the clipboard from the currently focused Avalonia top-level window.
    /// This avoids a hard dependency on a specific Window instance in the ViewModel.
    /// </summary>
    private static Avalonia.Input.Platform.IClipboard? GetClipboard()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow?.Clipboard;
        }
        return null;
    }

    /// <summary>
    /// Builds a human-readable ISO week label, e.g. "Week 27 · Jun 2026".
    /// Uses ISO 8601 week numbering (Monday = first day).
    /// </summary>
    private static string GetIsoWeekLabel()
    {
        var today   = DateTime.Now;
        var cal     = System.Globalization.CultureInfo.InvariantCulture.Calendar;
        int weekNum = cal.GetWeekOfYear(
            today,
            System.Globalization.CalendarWeekRule.FirstFourDayWeek,
            System.DayOfWeek.Monday);

        return $"Week {weekNum} · {today:MMM yyyy}";
    }
}
