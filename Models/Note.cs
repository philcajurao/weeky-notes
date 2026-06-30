using SQLite;
using System;

namespace weeky_notes.Models
{
    /// <summary>
    /// Represents a single day's note entry stored in the local SQLite database.
    /// </summary>
    [Table("Notes")]
    public class Note
    {
        /// <summary>
        /// Auto-incremented primary key.
        /// </summary>
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        /// <summary>
        /// The date this note was created or last updated (UTC).
        /// </summary>
        public DateTime NoteDate { get; set; }

        /// <summary>
        /// The day of the week this note belongs to (e.g. "Monday").
        /// Used as the logical key for lookup and upsert operations.
        /// </summary>
        [Indexed]
        public string DayOfWeek { get; set; } = string.Empty;

        /// <summary>
        /// The markdown or plain-text content of the note.
        /// </summary>
        public string Content { get; set; } = string.Empty;
    }
}
