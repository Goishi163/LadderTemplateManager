namespace LadderTemplates.Core;

/// <summary>「使用するデバイス」の表の1行。</summary>
public sealed class DeviceEntry
{
    /// <summary>本文での書き方。M(n+1)、{起動} など。</summary>
    public required string Key { get; init; }
    public required string Prefix { get; init; }
    public required int Offset { get; init; }
    public required TemplateVariable Variable { get; init; }
    /// <summary>この行の番号が変数の値になり、同じ変数のほかの行はここから自動で決まる。</summary>
    public required bool IsMaster { get; init; }
    /// <summary>回路の中で使われているか。M(n+1) だけがあるときの M(n) は使われていない。</summary>
    public required bool IsUsed { get; init; }

    /// <summary>D(n).5 のように、ほかの行のビットを指す行。コメントだけを付けられる。</summary>
    public DeviceEntry? BitOf { get; init; }

    /// <summary>SM と SD。番号ごとに役割が決まっているので、番号を変えられない。コメントだけを付けられる。</summary>
    public bool IsFixed { get; init; }

    /// <summary>この変数が FB のインスタンス名なら、FB の名前。</summary>
    public string FbType { get; init; } = "";
    public bool IsLabel => Core.Label.IsLabel(Device);

    /// <summary>利用者が入力した文字。null なら自動 (先頭の行は初期値)。</summary>
    public string? Typed { get; set; }

    public string Device { get; internal set; } = "";
    public string Error { get; internal set; } = "";
    public string Warning { get; internal set; } = "";
    /// <summary>自動で決まる番号と違う番号を、個別に入れてある。</summary>
    public bool IsManual { get; internal set; }
    /// <summary>変数の値の表に出す文字。M(n) が M500 なら「500」。種類を変えてあるときは「L500」のように全体を出す。</summary>
    public string ValueText => Prefix.Length > 0 && Error.Length == 0 && Device.StartsWith(Prefix)
        && TemplateEngine.SplitPrefix(Device, PlcSeries.IqR) is var (prefix, number) && prefix == Prefix ? number : Device;

    /// <summary>
    /// 変数の値の表で入力した文字を受け取る。番号を入れる欄なので、X(n) の「F0」は F0 ではなく XF0 と読む。
    /// </summary>
    public void SetValue(string text, PlcSeries series)
    {
        text = text.Trim();
        var full = Prefix + text;
        Typed = Prefix.Length > 0 && (Prefix == "K" ? Core.Device.IsConstant(full) : Core.Device.TryParse(full, series, out _, out _, out _)) ? full : text;
    }

    public string Label => Key.Replace("{", "").Replace("}", "");
}

/// <summary>
/// テンプレートの変数を、デバイス1つにつき1行の表にする。
/// 先頭の行 (M(n)) を変えると M(n+1) なども変わる。M(n+1) を個別に変えると、その番号は n を変えても残る。
/// </summary>
public sealed class DeviceTable
{
    public List<DeviceEntry> Rows { get; } = [];
    /// <summary>書き方 → デバイス。正しく決まった行だけが入る。</summary>
    public Dictionary<string, string> Devices { get; } = [];

    /// <summary>登録したラベル名の ○○ を置き換える。</summary>
    public Func<string, string> Replace { get; init; } = s => s;

    public DeviceTable(LadderTemplate t)
    {
        var lines = InstructionList.Parse(t.Body);
        foreach (var name in TemplateEngine.FindVariables(t.Body))
        {
            var variable = t.Variables.FirstOrDefault(v => v.Name == name) ?? new() { Name = name };
            var parts = TemplateEngine.PartsOf(lines, name).OrderBy(p => p.Prefix == "K").ToList();
            if (parts.Count == 0) continue;
            var master = parts.FirstOrDefault(p => p.Offset == 0);
            void Add((string Key, string Prefix, int Offset) p, bool isMaster, bool isUsed) => Rows.Add(new()
            { Key = p.Key, Prefix = p.Prefix, Offset = p.Offset, Variable = variable, IsMaster = isMaster, IsUsed = isUsed, FbType = lines.FirstOrDefault(l => l.Mnemonic == "FBCALL" && l.Args.Skip(1).Contains(p.Key))?.Args[0] ?? "" });

            if (master.Key == null)
                Add((parts[0].Prefix.Length > 0 ? $"{parts[0].Prefix}({name})" : "{" + name + "}", parts[0].Prefix, 0), true, false);
            else Add(master, true, true);
            foreach (var p in parts.Where(p => p.Key != master.Key)) Add(p, false, true);
        }
        foreach (var key in TemplateEngine.CommentKeys(lines))
        {
            if (TemplateEngine.IsSpecialKey(key))
            {
                Rows.Add(new() { Key = key, Prefix = key[..2], Offset = 0, Variable = new() { Name = key }, IsMaster = false, IsUsed = true, IsFixed = true });
                continue;
            }
            var dot = key.Length - SuffixOf(key).Length;
            if (dot == key.Length || Rows.FirstOrDefault(r => r.Key == key[..dot]) is not { } word) continue;
            Rows.Insert(Rows.FindLastIndex(r => r == word || r.BitOf == word) + 1, new()
            { Key = key, Prefix = word.Prefix, Offset = word.Offset, Variable = word.Variable, IsMaster = false, IsUsed = true, BitOf = word });
        }
    }

