using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using HexScope.Controls;
using HexScope.Core;
using HexScope.Native;

namespace HexScope;

public partial class MainWindow : Window
{
    private const int MaxMatches = 10_000;
    private const int MaxListedMatches = 1_000;
    private static readonly int[] RowSizes = [4, 8, 16];

    private HexDocument? _doc;
    private long _modifiedCount;

    // Search state: the last parsed pattern and all its matches (sorted).
    private string _patternKey = "";
    private byte[]? _pattern;
    private readonly List<long> _matches = [];

    private bool _syncingScroll;
    private bool _updatingConverter;
    private bool _closeConfirmed;
    private int _analysisVersion;
    private readonly DispatcherTimer _analysisTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    public MainWindow() : this(null) { }

    public MainWindow(string? startupFile)
    {
        InitializeComponent();
        WireEvents();

        string? backendError = Asm.CheckLoaded();
        string libName = OperatingSystem.IsWindows() ? "AsmCore.dll" : "libAsmCore.so";
        if (backendError is null)
        {
            long v = Asm.Version;
            BackendStatus.Text = $"Assembly backend: {libName} v{v >> 8}.{v & 0xFF}";
        }
        else
        {
            BackendStatus.Text = "Assembly backend: not loaded";
            BackendErrorText.Text = $"The assembly library ({libName}) could not be loaded, so files can't be opened.\n\n{backendError}";
            BackendErrorText.IsVisible = true;
            OpenButton.IsEnabled = EmptyOpenButton.IsEnabled = false;
        }

        UpdateAll();
        if (startupFile is not null && backendError is null)
            Opened += async (_, _) => await OpenPathAsync(startupFile);
    }

    // =====================================================================
    //  Wiring
    // =====================================================================

    private void WireEvents()
    {
        OpenButton.Click += async (_, _) => await OpenAsync();
        EmptyOpenButton.Click += async (_, _) => await OpenAsync();
        SaveButton.Click += async (_, _) => await SaveAsync();
        SaveAsButton.Click += async (_, _) => await SaveAsAsync();
        UndoButton.Click += (_, _) => Undo();
        RedoButton.Click += (_, _) => Redo();
        ThemeButton.Click += (_, _) => ToggleTheme();
        GotoButton.Click += (_, _) => GoToOffset();
        GotoBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { GoToOffset(); e.Handled = true; } };

        EditToggle.IsCheckedChanged += (_, _) =>
        {
            HexView.EditMode = EditToggle.IsChecked == true;
            ShowMessage(HexView.EditMode
                ? "Editing on: type in the Hex, Binary or ASCII column. Changed bytes are highlighted."
                : "Read-only: bytes can't be changed.");
            HexView.Focus();
        };
        BytesPerRowBox.SelectionChanged += (_, _) =>
        {
            if (BytesPerRowBox.SelectedIndex >= 0) HexView.BytesPerRow = RowSizes[BytesPerRowBox.SelectedIndex];
        };

        // Hex view <-> window
        HexView.CaretChanged += (_, _) => { UpdateStatus(); UpdateInspector(); };
        HexView.ScrollChanged += (_, _) => UpdateScrollBar();
        HexView.Message += (_, text) => ShowMessage(text);
        RowScrollBar.ValueChanged += (_, e) =>
        {
            if (!_syncingScroll) HexView.TopRow = (long)Math.Round(e.NewValue);
        };

        // Search
        FindNextButton.Click += (_, _) => Find(forward: true);
        FindPrevButton.Click += (_, _) => Find(forward: false);
        FindAllButton.Click += (_, _) => FindAll();
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Find(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        };
        SearchModeBox.SelectionChanged += (_, _) =>
        {
            SearchBox.Watermark = SearchModeBox.SelectedIndex switch
            {
                1 => "PNG",
                2 => "01010000 01001110",
                _ => "50 4E 47",
            };
        };
        MatchList.SelectionChanged += (_, _) =>
        {
            int i = MatchList.SelectedIndex;
            if (i >= 0 && i < _matches.Count && _pattern is not null)
                HexView.SelectRange(_matches[i], _pattern.Length);
        };

