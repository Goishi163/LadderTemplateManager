namespace LadderTemplates.Core;

/// <summary>テンプレートの保存場所を決める。初期値は、EXE と同じフォルダの中の「テンプレート」。</summary>
/// <param name="Folder">使う場所。</param>
/// <param name="Message">利用者に伝えること。なければ空。</param>
/// <param name="IsImportant">画面を出して伝える。そうでなければ、下の欄に出すだけ。</param>
public sealed record TemplateLocation(string Folder, string Message = "", bool IsImportant = false)
{
    public const string FolderName = "テンプレート";

    /// <param name="exeFolder">EXE のあるフォルダ</param>
    /// <param name="dataFolder">設定を置くフォルダ (ドキュメント\LadderTemplates)。以前の版は、この中の Templates に保存していた</param>
    /// <param name="chosen">「設定」で選んだ場所。空なら初期値</param>
    /// <param name="last">前回使った場所。EXE を別のフォルダに置き直したときに、そこから引き継ぐ</param>
    /// <param name="tempFolder">一時フォルダ。ZIP を展開せずに起動すると、EXE はこの中に置かれ、後で消える</param>
    public static TemplateLocation Resolve(string exeFolder, string dataFolder, string chosen, string last, string tempFolder)
    {
        var old = Path.Combine(dataFolder, "Templates");
        var previous = last.Length > 0 && Directory.Exists(last) ? last : old;
        var fallback = CanWrite(previous) ? previous : old;

        if (chosen.Length > 0)
            return CanWrite(chosen) ? new(chosen)
                : new(fallback, $"設定した保存場所を使えません。\n{chosen}\n\n今回は、次の場所を使います。ここで保存したテンプレートは、設定した場所には入りません。\n{fallback}", true);

        var folder = Path.Combine(exeFolder, FolderName);
        if (IsInside(exeFolder, tempFolder))
            return new(fallback, $"ZIPを展開せずに起動しているようです。このままではEXEと同じ場所に保存できないので、今回は次の場所を使います。\n{fallback}\n\nZIPを展開してから、中のEXEを起動してください。", true);
        if (Directory.Exists(folder)) return CanWrite(folder) ? new(folder) : Unwritable();

        // 初めて使うフォルダ。前の場所にテンプレートがあれば写す。途中で失敗したときに半分だけ残らないよう、別名で作ってから名前を変える
        var work = folder + ".tmp";
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            var count = CopyMissing(previous, work);
            Directory.Move(work, folder);
            return count == 0 ? new(folder)
                : new(folder, $"テンプレートの保存場所を、EXEと同じフォルダにしました。\n{folder}\n\n前の保存場所から{count}件をコピーしました。元のファイルは消していません。\n{previous}", true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Unwritable(); }

        TemplateLocation Unwritable() => new(fallback, $"EXEと同じフォルダに書き込めないので、次の場所に保存します: {fallback}");
    }

    /// <summary>まだないファイルだけを写す。同じ名前のファイルは上書きしない。</summary>
    public static int CopyMissing(string from, string to)
    {
        if (!Directory.Exists(from)) return 0;
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(from, "*.json"))
        {
            var target = Path.Combine(to, Path.GetFileName(file));
            if (File.Exists(target)) continue;
            File.Copy(file, target);
            count++;
        }
        // 一覧の順番も引き継ぐ
        if (File.Exists(Path.Combine(from, TemplateStore.OrderFile)) && !File.Exists(Path.Combine(to, TemplateStore.OrderFile)))
            File.Copy(Path.Combine(from, TemplateStore.OrderFile), Path.Combine(to, TemplateStore.OrderFile));
        return count;
    }

    public static int Count(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json").Count() : 0;

    /// <summary>フォルダを作り、実際に書けるかを試す。</summary>
    public static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var test = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
            File.WriteAllText(test, "");
            File.Delete(test);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public static bool IsSame(string a, string b) => Normal(a).Equals(Normal(b), StringComparison.OrdinalIgnoreCase);
    private static bool IsInside(string folder, string parent) => parent.Length > 0 && Normal(folder).StartsWith(Normal(parent), StringComparison.OrdinalIgnoreCase);
    private static string Normal(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
}
