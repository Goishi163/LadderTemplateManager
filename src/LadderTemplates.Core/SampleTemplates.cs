namespace LadderTemplates.Core;

/// <summary>
/// 以前の版が最初から入れていた見本。いまは入れない。
/// 保存されている見本のうち、書き換えていないものを見分けて消すためと、書き換えたものを今の書き方に直すために残してある。
/// </summary>
public static class SampleTemplates
{
    private static LadderTemplate T(string id, string category, string name, string description, string body,
        params (string Name, string Comment, string Default)[] vars) => new()
    {
        Id = id, Category = category, Name = name, Description = description, Body = body, Comments = new(Comments[id]),
        Variables = vars.Select(v => new TemplateVariable { Name = v.Name, Comment = v.Comment, Default = v.Default }).ToList(),
    };

    /// <summary>使うときに ○○ を「搬送」などへ置き換える想定のコメント。</summary>
    private static readonly Dictionary<string, Dictionary<string, string>> Comments = new()
    {
        ["sample-self-hold"] = new() { ["{起動}"] = "○○起動PB", ["{停止}"] = "○○停止PB", ["{出力}"] = "○○運転" },
        ["sample-interlock"] = new()
        {
            ["{正転PB}"] = "○○正転PB", ["{逆転PB}"] = "○○逆転PB", ["{停止PB}"] = "○○停止PB",
            ["{サーマル}"] = "○○サーマルトリップ", ["{正転MC}"] = "○○正転MC", ["{逆転MC}"] = "○○逆転MC",
        },
        ["sample-on-delay"] = new() { ["{入力}"] = "○○検出", ["{タイマ}"] = "○○検出遅延", ["{出力}"] = "○○検出確定" },
        ["sample-flicker"] = new()
        { ["{運転}"] = "○○点滅指令", ["{OFF用タイマ}"] = "○○消灯時間", ["{ON用タイマ}"] = "○○点灯時間", ["{出力}"] = "○○ランプ" },
        ["sample-counter"] = new()
        { ["{入力}"] = "○○カウント入力", ["{カウンタ}"] = "○○カウンタ", ["{出力}"] = "○○カウントアップ", ["{リセット}"] = "○○カウントリセット" },
        ["sample-limit"] = new()
        { ["{現在値}"] = "○○現在値", ["{上限値}"] = "○○上限値", ["{下限値}"] = "○○下限値", ["{監視有効}"] = "○○監視有効", ["{警報}"] = "○○上下限警報" },
        ["sample-step"] = new()
        {
            ["{起動}"] = "○○起動", ["{工程}"] = "○○工程1", ["{工程+1}"] = "○○工程2", ["{工程+2}"] = "○○工程3",
            ["{工程1完了}"] = "○○工程1完了", ["{工程2完了}"] = "○○工程2完了", ["{工程3完了}"] = "○○工程3完了",
        },
    };

    private const string OldStepNote = "{工程+1} は工程の先頭の次の番号になります。";

    /// <summary>以前の版が保存した見本を、いまの見本と同じ書き方に直す。回路を書き換えてあれば何もしない。</summary>
    public static void Upgrade(LadderTemplate t)
    {
        if (Named().FirstOrDefault(s => s.Id == t.Id) is not { } old || Text(old.Body) != Text(t.Body)) return;
        if (t.Comments.Count == 0) t.Comments = old.Comments;
        t.Description = t.Description.Replace(OldStepNote, "");
        TemplateEngine.ToLetters(t, PlcSeries.IqR, _ => true);

        static string Text(string body) => InstructionList.ToText(InstructionList.Parse(body));
    }

    /// <summary>以前の版が入れたまま、書き換えていない見本か。</summary>
    public static bool IsUntouched(LadderTemplate saved)
    {
        if (saved.Clip != null || All().FirstOrDefault(s => s.Id == saved.Id) is not { } sample) return false;
        var t = saved.Copy(saved.Id);
        Upgrade(t);
        return TemplateExchange.Content(t) == TemplateExchange.Content(sample);
    }

    /// <summary>変数は X(n)、M(m+1) のように文字にし、意味はコメントに書く。</summary>
    public static IEnumerable<LadderTemplate> All() => Named().Select(t =>
    {
        TemplateEngine.ToLetters(t, PlcSeries.IqR, _ => true);
        return t;
    });