        // Inspector + converter
        LittleEndianRadio.IsCheckedChanged += (_, _) => UpdateInspector();
        DecBox.TextChanged += (_, _) => ConverterInput(DecBox, 10);
        HexBox.TextChanged += (_, _) => ConverterInput(HexBox, 16);
        BinBox.TextChanged += (_, _) => ConverterInput(BinBox, 2);
        FromSelectionButton.Click += (_, _) => LoadConverterFromSelection();

        // Drag and drop a file onto the window
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            string? path = e.DataTransfer.TryGetFile()?.TryGetLocalPath();
            if (path is not null && OpenButton.IsEnabled && await ConfirmDiscardAsync())
                await OpenPathAsync(path);
        });

        _analysisTimer.Tick += (_, _) =>
        {
            _analysisTimer.Stop();
            StartAnalysis();
            RefreshSearch();
        };
        _messageTimer.Tick += (_, _) =>
        {
            _messageTimer.Stop();
            MessageStatus.Text = "";
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.O when ctrl: _ = OpenAsync(); break;
            case Key.S when ctrl && shift: _ = SaveAsAsync(); break;
            case Key.S when ctrl: _ = SaveAsync(); break;
            case Key.Z when ctrl && shift: Redo(); break;
            case Key.Z when ctrl: Undo(); break;
            case Key.Y when ctrl: Redo(); break;
            case Key.E when ctrl: EditToggle.IsChecked = EditToggle.IsChecked != true; break;
            case Key.F when ctrl: SearchBox.Focus(); SearchBox.SelectAll(); break;
            case Key.G when ctrl: GotoBox.Focus(); GotoBox.SelectAll(); break;
            case Key.F3: Find(forward: !shift); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || _doc is null || !_doc.HasChanges) return;
        e.Cancel = true;
        if (await ConfirmDiscardAsync())
        {
            _closeConfirmed = true;
            Close();
        }
    }

    // =====================================================================
    //  Open / save
    // =====================================================================

    private async Task OpenAsync()
    {
        if (!OpenButton.IsEnabled || !await ConfirmDiscardAsync()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a file",
            AllowMultiple = false,
        });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is not null) await OpenPathAsync(path);
    }

    private async Task OpenPathAsync(string path)
    {
        try
        {
            var doc = await Task.Run(() => HexDocument.Load(path));
            SetDocument(doc);
            ShowMessage($"Opened {doc.FileName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await Dialogs.AskAsync(this, "Can't open the file", ex.Message, "OK");
        }
    }

    private void SetDocument(HexDocument doc)
    {
        if (_doc is not null) _doc.ByteChanged -= OnByteChanged;
        _doc = doc;
        _doc.ByteChanged += OnByteChanged;
        _modifiedCount = 0;
        ClearSearch("");
        HexView.Document = doc;
        EmptyState.IsVisible = false;
        UpdateFileInfo();
        StartAnalysis();
        UpdateAll();
        HexView.Focus();
    }

    /// <summary>If there are unsaved changes, asks what to do. False = stop.</summary>
    private async Task<bool> ConfirmDiscardAsync()
    {
        if (_doc is null || !_doc.HasChanges) return true;
        int choice = await Dialogs.AskAsync(this, "Unsaved changes",
            $"{_doc.FileName} has {_doc.ModifiedCount:N0} changed byte(s). Save them first?",
            "Save", "Don't save", "Cancel");
        return choice switch
        {
            0 => await SaveAsync(),
            1 => true,
            _ => false,
        };
    }

    private async Task<bool> SaveAsync()
    {
        if (_doc is null) return false;
        if (_doc.FilePath is null) return await SaveAsAsync();
        long changed = _doc.ModifiedCount;
        if (changed == 0)
        {
            ShowMessage("No changes to save.");
            return true;
        }
        bool backupExists = File.Exists(_doc.FilePath + ".bak");
        string message = $"Write {changed:N0} changed byte(s) to {_doc.FileName}? " + (backupExists
            ? $"A backup ({_doc.FileName}.bak) already exists and is kept as it is."
            : $"The original file will be kept as {_doc.FileName}.bak.");
        if (await Dialogs.AskAsync(this, "Save changes", message, "Save", "Cancel") != 0) return false;
        return await WriteAsync(null);
    }

    private async Task<bool> SaveAsAsync()
    {
        if (_doc is null) return false;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save as",
            SuggestedFileName = _doc.FileName,
            ShowOverwritePrompt = true,
        });
        string? path = file?.TryGetLocalPath();
        return path is not null && await WriteAsync(path);
    }

    private async Task<bool> WriteAsync(string? path)
    {
        try
        {
            string? backup = _doc!.Save(path);
            ShowMessage(backup is null ? $"Saved {_doc.FileName}." : $"Saved. Original kept as {Path.GetFileName(backup)}.");
            _modifiedCount = 0;
            UpdateFileInfo();
            UpdateAll();
            HexView.InvalidateVisual();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.AskAsync(this, "Couldn't save", ex.Message, "OK");
            return false;
        }
    }

    // =====================================================================
    //  Editing
    // =====================================================================

    private void OnByteChanged(long offset)
    {
        // Counting changed bytes scans the whole file (assembly CountDiff):
        // instant for normal files, done after a short pause for big ones.
        if (_doc!.Length <= 16 * 1024 * 1024) _modifiedCount = _doc.ModifiedCount;
        _analysisTimer.Stop();
        _analysisTimer.Start();
        UpdateAll();
    }

    private void Undo()
    {
        if (_doc is null) return;
        long offset = _doc.Undo();
        if (offset < 0) { ShowMessage("Nothing to undo."); return; }
        HexView.GoTo(offset);
        ShowMessage($"Undid the change at 0x{Hex8(offset)}.");
    }

    private void Redo()
    {
        if (_doc is null) return;
        long offset = _doc.Redo();
        if (offset < 0) { ShowMessage("Nothing to redo."); return; }
        HexView.GoTo(offset);
        ShowMessage($"Redid the change at 0x{Hex8(offset)}.");
    }

    private void GoToOffset()
    {
        if (_doc is null) return;
        string text = GotoBox.Text?.Trim() ?? "";
        if (text.Length == 0) return;
        ulong? value;
        string? error;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            value = NumberConverter.Parse(text, 16, out error);
        else if (text.EndsWith('h') || text.EndsWith('H'))
            value = NumberConverter.Parse(text[..^1], 16, out error);
        else if (text.Any(char.IsAsciiLetter))
            value = NumberConverter.Parse(text, 16, out error);
        else
            value = NumberConverter.Parse(text, 10, out error);

        if (value is null)
        {
            ShowMessage($"Go to: {error}");
            return;
        }
        if (_doc.Length == 0 || value.Value >= (ulong)_doc.Length)
        {
            ShowMessage(_doc.Length == 0 ? "The file is empty." : $"Past the end of the file. The last byte is at 0x{Hex8(_doc.Length - 1)}.");
            return;
        }
        HexView.GoTo((long)value.Value);
        HexView.Focus();
    }

    // =====================================================================
    //  Search (all searching is done by the assembly FindBytes routines)
    // =====================================================================

    /// <summary>Parses the search box and finds every match. False if there's nothing valid to search for.</summary>
    private bool PrepareSearch()
    {
        if (_doc is null) return false;
        var mode = (SearchMode)Math.Max(0, SearchModeBox.SelectedIndex);
        string input = SearchBox.Text ?? "";
        string key = $"{mode}:{input}";
        if (key == _patternKey && _pattern is not null) return true;

        byte[]? pattern = SearchPattern.Parse(input, mode, out string? error);
        if (pattern is null)
        {
            ClearSearch(error ?? "");
            return false;
        }

        _pattern = pattern;
        _patternKey = key;
        _matches.Clear();
        byte[] data = _doc.Data;
        long pos = 0;
        while (pos + pattern.Length <= data.Length && _matches.Count < MaxMatches)
        {
            long i = Asm.Find(data.AsSpan((int)pos), pattern);
            if (i < 0) break;
            _matches.Add(pos + i);
            pos += i + 1;
        }
        HexView.SetMatches(_matches, pattern.Length);
        MatchList.ItemsSource = null;
        MatchList.IsVisible = false;
        return true;
    }

    private void Find(bool forward)
    {
        if (!PrepareSearch()) return;
        byte[] data = _doc!.Data, pattern = _pattern!;
        if (_matches.Count == 0)
        {
            SearchResultText.Text = $"Not found: {Asm.ToHex(pattern.AsSpan(0, Math.Min(pattern.Length, 16)))}{(pattern.Length > 16 ? " …" : "")}";
            return;
        }

        long current = HexView.SelectionStart;
        long target;
        if (forward)
        {
            long start = Math.Min(current + 1, data.Length);
            long i = Asm.Find(data.AsSpan((int)start), pattern);
            target = i >= 0 ? start + i : Asm.Find(data, pattern); // wrap to the start
        }
        else
        {
            long end = Math.Min(data.Length, current + pattern.Length - 1);
            long i = Asm.FindLast(data.AsSpan(0, (int)end), pattern);
            target = i >= 0 ? i : Asm.FindLast(data, pattern); // wrap to the end
        }

        HexView.SelectRange(target, pattern.Length);
        int index = _matches.BinarySearch(target);
        SearchResultText.Text = index >= 0
            ? $"Match {index + 1:N0} of {MatchCountText()} · at 0x{Hex8(target)}"
            : $"Match at 0x{Hex8(target)}";
    }

    private void FindAll()
    {
        if (!PrepareSearch()) return;
        if (_matches.Count == 0)
        {
            SearchResultText.Text = "No matches.";
            return;
        }
        SearchResultText.Text = $"{MatchCountText()} match{(_matches.Count == 1 ? "" : "es")}" +
                                (_matches.Count > MaxListedMatches ? $" · listing the first {MaxListedMatches:N0}" : "") +
                                ". Click one to jump to it.";
        MatchList.ItemsSource = _matches.Take(MaxListedMatches)
            .Select((m, i) => $"{i + 1,5}.  0x{Hex8(m)}   ({m:N0})")
            .ToList();
        MatchList.IsVisible = true;
    }

    /// <summary>After an edit, finds the current pattern again so the highlights stay correct.</summary>
    private void RefreshSearch()
    {
        if (_pattern is null) return;
        bool listed = MatchList.IsVisible;
        _patternKey = "";
        if (!PrepareSearch()) return;
        if (listed) FindAll();
        else SearchResultText.Text = $"{MatchCountText()} match{(_matches.Count == 1 ? "" : "es")} (updated after the edit).";
    }

    private string MatchCountText() =>
        _matches.Count >= MaxMatches ? $"{MaxMatches:N0}+" : _matches.Count.ToString("N0");

    private void ClearSearch(string message)
    {
        _pattern = null;
        _patternKey = "";
        _matches.Clear();
        HexView.SetMatches([], 0);
        MatchList.ItemsSource = null;
        MatchList.IsVisible = false;
        SearchResultText.Text = message;
    }

    // =====================================================================
    //  Number converter
    // =====================================================================

    private void ConverterInput(TextBox source, int numberBase)
    {
        if (_updatingConverter) return;
        string text = source.Text ?? "";
        if (string.IsNullOrWhiteSpace(text))
        {
            SetConverterTexts(null, source);
            ConverterInfoText.Text = "";
            ConverterErrorText.IsVisible = false;
            return;
        }
        ulong? value = NumberConverter.Parse(text, numberBase, out string? error);
        if (value is null)
        {
            ConverterErrorText.Text = error;
            ConverterErrorText.IsVisible = true;
            return;
        }
        ShowConverterValue(value.Value, source);
    }

    private void ShowConverterValue(ulong value, TextBox? except)
    {
        SetConverterTexts(value, except);
        int bits = value == 0 ? 1 : 64 - BitOperations.LeadingZeroCount(value);
        ConverterInfoText.Text = $"As signed 64-bit: {(long)value} · uses {bits} bit{(bits == 1 ? "" : "s")}";
        ConverterErrorText.IsVisible = false;
    }

    private void SetConverterTexts(ulong? value, TextBox? except)
    {
        _updatingConverter = true;
        if (except != DecBox) DecBox.Text = value is { } d ? NumberConverter.ToDecimal(d) : "";
        if (except != HexBox) HexBox.Text = value is { } h ? NumberConverter.ToHex(h) : "";
        if (except != BinBox) BinBox.Text = value is { } b ? NumberConverter.ToBinary(b) : "";
        _updatingConverter = false;
    }

    private void LoadConverterFromSelection()
    {
        if (_doc is not { Length: > 0 }) return;
        long length = HexView.SelectionLength;
        var bytes = _doc.Data.AsSpan((int)HexView.SelectionStart);
        int size = length >= 8 ? 8 : length >= 4 ? 4 : length >= 2 ? 2 : 1;
        bool big = BigEndianRadio.IsChecked == true;
        ulong value = (ulong)Asm.ReadValue(bytes, size, signed: false, bigEndian: big);
        ShowConverterValue(value, null);
        ShowMessage($"Loaded a {size}-byte {(big ? "big" : "little")}-endian value from 0x{Hex8(HexView.SelectionStart)}.");
    }

    // =====================================================================
    //  Display updates
    // =====================================================================

    private void UpdateAll()
    {
        UpdateStatus();
        UpdateInspector();
        UpdateButtons();
        UpdateScrollBar();
    }

    private void UpdateButtons()
    {
        bool open = _doc is not null;
        SaveButton.IsEnabled = SaveAsButton.IsEnabled = open;
        UndoButton.IsEnabled = _doc?.CanUndo == true;
        RedoButton.IsEnabled = _doc?.CanRedo == true;
        FromSelectionButton.IsEnabled = _doc is { Length: > 0 };
        Title = open ? $"{(_modifiedCount > 0 ? "• " : "")}{_doc!.FileName} — HexScope" : "HexScope";
    }

    private void UpdateStatus()
    {
        if (_doc is null)
        {
            OffsetStatus.Text = "No file open";
            SelectionStatus.Text = ColumnStatus.Text = ModifiedStatus.Text = "";
            return;
        }
        if (_doc.Length == 0)
        {
            OffsetStatus.Text = "Empty file";
            SelectionStatus.Text = ColumnStatus.Text = "";
        }
        else
        {
            long caret = HexView.CaretOffset;
            OffsetStatus.Text = $"Offset 0x{Hex8(caret)} ({caret:N0})" + (HexView.CaretBit >= 0 ? $" · bit {HexView.CaretBit}" : "");
            long len = HexView.SelectionLength;
            long start = HexView.SelectionStart;
            SelectionStatus.Text = len > 1 ? $"Selected {len:N0} bytes (0x{Hex8(start)}–0x{Hex8(start + len - 1)})" : "";
            ColumnStatus.Text = HexView.ActiveColumn switch
            {
                HexColumn.Binary => "Binary column",
                HexColumn.Ascii => "ASCII column",
                _ => "Hex column",
            } + " · Tab to switch";
        }
        ModifiedStatus.Text = _modifiedCount > 0 ? $"{_modifiedCount:N0} byte{(_modifiedCount == 1 ? "" : "s")} modified" : "";
    }

    private void UpdateFileInfo()
    {
        if (_doc is null) return;
        FileNameText.Text = _doc.FileName;
        ToolTip.SetTip(FileNameText, _doc.FilePath);
        FileSizeText.Text = FormatSize(_doc.Length);
        FileTypeText.Text = FileSignatures.Detect(_doc.Data);
        SignatureText.Text = FileSignatures.SignatureHex(_doc.Data) ?? "none recognised";
    }

    /// <summary>CRC-32, histogram and entropy, worked out in the background by the assembly routines.</summary>
    private async void StartAnalysis()
    {
        if (_doc is null) return;
        var doc = _doc;
        int version = ++_analysisVersion;
        CrcText.Text = EntropyText.Text = "calculating…";
        try
        {
            var (crc, counts, entropy, modified) = await Task.Run(() =>
            {
                uint crc = Asm.Crc32(doc.Data);
                ulong[] counts = Asm.Histogram(doc.Data);
                double entropy = Asm.Entropy(counts, (ulong)doc.Length);
                return (crc, counts, entropy, doc.ModifiedCount);
            });
            if (version != _analysisVersion || doc != _doc) return; // a newer run has started
            _modifiedCount = modified;
            CrcText.Text = Asm.FormatNumber(crc, 16, 8);
            EntropyText.Text = doc.Length == 0 ? "—" : $"{entropy:0.000} bits/byte\n{EntropyMeaning(entropy)}";
            Histogram.Counts = counts;
            UpdateStatus();
            UpdateButtons();
        }
        catch (Exception ex)
        {
            CrcText.Text = EntropyText.Text = "error: " + ex.Message;
        }
    }

    private void UpdateInspector()
    {
        SelectableTextBlock[] fields = [U8Text, I8Text, U16Text, I16Text, U32Text, I32Text, U64Text, I64Text, F32Text, F64Text, BinText, CharText];
        if (_doc is not { Length: > 0 })
        {
            foreach (var f in fields) f.Text = "—";
            InspectorOffsetText.Text = "";
            return;
        }

        long offset = HexView.CaretOffset;
        bool big = BigEndianRadio.IsChecked == true;
        byte[] data = _doc.Data;
        InspectorOffsetText.Text = $"at 0x{Hex8(offset)}";

        // Every value is read by the assembly ReadValue routine (MOVZX/MOVSX/BSWAP).
        string Read(int size, bool signed)
        {
            if (offset + size > data.Length) return "—";
            long v = Asm.ReadValue(data.AsSpan((int)offset), size, signed, big);
            return signed ? v.ToString(CultureInfo.InvariantCulture) : ((ulong)v).ToString(CultureInfo.InvariantCulture);
        }

        U8Text.Text = Read(1, false);
        I8Text.Text = Read(1, true);
        U16Text.Text = Read(2, false);
        I16Text.Text = Read(2, true);
        U32Text.Text = Read(4, false);
        I32Text.Text = Read(4, true);
        U64Text.Text = Read(8, false);
        I64Text.Text = Read(8, true);
        F32Text.Text = offset + 4 <= data.Length
            ? BitConverter.Int32BitsToSingle((int)Asm.ReadValue(data.AsSpan((int)offset), 4, false, big)).ToString("G7", CultureInfo.InvariantCulture)
            : "—";
        F64Text.Text = offset + 8 <= data.Length
            ? BitConverter.Int64BitsToDouble(Asm.ReadValue(data.AsSpan((int)offset), 8, false, big)).ToString("G15", CultureInfo.InvariantCulture)
            : "—";

        byte b = data[offset];
        BinText.Text = Asm.ToBinary(data.AsSpan((int)offset, 1)) + (HexView.CaretBit >= 0 ? $"   (bit {HexView.CaretBit})" : "");
        CharText.Text = DescribeChar(b);
    }

    private void UpdateScrollBar()
    {
        _syncingScroll = true;
        RowScrollBar.Maximum = HexView.MaxTopRow;
        RowScrollBar.ViewportSize = HexView.VisibleRows;
        RowScrollBar.LargeChange = Math.Max(1, HexView.VisibleRows - 1);
        RowScrollBar.Value = HexView.TopRow;
        RowScrollBar.IsVisible = HexView.MaxTopRow > 0;
        _syncingScroll = false;
    }

    private void ToggleTheme()
    {
        var app = Application.Current!;
        bool toLight = app.ActualThemeVariant == ThemeVariant.Dark;
        app.RequestedThemeVariant = toLight ? ThemeVariant.Light : ThemeVariant.Dark;
        ThemeButton.Content = toLight ? "Dark theme" : "Light theme";
    }

    private void ShowMessage(string text)
    {
        MessageStatus.Text = text;
        _messageTimer.Stop();
        _messageTimer.Start();
    }

    // =====================================================================
    //  Formatting helpers
    // =====================================================================

    private static string Hex8(long value) => Asm.FormatNumber((ulong)value, 16, 8);

    private static string FormatSize(long bytes)
    {
        string exact = $"{bytes:N0} byte{(bytes == 1 ? "" : "s")}";
        if (bytes < 1024) return exact;
        string[] units = ["KB", "MB", "GB"];
        double size = bytes;
        int unit = -1;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.#} {units[unit]} ({exact})";
    }

    private static string EntropyMeaning(double h) => h switch
    {
        < 1.0 => "very low: mostly one repeated value",
        < 5.5 => "low: typical of text",
        < 7.5 => "medium: typical of programs and structured data",
        _ => "high: typical of compressed or encrypted data",
    };

    private static string DescribeChar(byte b) => b switch
    {
        0 => "NUL (zero byte)",
        9 => "TAB",
        10 => "LF (new line)",
        13 => "CR (carriage return)",
        27 => "ESC",
        32 => "' ' (space)",
        < 32 or 127 => "control character",
        < 127 => $"'{(char)b}'",
        _ => "not ASCII (80–FF)",
    };
}