    public void Update(PlcSeries series)
    {
        Devices.Clear();
        DeviceEntry? master = null;
        foreach (var r in Rows)
        {
            (r.Error, r.Warning, r.IsManual) = ("", "", false);
            if (r.IsFixed) { r.Device = r.Key; continue; }
            if (r.BitOf is { } word) { r.Device = word.Error.Length > 0 || word.Device.Length == 0 ? "" : word.Device + SuffixOf(r.Key); continue; }
            if (r.IsMaster) { master = r; UpdateMaster(r, series); }
            else UpdatePart(r, master!, series);
            if (r.Error.Length == 0 && r.Device.Length > 0) Devices[r.Key] = r.Device;
        }
        foreach (var word in Rows.Where(r => r.Error.Length == 0 && Device.TrySplit(r.Device, series, out _, out _, out _, out _)))
            if (Rows.Any(r => r.BitOf == word && !Label.IsBit(SuffixOf(r.Key))))
            {
                word.Error = "構造体のメンバがあるので、デバイスではなくラベル名を入れてください";
                Devices.Remove(word.Key);
            }
        foreach (var same in Rows.Where(r => r.IsUsed && r.BitOf == null && Devices.ContainsKey(r.Key) && !Device.IsConstant(r.Device))
                     .GroupBy(r => CommentTable.Normalize(r.Device, series)).Where(g => g.Count() > 1))
            foreach (var r in same)
                if (r.Warning.Length == 0) r.Warning = $"{same.First(o => o != r).Label} と同じデバイスです";
    }

    /// <summary>D(n).5 の「.5」や、{n}.Open の「.Open」。変数名の中の点は含めない。</summary>
    private static string SuffixOf(string key) =>
        key.IndexOf('.', Math.Max(0, key.LastIndexOfAny(['}', ')']))) is >= 0 and var dot ? key[dot..] : "";

    private void UpdateMaster(DeviceEntry r, PlcSeries series)
    {
        var fallback = r.Variable.Default.Trim();
        if (fallback.Length > 0) fallback = r.Prefix + fallback;
        var text = (r.Typed ?? fallback).Trim();
        if (r.Prefix.Length == 0 && r.Typed == null && Replace(text) is var replaced && replaced != text) text = replaced;
        r.Device = text;
        if (text.Length == 0) { r.Error = "入力してください"; return; }
        if (r.Prefix.Length > 0)
        {
            r.Error = TemplateEngine.FindPartError(text, r.Prefix + "0", series, out var device) ?? "";
            if (r.Error.Length == 0) r.Device = device;
            return;
        }
        // {名前} はラベル名でもよい。初期値が K50 なら「60」を K60 とみなす
        if (Device.IsConstant(fallback) && Device.IsConstant("K" + text)) text = "K" + text;
        r.Error = Device.FindError(text, series, out var kind) ?? "";
        if (r.Error.Length > 0) return;
        r.Device = kind == ValueKind.Other ? text : text.ToUpperInvariant();
        if (kind != ValueKind.Other) return;
        if (!Label.IsLabel(text)) r.Warning = "デバイスともラベルとも読めません。そのまま出力します";
        else if (fallback.Length > 0 && !Label.IsLabel(Replace(fallback))) r.Warning = "ラベル名として出力します";
    }

    private static void UpdatePart(DeviceEntry r, DeviceEntry master, PlcSeries series)
    {
        var typed = r.Typed?.Trim() ?? "";
        var auto = "";
        var autoError = "";
        if (master.Error.Length == 0)
            try
            {
                auto = r.Prefix == master.Prefix ? Device.Add(master.Device, r.Offset, series)
                    : Device.Add(r.Prefix + NumberOf(master.Device, series), r.Offset, series);
                if (r.Prefix.Length > 0 && r.Prefix != "K" && !Device.TryParse(auto, series, out _, out _, out _))
                    (autoError, auto) = ($"{auto} は使えない番号です", "");
            }
            catch (LadderFormatException e) { (autoError, auto) = (e.Message, ""); }

        if (typed.Length == 0) { (r.Device, r.Error) = (auto, autoError); return; }
        r.Error = TemplateEngine.FindPartError(typed, auto.Length > 0 ? auto : r.Prefix + "0", series, out var device) ?? "";
        r.Device = r.Error.Length > 0 ? typed : device;
        r.IsManual = r.Error.Length > 0 || device != auto;
        // 自動と同じ番号なら自動に戻す。後で n を変えたときに一緒に変わる
        if (!r.IsManual && auto.Length > 0) r.Typed = null;
    }

    private static string NumberOf(string device, PlcSeries series) =>
        Device.TryParse(device, series, out _, out var digits, out _) ? digits
        : Device.IsConstant(device) ? device[1..]
        : throw new LadderFormatException($"「{device}」から番号を取り出せません");
}
