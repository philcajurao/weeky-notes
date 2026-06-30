using SQLite;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using weeky_notes.Models;

namespace weeky_notes.Services
{
    /// <summary>
    /// Handles all SQLite database operations for the weeky-notes app.
    /// The database file is stored in the user's local application data folder,
    /// ensuring it persists across sessions without requiring elevated permissions.
    /// </summary>
    public class DatabaseService : IDisposable
    {
        // ── Configuration ────────────────────────────────────────────────────────

        private const string DatabaseFileName = "notes.db";

        /// <summary>
        /// Resolves the full path to the database file.
        /// On Windows this is typically:
        ///   %LOCALAPPDATA%\weeky-notes\notes.db
        /// </summary>
        private static string DatabasePath
        {
            get
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "weeky-notes");

                // Ensure the directory exists before SQLite tries to open the file.
                Directory.CreateDirectory(folder);

                return Path.Combine(folder, DatabaseFileName);
            }
        }

        // ── Connection ───────────────────────────────────────────────────────────

        private readonly SQLiteConnection _db;

        /// <summary>
        /// Initialises the service, opens (or creates) the database file,
        /// and ensures the Notes table exists.
        /// </summary>
        public DatabaseService()
        {
            _db = new SQLiteConnection(DatabasePath);
            InitialiseSchema();
        }

        // ── Schema ───────────────────────────────────────────────────────────────

        /// <summary>
        /// Creates the Notes table if it does not already exist.
        /// sqlite-net-pcl uses reflection on the <see cref="Note"/> attributes
        /// to generate the CREATE TABLE statement automatically.
        /// </summary>
        private void InitialiseSchema()
        {
            _db.CreateTable<Note>();
        }

        // ── Public API ───────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the note for the given day of the week, or <c>null</c> if none exists.
        /// </summary>
        /// <param name="day">
        ///   Full English day name, e.g. <c>"Monday"</c>, <c>"Tuesday"</c>.
        ///   Comparison is case-insensitive.
        /// </param>
        public Note? GetNoteByDay(string day)
        {
            if (string.IsNullOrWhiteSpace(day))
                throw new ArgumentException("Day name must not be empty.", nameof(day));

            // LINQ-style query compiled to a parameterised SQL statement.
            return _db.Table<Note>()
                      .FirstOrDefault(n => n.DayOfWeek.ToLower() == day.ToLower());
        }

        /// <summary>
        /// Returns all stored notes, sorted in canonical Mon–Fri order.
        /// Days with no saved note are omitted; the caller decides how to handle gaps.
        /// </summary>
        public List<Note> GetAllNotes()
        {
            // Canonical weekday order for the summary report.
            var order = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" };

            return _db.Table<Note>()
                      .ToList()
                      .OrderBy(n => Array.IndexOf(order, n.DayOfWeek))
                      .ToList();
        }

        /// <summary>
        /// Inserts a new note or updates an existing one for the given day.
        /// The <see cref="Note.NoteDate"/> is always refreshed to the current UTC time
        /// on every save so the record reflects the last-modified timestamp.
        /// </summary>
        /// <param name="day">Full English day name, e.g. <c>"Monday"</c>.</param>
        /// <param name="content">The note body text (plain text or markdown).</param>
        /// <returns>The saved <see cref="Note"/> instance.</returns>
        public Note SaveOrUpdateNote(string day, string content)
        {
            if (string.IsNullOrWhiteSpace(day))
                throw new ArgumentException("Day name must not be empty.", nameof(day));

            var existing = GetNoteByDay(day);

            if (existing is null)
            {
                // ── INSERT ────────────────────────────────────────────────────
                var newNote = new Note
                {
                    DayOfWeek = day,
                    NoteDate  = DateTime.UtcNow,
                    Content   = content
                };

                _db.Insert(newNote);
                return newNote;
            }
            else
            {
                // ── UPDATE ────────────────────────────────────────────────────
                existing.Content  = content;
                existing.NoteDate = DateTime.UtcNow;

                _db.Update(existing);
                return existing;
            }
        }

        // ── Lifecycle ────────────────────────────────────────────────────────────

        private bool _disposed;

        /// <summary>
        /// Closes the underlying database connection.
        /// Automatically called by <see cref="App"/> on application exit.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _db.Close();
            _db.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
