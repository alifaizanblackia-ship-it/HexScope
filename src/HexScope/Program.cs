using Avalonia;
using HexScope.Native;

namespace HexScope;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "HexScope --check" loads the assembly library, runs a few of its
        // routines and prints the result, without opening a window.
        if (args.Length > 0 && args[0] == "--check")
            return SelfCheck();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static int SelfCheck()
    {
        string? error = Asm.CheckLoaded();
        if (error is not null)
        {
            Console.Error.WriteLine($"Assembly library NOT loaded: {error}");
            return 1;
        }
        byte[] sample = "HexScope"u8.ToArray();
        Console.WriteLine($"Assembly library loaded, version {Asm.Version >> 8}.{Asm.Version & 0xFF}");
        Console.WriteLine($"  HexEncode    -> {Asm.ToHex(sample)}");
        Console.WriteLine($"  BinEncode    -> {Asm.ToBinary(sample.AsSpan(0, 2))} ...");
        Console.WriteLine($"  FindBytes    -> \"Scope\" at index {Asm.Find(sample, "Scope"u8)}");
        Console.WriteLine($"  FormatNumber -> 255 = 0x{Asm.FormatNumber(255, 16)} = 0b{Asm.FormatNumber(255, 2)}");
        Console.WriteLine($"  ComputeCrc32 -> {Asm.FormatNumber(Asm.Crc32("123456789"u8), 16, 8)} (expected CBF43926)");
        return Asm.Crc32("123456789"u8) == 0xCBF43926u ? 0 : 1;
    }
}
