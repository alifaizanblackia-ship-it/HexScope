using HexScope.Native;

namespace HexScope.Core;

/// <summary>
/// An open file: its bytes, the original bytes (to see what changed),
/// and undo/redo history. Every change goes through this class.
/// </summary>
public sealed class HexDocument
{
    /// <summary>Largest file we load into memory.</summary>
    public const long MaxFileSize = 256L * 1024 * 1024;

    private readonly Stack<ByteEdit> _undo = new();
    private readonly Stack<ByteEdit> _redo = new();
    private byte[] _original;

    public byte[] Data { get; }
    public string? FilePath { get; private set; }
    public string FileName => FilePath is null ? "Untitled" : Path.GetFileName(FilePath);
    public long Length => Data.Length;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Raised after any byte changes (edit, undo or redo), with its offset.</summary>
    public event Action<long>? ByteChanged;

    public HexDocument(byte[] data, string? filePath = null)
    {
        Data = data;
        _original = (byte[])data.Clone();
        FilePath = filePath;
    }

    public static HexDocument Load(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxFileSize)
            throw new IOException($"The file is {info.Length / (1024 * 1024)} MB. HexScope opens files up to {MaxFileSize / (1024 * 1024)} MB.");
        return new HexDocument(File.ReadAllBytes(path), path);
    }

    /// <summary>True if the byte at offset differs from the file on disk.</summary>
    public bool IsModified(long offset) => Data[offset] != _original[offset];

    /// <summary>Number of bytes that differ from the file on disk (counted in assembly).</summary>
    public long ModifiedCount => Asm.CountDiff(Data, _original);

    public bool HasChanges => ModifiedCount > 0;

    /// <summary>Sets one byte, recording it for undo.</summary>
    public void SetByte(long offset, byte value)
    {
        byte old = Data[offset];
        if (old == value) return;
        Data[offset] = value;
        Record(offset, old, value);
    }

    /// <summary>Types a hex digit over the high or low half of a byte. False if c is not a hex digit.</summary>
    public bool TypeHexDigit(long offset, bool highNibble, char c)
    {
        int value = Asm.ReplaceNibble(Data[offset], highNibble, c);
        if (value < 0) return false;
        SetByte(offset, (byte)value);
        return true;
    }

    /// <summary>Sets bit (0 = lowest) of a byte to 0 or 1.</summary>
    public void WriteBit(long offset, int bit, bool value)
    {
        byte old = Data[offset];
        Asm.SetBit(Data, offset, bit, value);
        if (Data[offset] != old) Record(offset, old, Data[offset]);
    }

    /// <summary>Flips bit (0 = lowest) of a byte.</summary>
    public void FlipBit(long offset, int bit)
    {
        byte old = Data[offset];
        Asm.ToggleBit(Data, offset, bit);
        Record(offset, old, Data[offset]);
    }

    /// <summary>Undoes the last change. Returns its offset, or -1 if there was nothing to undo.</summary>
    public long Undo()
    {
        if (!_undo.TryPop(out var edit)) return -1;
        Data[edit.Offset] = edit.OldValue;
        _redo.Push(edit);
        ByteChanged?.Invoke(edit.Offset);
        return edit.Offset;
    }

    /// <summary>Redoes the last undone change. Returns its offset, or -1.</summary>
    public long Redo()
    {
        if (!_redo.TryPop(out var edit)) return -1;
        Data[edit.Offset] = edit.NewValue;
        _undo.Push(edit);
        ByteChanged?.Invoke(edit.Offset);
        return edit.Offset;
    }

    /// <summary>
    /// Writes the bytes to path (default: the file it came from).
    /// The first time a file is overwritten, the original is kept as "name.bak".
    /// Returns the backup path if one was made.
    /// </summary>
    public string? Save(string? path = null)
    {
        path ??= FilePath ?? throw new InvalidOperationException("No file name.");
        string? backup = null;
        if (File.Exists(path))
        {
            string bak = path + ".bak";
            if (!File.Exists(bak))
            {
                File.Copy(path, bak);
                backup = bak;
            }
        }
        File.WriteAllBytes(path, Data);
        FilePath = path;
        _original = (byte[])Data.Clone();
        _undo.Clear();
        _redo.Clear();
        return backup;
    }

    private void Record(long offset, byte oldValue, byte newValue)
    {
        _undo.Push(new ByteEdit(offset, oldValue, newValue));
        _redo.Clear();
        ByteChanged?.Invoke(offset);
    }

    private readonly record struct ByteEdit(long Offset, byte OldValue, byte NewValue);
}