    /// <summary>見本の元。読みやすいように変数に名前を付けて書いてあり、All で文字の変数に直す。</summary>
    private static IEnumerable<LadderTemplate> Named() =>
    [
        T("sample-self-hold", "基本回路", "自己保持", "起動ボタンでONし、停止ボタンを押すまでONを保ちます。",
            """
            ;自己保持
            LD {起動}
            OR {出力}
            ANI {停止}
            OUT {出力}
            """,
            ("起動", "起動ボタン(a接点)", "X0"), ("停止", "停止ボタン(押すとON)", "X1"), ("出力", "保持する出力", "Y0")),

        T("sample-interlock", "基本回路", "正転・逆転インタロック", "正転と逆転が同時にONしないようにします。",
            """
            ;正転
            LD {正転PB}
            OR {正転MC}
            ANI {停止PB}
            ANI {サーマル}
            ANI {逆転MC}
            OUT {正転MC}
            ;逆転
            LD {逆転PB}
            OR {逆転MC}
            ANI {停止PB}
            ANI {サーマル}
            ANI {正転MC}
            OUT {逆転MC}
            """,
            ("正転PB", "正転ボタン", "X0"), ("逆転PB", "逆転ボタン", "X1"), ("停止PB", "停止ボタン(押すとON)", "X2"),
            ("サーマル", "過負荷でON", "X3"), ("正転MC", "正転コンタクタ", "Y0"), ("逆転MC", "逆転コンタクタ", "Y1")),

        T("sample-on-delay", "タイマ・カウンタ", "オンディレイタイマ", "入力がONし続けて設定時間が過ぎると出力がONします。",
            """
            ;オンディレイ
            LD {入力}
            OUT {タイマ} {設定値}
            LD {タイマ}
            OUT {出力}
            """,
            ("入力", "開始条件", "X0"), ("タイマ", "100msタイマ", "T0"), ("設定値", "K50で5秒(100ms単位)", "K50"), ("出力", "", "Y0")),

        T("sample-flicker", "タイマ・カウンタ", "フリッカ(点滅)", "運転中に出力を一定周期で点滅させます。",
            """
            ;フリッカ
            LD {運転}
            ANI {ON用タイマ}
            OUT {OFF用タイマ} {OFF時間}
            LD {OFF用タイマ}
            OUT {ON用タイマ} {ON時間}
            OUT {出力}
            """,
            ("運転", "点滅させる条件", "M0"), ("OFF用タイマ", "", "T0"), ("ON用タイマ", "", "T1"),
            ("OFF時間", "K5で0.5秒", "K5"), ("ON時間", "K5で0.5秒", "K5"), ("出力", "ランプ", "Y0")),

        T("sample-counter", "タイマ・カウンタ", "カウンタ", "入力の回数を数え、設定回数で出力がONします。",
            """
            ;カウント
            LD {入力}
            OUT {カウンタ} {設定回数}
            LD {カウンタ}
            OUT {出力}
            ;リセット
            LD {リセット}
            RST {カウンタ}
            """,
            ("入力", "数える信号", "X0"), ("カウンタ", "", "C0"), ("設定回数", "", "K10"), ("出力", "カウントアップ", "Y0"),
            ("リセット", "", "X1")),

        T("sample-limit", "データ処理", "上下限警報", "現在値が上限以上または下限以下のとき警報をONします。",
            """
            ;上下限警報
            LD>= {現在値} {上限値}
            OR<= {現在値} {下限値}
            AND {監視有効}
            OUT {警報}
            """,
            ("現在値", "", "D0"), ("上限値", "", "D10"), ("下限値", "", "D11"), ("監視有効", "", "M0"), ("警報", "", "Y0")),

        T("sample-step", "シーケンス", "3工程の歩進", "内部リレーを3点連続で使い、条件ごとに工程を進めます。",
            """
            ;起動→工程1
            LDP {起動}
            ANI {工程}
            ANI {工程+1}
            ANI {工程+2}
            SET {工程}
            ;工程1→工程2
            LD {工程}
            AND {工程1完了}
            SET {工程+1}
            RST {工程}
            ;工程2→工程3
            LD {工程+1}
            AND {工程2完了}
            SET {工程+2}
            RST {工程+1}
            ;工程3→終了
            LD {工程+2}
            AND {工程3完了}
            RST {工程+2}
            """,
            ("起動", "", "X0"), ("工程", "連続3点の先頭", "M100"), ("工程1完了", "", "X1"), ("工程2完了", "", "X2"), ("工程3完了", "", "X3")),
    ];
}
