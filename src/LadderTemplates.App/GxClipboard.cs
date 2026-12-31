using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>GX Works3 のラダーをクリップボードから読み、クリップボードに書く (Windows専用)。</summary>
public static class GxClipboard
{
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32", SetLastError = true)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClipboardFormatNameW(uint format, StringBuilder name, int max);
    [DllImport("user32", SetLastError = true)] private static extern nint GetClipboardData(uint format);
    [DllImport("user32", SetLastError = true)] private static extern nint SetClipboardData(uint format, nint handle);
    [DllImport("kernel32", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32")] private static extern nint GlobalFree(nint handle);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32")] private static extern nuint GlobalSize(nint handle);

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static bool HasLadder => IsSupported && new[] { ClipLadder.BlocksFormat, ClipLadder.CellsFormat }.Any(f => IsClipboardFormatAvailable(RegisterClipboardFormatW(f)));

    /// <summary>GX Works3 が入れた形式だけを読む。ほかのアプリのデータは読まない。</summary>
    public static List<ClipFormat> Read(Window owner)
    {
        RequireWindows();
        var result = new List<ClipFormat>();
        Open(owner);
        try
        {
            for (var f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f))
            {
                var name = new StringBuilder(256);
                if (GetClipboardFormatNameW(f, name, name.Capacity) == 0
                    || !name.ToString().Contains("GXW3", StringComparison.OrdinalIgnoreCase)) continue;
                if (ReadMemory(f) is { } data) result.Add(new() { Name = name.ToString(), Data = data });
            }
        }
        finally { CloseClipboard(); }
        return result;
    }

    /// <summary>名前のわかっている形式を1つ読む。なければ null。</summary>
    public static byte[]? Read(Window owner, string name)
    {
        if (!IsSupported || RegisterClipboardFormatW(name) is var f && !IsClipboardFormatAvailable(f)) return null;
        Open(owner);
        try { return ReadMemory(f); }
        finally { CloseClipboard(); }
    }

    /// <summary>ふつうの文字として入れる形式。</summary>
    public static ClipFormat Text(string text) => new() { Name = TextName, Data = Encoding.Unicode.GetBytes(text + '\0') };
    private const string TextName = "UNICODETEXT";

    public static void Write(Window owner, List<ClipFormat> formats)
    {
        RequireWindows();
        Open(owner);
        try
        {
            if (!EmptyClipboard()) throw new Win32Exception();
            foreach (var f in formats)
            {
                var handle = GlobalAlloc(2 /* GMEM_MOVEABLE */, (nuint)Math.Max(1, f.Data.Length));
                if (handle == 0) throw new Win32Exception();
                Marshal.Copy(f.Data, 0, GlobalLock(handle), f.Data.Length);
                GlobalUnlock(handle);
                // 成功するとメモリーは Windows のものになる
                if (SetClipboardData(f.Name == TextName ? UnicodeText : RegisterClipboardFormatW(f.Name), handle) != 0) continue;
                var error = new Win32Exception();
                GlobalFree(handle);
                throw error;
            }
        }
        finally { CloseClipboard(); }
    }

    private static void RequireWindows()
    {
        if (!IsSupported) throw new LadderFormatException("GX Works3とのコピー・貼り付けはWindowsで使えます。");
    }

    private static void Open(Window owner)
    {
        // 書き込みには持ち主のウィンドウが必要
        var handle = owner.TryGetPlatformHandle()?.Handle ?? 0;
        // ほかのアプリが使っている間は開けないので、少し待って繰り返す
        for (var i = 0; !OpenClipboard(handle); i++)
        {
            if (i >= 10) throw new LadderFormatException("ほかのアプリがクリップボードを使っています。もう一度試してください。");
            Thread.Sleep(50);
        }
    }

    private static byte[]? ReadMemory(uint format)
    {
        var handle = GetClipboardData(format);
        var p = handle == 0 ? 0 : GlobalLock(handle);
        if (p == 0) return null;
        try
        {
            var data = new byte[checked((int)GlobalSize(handle))];
            Marshal.Copy(p, data, 0, data.Length);
            return data;
        }
        finally { GlobalUnlock(handle); }
    }

    /// <summary>
    /// 貼り付けがうまくいかないときに調べるための記録。いまクリップボードにある文字と、アプリが独自に付けた形式を入れる。
    /// GX Works3 の表は、ラダーと違う形式で入ることがあるので、名前では絞らない。
    /// </summary>
    public static string SaveRecord(Window owner, string folder)
    {
        RequireWindows();
        var lines = new List<string>();
        Open(owner);
        try
        {
            for (var f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f))
            {
                var name = new StringBuilder(256);
                // 番号の決まった形式は、文字だけを読む。画像などはメモリーの形が違う
                var isText = f == UnicodeText;
                if (GetClipboardFormatNameW(f, name, name.Capacity) == 0) name.Append(isText ? "UNICODETEXT" : $"#{f}");
                var data = isText || f >= 0xC000 ? ReadMemory(f) : null;
                lines.Add($"FORMAT [{name}] size {data?.Length ?? -1}");
                lines.Add(data is { Length: <= 20_000_000 } ? Convert.ToBase64String(data) : "");
            }
        }
        finally { CloseClipboard(); }
        if (lines.Count == 0) throw new LadderFormatException("クリップボードが空です。先にGX Works3でコピーしてください。");
        var path = Path.Combine(folder, $"gxw3_clipboard_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllLines(path, lines);
        return path;
    }

    private const uint UnicodeText = 13; // CF_UNICODETEXT
}
