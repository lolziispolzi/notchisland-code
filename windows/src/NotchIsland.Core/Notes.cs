using System.Text.Json;

namespace NotchIsland.Core;

public enum NoteColor { Yellow, Pink, Blue, Green, Purple }

public static class NoteColorInfo
{
    public static string Hex(this NoteColor color) => color switch
    {
        NoteColor.Yellow => "#FFD640",
        NoteColor.Pink => "#FF7399",
        NoteColor.Blue => "#59A6FF",
        NoteColor.Green => "#66D980",
        _ => "#B380FF",
    };
}

public sealed record Note
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Text { get; init; } = "";
    public NoteColor Color { get; init; } = NoteColor.Yellow;
    /// <summary>Pinned notes are "important": they stay at the top of the list.</summary>
    public bool IsPinned { get; init; }
    public DateTime UpdatedAt { get; init; } = DateTime.Now;

    /// <summary>First non-empty line, shortened.</summary>
    public string Title
    {
        get
        {
            var line = Text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            if (line is null) return "New Note";
            return line.Length > 40 ? line[..40] + "…" : line;
        }
    }
}

/// <summary>Sticky notes, saved as JSON in %APPDATA%\NotchIsland\notes.json. Notes never leave this PC.</summary>
public sealed class NotesStore
{
    private readonly string _path;
    public List<Note> Notes { get; private set; } = new();
    public Guid? SelectedId { get; set; }
    public event Action? Changed;

    public NotesStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                Notes = Sorted(JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(path), AppSettings.JsonOptions) ?? new());
        }
        catch (Exception)
        {
            Notes = new();
        }
        SelectedId = Notes.FirstOrDefault()?.Id;
    }

    public Note? Selected => Notes.FirstOrDefault(n => n.Id == SelectedId);
    public Note? Find(Guid id) => Notes.FirstOrDefault(n => n.Id == id);

    public Note Add()
    {
        var note = new Note();
        Notes.Insert(Notes.Count(n => n.IsPinned), note);
        SelectedId = note.Id;
        Save();
        return note;
    }

    public void UpdateText(Guid id, string text) => Update(id, n => n with { Text = text, UpdatedAt = DateTime.Now }, resort: false);
    public void SetColor(Guid id, NoteColor color) => Update(id, n => n with { Color = color }, resort: false);
    public void TogglePin(Guid id) => Update(id, n => n with { IsPinned = !n.IsPinned }, resort: true);

    public void Delete(Guid id)
    {
        var index = Notes.FindIndex(n => n.Id == id);
        if (index < 0) return;
        Notes.RemoveAt(index);
        if (SelectedId == id) SelectedId = Notes.Count == 0 ? null : Notes[Math.Min(index, Notes.Count - 1)].Id;
        Save();
    }

    private void Update(Guid id, Func<Note, Note> change, bool resort)
    {
        var index = Notes.FindIndex(n => n.Id == id);
        if (index < 0) return;
        Notes[index] = change(Notes[index]);
        if (resort) Notes = Sorted(Notes);
        Save();
    }

    /// <summary>Pinned first, then most recently edited.</summary>
    public static List<Note> Sorted(IEnumerable<Note> notes) =>
        notes.OrderByDescending(n => n.IsPinned).ThenByDescending(n => n.UpdatedAt).ToList();

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Notes, AppSettings.JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch (IOException)
        {
        }
        Changed?.Invoke();
    }
}

public static class ShelfLogic
{
    /// <summary>"report.pdf" becomes "report 2.pdf", "report 3.pdf", … if the name is taken.</summary>
    public static string UniqueDestination(string source, string folder, Func<string, bool>? exists = null)
    {
        exists ??= p => File.Exists(p) || Directory.Exists(p);
        var name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var ext = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var candidate = Path.Combine(folder, name);
        for (var n = 2; exists(candidate); n++)
        {
            candidate = Path.Combine(folder, $"{stem} {n}{ext}");
        }
        return candidate;
    }

    public static string CountLabel(int count) => count == 1 ? "1 item" : $"{count} items";
}
