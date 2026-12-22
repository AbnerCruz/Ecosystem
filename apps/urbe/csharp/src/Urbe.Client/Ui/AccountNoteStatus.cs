namespace Urbe.Client.Ui;

/// <summary>Account sync state for a specific persisted note revision. LocalOnly includes notes outside the binding.</summary>
internal enum AccountNoteStatus { LocalOnly, Pending, Offline, Syncing, Confirmed, Error, Conflict }
