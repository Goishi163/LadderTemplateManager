using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

public partial class EditViewModel : ObservableObject
{
    private readonly string _id;
    private readonly AppSettings _settings;
    // 本文から一時的に消えた変数の初期値を覚えておく (書き直し中に失わないため)
    private readonly Dictionary<string, TemplateVariable> _known = [];

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _category;
    [ObservableProperty] private string _description;
    /// <summary>参考URL。1行に1つ。</summary>
    [ObservableProperty] private string _links;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SourceText))] private string _body;
    [ObservableProperty] private bool _includeConstants;
    [ObservableProperty] private bool _group = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SourceText), nameof(IsClip), nameof(DiagramNote))] private List<ClipFormat>? _clip;
    private ClipLadder? _ladder;
    public bool IsClip => Clip != null;
    public string SourceText => Clip != null ? "GX Works3からコピーした回路(直接貼り付けできます)" 
        : Body.Trim().Length == 0 ? "GX Works3で回路をコピーし、Ctrl+Vで貼り付けてください" : "文字だけで登録した回路(GX Works3へは貼り付けられません。GX Works3で同じ回路をコピーして貼り付けてください)";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private LadderDiagram? _diagram;
    public ObservableCollection<DeviceRow> Rows { get; } = [];
    /// <summary>これまでに使った分類。入力の候補に出す。</summary>
    public List<string> Categories { get; init; } = [];

    // チェックした種類だけ、定義のタブを出す。外しても、登録した定義は消さない
    [ObservableProperty] private bool _usesLabels, _usesFbs;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChangeLabels))] private bool _usesStructs;
    [ObservableProperty] private string _usesMessage = "";
    partial void OnUsesLabelsChanged(bool value) => ShowUses();
    partial void OnUsesStructsChanged(bool value)
    {
        if (value) UsesLabels = true; // 構造体は、その型のラベルがないと使えない
        ShowUses();
    }
    /// <summary>構造体を使っている間は、ラベルのチェックを外せない。</summary>
    public bool CanChangeLabels => !UsesStructs;
    partial void OnUsesFbsChanged(bool value) => ShowUses();
    [ObservableProperty] private List<FbRow> _fbs = [];

    // ラベルと構造体の定義
    public ObservableCollection<LabelRow> Labels { get; } = [];
    public ObservableCollection<StructItem> Structs { get; } = [];
    public ObservableCollection<LabelRow> Members { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStruct))] private StructItem? _selectedStruct;
    [ObservableProperty] private string _labelMessage = "";
    public bool HasStruct => SelectedStruct != null;
    private readonly List<LabelDefinition> _labels = [];
    // 回路で使っているラベルのうち、まだ定義がないので仮に作った行
    private readonly HashSet<LabelDefinition> _auto = [];

    public PlcSeries Series => _settings.Series;
    // 書き方が変わっても (X0 を X(n) にしたときなど) コメントを失わないよう、書き方とデバイスの両方で覚えておく
    private readonly Dictionary<string, string> _commentByKey = [], _commentByDevice = new(StringComparer.OrdinalIgnoreCase);
    private DeviceTable _table = new(new());
    // 並べ替えた順番。書き方が変わっても並びを保つよう、デバイスも覚えておく。並べ替えていなければ空
    private List<(string Key, string Device)> _order = [];
    public string Title { get; }

    // ほかのテンプレートと、そこに登録してある構造体
    private readonly List<LadderTemplate> _others;
    private readonly List<StructDefinition> _library, _before;
    private readonly HashSet<string> _removed = [];
    private readonly bool _ready;
    [ObservableProperty] private string _structNote = "";
    /// <summary>保存するときに選んだ、ほかのテンプレートにも入れる定義。</summary>
    public List<StructDefinition> ChosenStructs { get; set; } = [];

    /// <param name="all">登録済みのすべてのテンプレート</param>
    public EditViewModel(LadderTemplate t, AppSettings settings, IReadOnlyList<LadderTemplate> all)
    {
        _others = all.Where(o => o.Id != t.Id).ToList();
        _library = StructLibrary.All(_others);
        _before = all.FirstOrDefault(o => o.Id == t.Id)?.Structs ?? [];
        _id = t.Id;
        _settings = settings;
        (_name, _category, _description, _links, _body) = (t.Name, t.Category, t.Description, string.Join("\n", t.Links), t.Body);
        _clip = t.Clip;
        try { if (_clip != null) _ladder = new(_clip); }
        catch (LadderFormatException) { _clip = null; }
        Title = t.Name.Length > 0 ? "テンプレートの編集" : "新しいテンプレート";
        foreach (var v in t.Variables) _known[v.Name] = Copy(v);
        foreach (var (key, comment) in t.Comments) _commentByKey[key] = comment;
        _order = t.Order.Select(k => (k, "")).ToList();
        t = t.Copy(t.Id);
        t.InferUses();
        (_usesLabels, _usesStructs, _usesFbs) = (t.UsesLabels == true, t.UsesStructs == true, t.UsesFbs == true);
        _labels.AddRange(t.Labels.Select(l => l.Copy()));
        foreach (var s in t.Structs) Structs.Add(new(s.Copy()));
        SelectedStruct = Structs.FirstOrDefault();
        Refresh();
        _ready = true;
    }

    partial void OnBodyChanged(string value) => Refresh();

    private static TemplateVariable Copy(TemplateVariable v) => new() { Name = v.Name, Comment = v.Comment, Default = v.Default };

    private TemplateVariable Known(string name)
    {
        if (!_known.TryGetValue(name, out var v)) _known[name] = v = new() { Name = name };
        return v;
    }

    /// <summary>本文から表を作り直す。</summary>
    private void Refresh()
    {
        RememberComments();
        RememberOrder();
        _table = new(new() { Body = Body, Variables = TemplateEngine.FindVariables(Body).Select(Known).ToList() });
        _table.Update(Series);
        var rows = DeviceRow.Sorted(_table.Rows.Select(e => new DeviceRow(e,
            _commentByKey.GetValueOrDefault(e.Key) ?? _commentByDevice.GetValueOrDefault(e.Device) ?? "", c => c, Update, isTemplate: true)), Rank);
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
        ShowLabels();
        RememberComments();
        RememberOrder();
        Draw();
        Message = Body.Trim().Length == 0 ? "" : string.Join(" / ", FindProblems());
    }

    // ラダー図の上で入力中のステートメント
    private int _editing = -1;
    private string _editText = "";
    public bool IsEditingStatement => _editing >= 0;
    public string DiagramNote => _ladder?.HasStatements == false
        ? "回路の一部だけをコピーしたデータなので、行間ステートメントは入力できません。入れるときは、GX Works3で回路を丸ごと選んでコピーしてください。"
        : "回路をダブルクリックすると、上に行間ステートメントを入力できます。Enterで確定、Shift+Enterで行を追加、Escで取り消します。";

    private List<Circuit> SplitCircuits()
    {
        var lines = InstructionList.Parse(Body);
        return _ladder != null ? _ladder.Split(lines) ?? [] : Circuit.Split(lines);
    }

    /// <summary>回路のステートメントの入力を始め、いまの文字を返す。入力できなければ null。</summary>
    public string? StartStatement(int circuit)
    {
        var circuits = SplitCircuits();
        if (_ladder?.HasStatements == false || circuit < 0 || circuit >= circuits.Count) return null;
        _editing = circuit;
        PreviewStatement(string.Join("\n", circuits[circuit].Statements));
        return _editText;
    }

    /// <summary>入力中の行の数だけ、回路の上に場所を空ける。</summary>
    public void PreviewStatement(string text)
    {
        if (!IsEditingStatement) return;
        _editText = text;
        Draw();
    }

    public void EndStatement(bool commit)
    {
        if (!IsEditingStatement) return;
        var lines = InstructionList.Parse(Body);
        var body = InstructionList.ToText(Circuit.SetStatements(SplitCircuits(), _editing, _editText.Split('\n')));
        _editing = -1;
        if (commit && body != InstructionList.ToText(lines)) Body = body;
        else Draw();
    }

    private int Rank(DeviceRow r)
    {
        var i = _order.FindIndex(o => o.Key == r.Entry.Key);
        if (i < 0 && r.Device.Length > 0) i = _order.FindIndex(o => o.Device == r.Device);
        return i < 0 ? int.MaxValue : i;
    }

    /// <summary>並べ替えてあれば、いまの表の順番を覚える。回路から一時的に消えた行の場所も残す。</summary>
    private void RememberOrder()
    {
        if (_order.Count == 0 || Rows.Count == 0) return;
        var now = Rows.Select(r => (r.Entry.Key, r.Device)).ToList();
        for (var i = 0; i < _order.Count; i++)
        {
            var o = _order[i];
            if (now.Any(n => n.Key == o.Key || o.Device.Length > 0 && n.Device == o.Device)) continue;
            // 前にあった行のすぐ後ろへ入れる
            var before = _order.Take(i).Select(p => now.FindIndex(n => n.Key == p.Key)).DefaultIfEmpty(-1).Last();
            now.Insert(before + 1, o);
        }
        _order = now;
    }

    /// <summary>デバイスの表を並べ替えた。</summary>
    public void ReorderRows(List<ISheetRow> rows)
    {
        SetOrder(Rows, rows.Cast<DeviceRow>().ToList());
        if (_order.Count == 0) _order = Rows.Select(r => (r.Entry.Key, r.Device)).ToList();
        else RememberOrder();
    }

    public void ReorderLabels(List<ISheetRow> rows)
    {
        SetOrder(Labels, rows.Cast<LabelRow>().ToList());
        _labels.Clear();
        _labels.AddRange(Labels.Select(r => r.Definition));
    }

    /// <summary>構造体のメンバを並べ替えた。GX Works3 に渡す定義の順番も変わる。</summary>
    public void ReorderMembers(List<ISheetRow> rows)
    {
        if (SelectedStruct is not { } s) return;
        SetOrder(Members, rows.Cast<LabelRow>().ToList());
        s.Definition.Members.Clear();
        s.Definition.Members.AddRange(Members.Select(r => r.Definition));
    }

    private static void SetOrder<T>(ObservableCollection<T> rows, List<T> order)
    {
        rows.Clear();
        foreach (var r in order) rows.Add(r);
    }

    private void RememberComments()
    {
        foreach (var r in Rows)
            if (r.Source.Length > 0 || _commentByKey.ContainsKey(r.Entry.Key))
            {
                _commentByKey[r.Entry.Key] = r.Source;
                if (r.Device.Length > 0) _commentByDevice[r.Device] = r.Source;
            }
    }

    /// <summary>表の番号かコメントが変わった。</summary>
    private void Update()
    {
        _table.Update(Series);
        foreach (var r in Rows) r.Refresh();
        // ラベルのコメントは、デバイスの表とラベルの表のどちらで変えても同じになる
        foreach (var (row, label, index) in LinkedRows())
            if (ToLabel(row, label, index)) Labels.FirstOrDefault(l => l.Definition == label)?.Refresh();
        foreach (var e in Elements) e.Refresh();
        Draw();
    }

    private List<DeviceEntry> UsedLabels() => _table.Rows.Where(r => r.IsMaster && r.Prefix.Length == 0 && Label.IsLabel(r.Variable.Default)).ToList();

    /// <summary>デバイスの表の行と、同じラベルの定義。配列の番号が付いた行 (Data[0]) は、ラベル全体ではなく要素のコメントなので、番号も返す。</summary>
    private List<(DeviceRow Row, LabelDefinition Label, int? Index)> LinkedRows() =>
        (from e in UsedLabels()
         let row = Rows.FirstOrDefault(r => r.Entry == e)
         let index = LabelElements.TrySplit(e.Variable.Default, out _, out var n) ? n : (int?)null
         let label = _labels.FirstOrDefault(l => l.Name == (index == null ? e.Variable.Default : Label.BaseName(e.Variable.Default)))
         where row != null && label != null
         select (row, label, index)).ToList();

    /// <summary>GX Works3 は、コメントのない要素にラベル全体のコメントを出すので、回路をコピーするとそれが入ってくる。要素のコメントとは数えない。</summary>
    private static bool IsWhole(DeviceRow row, LabelDefinition label, int? index) => index is { } i && label.GetElement(i).Length == 0 && row.Source == label.Comment;

    private static bool ToLabel(DeviceRow row, LabelDefinition label, int? index)
    {
        if (index is not { } i)
        {
            if (label.Comment == row.Source) return false;
            label.Comment = row.Source;
        }
        else if (IsWhole(row, label, index) || label.GetElement(i) == row.Source) return false;
        else label.SetElement(i, row.Source);
        return true;
    }

    private static void ToRow(DeviceRow row, LabelDefinition label, int? index)
    {
        if (!IsWhole(row, label, index)) row.Comment = index is { } i ? label.GetElement(i) : label.Comment;
    }

    /// <summary>範囲のわかっている配列の、要素ごとの行。</summary>
    public ObservableCollection<ElementRow> Elements { get; } = [];
    [ObservableProperty] private bool _hasElements;

    /// <summary>デバイスの表の「Cyl1.Pos[0]」のような行と、構造体の定義の中の配列のメンバ。</summary>
    private List<(DeviceRow Row, LabelDefinition Member, int Index)> MemberElements()
    {
        var result = new List<(DeviceRow, LabelDefinition, int)>();
        foreach (var row in Rows.Where(r => r.Entry.BitOf is { IsLabel: true }))
        {
            var root = row.Entry.BitOf!.Device;
            if (row.Device.Length <= root.Length || !LabelElements.TrySplit(row.Device[(root.Length + 1)..], out var name, out var index)) continue;
            var label = _labels.FirstOrDefault(l => l.Name == Label.BaseName(root));
            var type = Structs.FirstOrDefault(s => label != null && s.Name == LabelTable.TypeName(label.DataType));
            if (type?.Definition.Members.FirstOrDefault(m => m.Name == name) is { } member) result.Add((row, member, index));
        }
        return result;
    }

    /// <summary>回路か構造体の定義を貼り付けたとき、回路にあった要素のコメントを、まだ空の定義に入れる。</summary>
    private void FillMemberElements()
    {
        foreach (var (row, member, i) in MemberElements())
            if (member.GetElement(i).Length == 0 && row.Source != member.Comment) member.SetElement(i, row.Source);
        ShowElements();
    }

    /// <summary>「要素のコメント」のタブで変えたものを、デバイスの表にも出す。</summary>
    private void ShowMemberElements()
    {
        foreach (var (row, member, i) in MemberElements())
            if (_shownElements.TryGetValue((member, i), out var before) && before != member.GetElement(i)) row.Comment = member.GetElement(i);
    }
    private Dictionary<(LabelDefinition, int), string> _shownElements = [];

    private void ShowElements()
    {
        var rows = (from g in (UsesLabels ? _labels.Select(l => (l, "ラベル " + l.Name)) : [])
                        .Concat(UsesStructs ? Structs.SelectMany(s => s.Definition.Members.Select(m => (m, $"構造体 {s.Name} の {m.Name}"))) : [])
                    let range = LabelElements.RangeOf(g.Item1.DataType)
                    where range != null
                    from i in Enumerable.Range(range.Value.First, range.Value.Count)
                    select new ElementRow(g.Item1, g.Item2, i)).ToList();
        if (rows.Select(r => (r.Definition, r.Group, r.Name)).SequenceEqual(_elementKeys)) foreach (var r in Elements) r.Refresh();
        else
        {
            Elements.Clear();
            foreach (var r in rows) Elements.Add(r);
            _elementKeys = rows.Select(r => (r.Definition, r.Group, r.Name)).ToList();
        }
        HasElements = rows.Count > 0;
        _shownElements = MemberElements().DistinctBy(e => (e.Member, e.Index)).ToDictionary(e => (e.Member, e.Index), e => e.Member.GetElement(e.Index));
    }
    private List<(LabelDefinition, string, string)> _elementKeys = [];

    /// <summary>回路で使っているラベルの行をそろえ、空いているコメントを定義から入れる。</summary>
    private void ShowLabels()
    {
        var used = UsedLabels();
        var lines = InstructionList.Parse(Body);
        var names = used.Select(e => Label.BaseName(e.Variable.Default)).Distinct().ToList();
        _labels.RemoveAll(l => _auto.Contains(l) && !names.Contains(l.Name));
        foreach (var e in used)
        {
            var name = Label.BaseName(e.Variable.Default);
            var label = _labels.FirstOrDefault(l => l.Name == name);
            if (label == null)
            {
                _labels.Add(label = new() { Name = name, Class = _labels.FirstOrDefault(l => !_auto.Contains(l) && l.Class.Length > 0)?.Class ?? "VAR_GLOBAL" });
                _auto.Add(label);
            }
            if (label.DataType.Length == 0) label.DataType = LabelTable.GuessType(lines, e.Variable.Name, e.Variable.Default, Structs.Select(s => s.Definition).ToList());
        }
        foreach (var (row, label, index) in LinkedRows())
            if (row.Source.Length > 0) ToLabel(row, label, index);
            else ToRow(row, label, index);
        // 構造体のメンバのコメントは、構造体の定義から入れる
        foreach (var row in Rows.Where(r => r.Entry.BitOf is { IsLabel: true } && r.Source.Length == 0))
        {
            var label = _labels.FirstOrDefault(l => l.Name == Label.BaseName(row.Entry.BitOf!.Variable.Default));
            var type = Structs.FirstOrDefault(s => label != null && s.Name == LabelTable.TypeName(label.DataType));
            if (type != null && row.Device.Length > row.Entry.BitOf!.Device.Length
                && type.Definition.Members.FirstOrDefault(m => m.Name == row.Device[(row.Entry.BitOf.Device.Length + 1)..]) is { Comment.Length: > 0 } member) row.Comment = member.Comment;
        }
        foreach (var (row, member, i) in MemberElements())
            if (row.Source.Length == 0 && member.GetElement(i).Length > 0) row.Comment = member.GetElement(i);
        if (Labels.Select(r => r.Definition).SequenceEqual(_labels)) foreach (var r in Labels) r.Refresh();
        else
        {
            Labels.Clear();
            foreach (var l in _labels) Labels.Add(new(l, linked: names.Contains(l.Name)));
        }
        AddRegistered();
        var fbs = lines.Where(l => l.IsFbCall && l.Args.Count > 0).Select(l => l.Args[0]).ToHashSet();
        var unknown = _labels.Concat(Structs.SelectMany(s => s.Definition.Members)).Select(l => LabelTable.TypeName(l.DataType))
            .Where(n => n.Length > 0 && !LabelTable.IsBasicType(n) && !fbs.Contains(n) && Structs.All(s => s.Name != n)).Distinct().ToList();
        List<string> notes = [];
        if (_labels.Any(l => l.DataType.Length == 0)) notes.Add("データ型が空のラベルがあります。");
        if (unknown.Count > 0) notes.Add($"定義のない型: {string.Join("、", unknown)} (構造体なら「構造体」のタブで登録できます)");
        LabelMessage = string.Join(" ", notes);
        ShowElements();
        ShowUses();
    }

    private (bool Labels, bool Structs, bool Fbs) FindUses() => LabelTable.FindUses(Body, TemplateEngine.FindVariables(Body).Select(Known));

    private void ShowUses()
    {
        var lines = InstructionList.Parse(Body);
        Fbs = LabelTable.FindFbs(lines).Select(f => new FbRow(f.Type, DeviceNameOf(f.Instance), f.Inputs, f.Outputs)).ToList();
        var uses = FindUses();
        List<string> hidden = [], kept = [];
        if (!UsesLabels) { if (uses.Labels) hidden.Add("ラベル"); if (_labels.Any(l => !_auto.Contains(l))) kept.Add("ラベル"); }
        if (!UsesStructs) { if (uses.Structs) hidden.Add("構造体"); if (Structs.Count > 0) kept.Add("構造体"); }
        if (!UsesFbs && uses.Fbs) hidden.Add("FB");
        List<string> notes = [];
        if (hidden.Count > 0) notes.Add($"この回路は{string.Join("、", hidden)}を使っていますが、チェックが付いていません。");
        if (kept.Count > 0) notes.Add($"登録済みの{string.Join("、", kept)}の定義は残っています。チェックを付けると、また使えます。");
        UsesMessage = string.Join(" ", notes);
    }

    private string DeviceNameOf(string key) => _table.Rows.FirstOrDefault(r => r.Key == key)?.Device ?? key;

    /// <summary>貼り付けたた回路が使っている種類に、チェックを付ける。付いているチェックは外さない。</summary>
    private void CheckUses()
    {
        var uses = FindUses();
        (UsesLabels, UsesStructs, UsesFbs) = (UsesLabels || uses.Labels, UsesStructs || uses.Structs, UsesFbs || uses.Fbs);
    }

    /// <summary>ラベルか構造体の表の書き換えが終わった。</summary>
    public void LabelsEdited()
    {
        foreach (var l in _labels.Where(l => l.DataType.Length > 0 || l.Device.Length > 0)) _auto.Remove(l);
        foreach (var (row, label, index) in LinkedRows()) ToRow(row, label, index);
        ShowMemberElements();
        ShowLabels();
        Draw();
    }

    /// <summary>GX Works3 のラベルエディタや Excel からコピーした表。1列だけなら null を返し、選んだセルへ貼り付ける。</summary>
    /// <param name="elements">一緒にコピーされた、行ごとの要素のコメント</param>
    public string? PasteLabels(string text, List<Dictionary<int, string>>? elements = null)
    {
        if (!LabelTable.LooksLikeTable(text)) return null;
        if (LabelElements.ParseText(text) is { } found) return PasteElements(found, _labels, "ラベル");
        var labels = LabelTable.Parse(text);
        SetElements(labels, elements);
        // 簡易表示の表にはクラスがない。まだないラベルは、GX Works3 で行を足したときと同じ VAR にする
        foreach (var l in labels.Where(l => l.Class.Length == 0 && _labels.All(x => x.Name != l.Name))) l.Class = "VAR";
        return MergeLabels(labels);
    }

    private static void SetElements(List<LabelDefinition> labels, List<Dictionary<int, string>>? elements)
    {
        if (elements?.Count != labels.Count) return; // 行が対応しない
        foreach (var (label, comments) in labels.Zip(elements)) label.Elements = comments.Count > 0 ? new(comments) : null;
    }

    /// <summary>「ラベルコメント」ウィンドウでコピーした表。登録してある配列に入れる。</summary>
    private string PasteElements(List<(string Name, int Index, string Comment)> found, List<LabelDefinition> labels, string kind)
    {
        var known = found.Where(f => labels.Any(l => l.Name == f.Name)).ToList();
        if (known.Count == 0) return $"先に、{found[0].Name}の{kind}を登録してください。";
        foreach (var f in known) labels.First(l => l.Name == f.Name).SetElement(f.Index, f.Comment);
        LabelsEdited();
        return $"{known.Count}個の要素のコメントを登録しました。";
    }

    public string MergeLabels(List<LabelDefinition> added)
    {
        LabelTable.Merge(_labels, added);
        _auto.RemoveWhere(l => !_labels.Contains(l));
        // 貼り付けたコメントを優先する
        foreach (var (row, label, index) in LinkedRows()) if ((index is { } i ? label.GetElement(i) : label.Comment).Length > 0) ToRow(row, label, index);
        ShowLabels();
        Draw();
        return $"{added.Count}行のラベルを登録しました。";
    }

    public void AddLabel()
    {
        _labels.Add(new() { Name = UniqueName("Label", _labels), Class = _labels.LastOrDefault()?.Class ?? "VAR_GLOBAL" });
        ShowLabels();
    }

    public void DeleteLabels(IEnumerable<ISheetRow> rows)
    {
        foreach (var r in rows.Cast<LabelRow>()) _labels.Remove(r.Definition);
        ShowLabels();
    }

    private static string UniqueName(string name, IEnumerable<LabelDefinition> labels)
    {
        for (var i = 1; ; i++) if (labels.All(l => l.Name != name + i)) return name + i;
    }

    partial void OnSelectedStructChanged(StructItem? oldValue, StructItem? newValue)
    {
        if (oldValue != null) oldValue.PropertyChanged -= Renamed;
        if (newValue != null) newValue.PropertyChanged += Renamed;
        ShowMembers();
        ShowStructNote();

        void Renamed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowStructNote();
    }

    private void ShowStructNote()
    {
        var users = _others.Where(t => t.Structs.Any(s => s.Name == SelectedStruct?.Name.Trim())).Select(t => t.FullName).Distinct().ToList();
        StructNote = users.Count == 0 ? "" : $"この構造体は、次のテンプレートと共通です。ここで変えると、保存するときに確認したうえで、そちらも同じ内容になります: {string.Join("、", users)}";
    }

    /// <summary>まだ使っていない、登録済みの構造体。</summary>
    public List<(string Name, string Text)> Registered() => _library.Where(d => Structs.All(s => s.Name != d.Name))
        .Select(d => (d.Name, $"{d.Name}  (メンバ {d.Members.Count}個、{string.Join("、", _others.Where(t => t.Structs.Any(s => s.Name == d.Name)).Select(t => t.FullName).Distinct())})")).ToList();

    /// <summary>登録済みの構造体を使う。メンバの型になっている構造体も一緒に入れる。</summary>
    public void PickStruct(string name)
    {
        AddFromLibrary(name);
        SelectedStruct = Structs.FirstOrDefault(s => s.Name == name);
        ShowLabels();
    }

    private void AddFromLibrary(string name)
    {
        foreach (var d in StructLibrary.With(_library, name))
        {
            _removed.Remove(d.Name);
            if (Structs.All(s => s.Name != d.Name)) Structs.Add(new(d));
        }
        SelectedStruct ??= Structs.FirstOrDefault();
    }

    /// <summary>ラベルか構造体のメンバの型が登録済みの構造体なら、その定義を使う。この画面で消したものは、もう一度入れない。</summary>
    private void AddRegistered()
    {
        if (!_ready && !UsesStructs) return;
        var types = _labels.Concat(Structs.SelectMany(s => s.Definition.Members)).Select(l => LabelTable.TypeName(l.DataType)).Distinct()
            .Where(n => !_removed.Contains(n) && Structs.All(s => s.Name != n) && _library.Any(d => d.Name == n)).ToList();
        foreach (var n in types) AddFromLibrary(n);
        if (types.Count > 0) UsesStructs = true;
    }

    /// <summary>この画面で変えた構造体のうち、ほかのテンプレートと中身が違うもの。</summary>
    public List<StructConflict> StructConflicts(LadderTemplate built)
    {
        var changed = built.Structs.Where(s => s.Members.Count > 0 && _before.All(b => StructLibrary.Key(b) != StructLibrary.Key(s))).Select(s => s.Name);
        return StructLibrary.Conflicts([built, .. _others], changed);
    }

    private void ShowMembers()
    {
        Members.Clear();
        foreach (var m in SelectedStruct?.Definition.Members ?? []) Members.Add(new(m, linked: false));
    }

    /// <summary>構造体を足す。ラベルのデータ型にあって定義のない名前があれば、その名前にする。</summary>
    public void AddStruct()
    {
        var fbs = InstructionList.Parse(Body).Where(l => l.IsFbCall && l.Args.Count > 0).Select(l => l.Args[0]).ToHashSet();
        var name = _labels.Concat(Structs.SelectMany(s => s.Definition.Members)).Select(l => LabelTable.TypeName(l.DataType))
            .FirstOrDefault(n => n.Length > 0 && !LabelTable.IsBasicType(n) && !fbs.Contains(n) && Structs.All(s => s.Name != n));
        for (var i = 1; name == null; i++) if (Structs.All(s => s.Name != "STRUCT" + i) && _library.All(d => d.Name != "STRUCT" + i)) name = "STRUCT" + i;
        Structs.Add(new(new() { Name = name }));
        SelectedStruct = Structs[^1];
        ShowLabels();
    }

    public void DeleteStruct()
    {
        if (SelectedStruct is not { } s) return;
        Structs.Remove(s);
        _removed.Add(s.Name);
        SelectedStruct = Structs.FirstOrDefault();
        ShowLabels();
    }

    public string? PasteMembers(string text, List<Dictionary<int, string>>? elements = null)
    {
        if (!LabelTable.LooksLikeTable(text)) return null;
        if (LabelElements.ParseText(text) is { } found) return PasteElements(found, SelectedStruct?.Definition.Members ?? [], "メンバ");
        var members = LabelTable.Parse(text);
        SetElements(members, elements);
        return MergeMembers(members);
    }

    public string MergeMembers(List<LabelDefinition> added)
    {
        if (SelectedStruct == null) AddStruct();
        LabelTable.Merge(SelectedStruct!.Definition.Members, added);
        ShowMembers();
        LabelsEdited();
        FillMemberElements();
        return $"{SelectedStruct.Name} に {added.Count}行のメンバを登録しました。";
    }

    public void AddMember()
    {
        if (SelectedStruct == null) AddStruct();
        SelectedStruct!.Definition.Members.Add(new() { Name = UniqueName("Member", SelectedStruct.Definition.Members) });
        ShowMembers();
    }

    public void DeleteMembers(IEnumerable<ISheetRow> rows)
    {
        foreach (var r in rows.Cast<LabelRow>()) SelectedStruct?.Definition.Members.Remove(r.Definition);
        ShowMembers();
    }

    /// <summary>保存しないで閉じるときに、変わったかを調べるための文字。</summary>
    public string DefinitionText => string.Join(',', _order.Select(o => o.Key)) + $"{UsesLabels} {UsesStructs} {UsesFbs}\n" + string.Join('\n', _labels.Concat(Structs.SelectMany(s => s.Definition.Members.Prepend(new() { Name = s.Name })))
        .SelectMany(l => new[] { l.Name, l.DataType, l.Class, l.Device, l.Initial, l.Constant, l.Comment, string.Join('\t', l.Elements ?? []) }));

    private void Draw()
    {
        var lines = InstructionList.Parse(Body);
        if (IsEditingStatement) lines = Circuit.SetStatements(SplitCircuits(), _editing, _editText.Split('\n'), keepBlank: true);
        string Describe(LadderLine line) => DeviceRow.Describe(line, Rows);
        var diagram = _ladder?.CreateDiagram(lines, lines, Describe) ?? LadderDiagram.Create(lines, lines, Describe);
        diagram.LabelVariables.UnionWith(_table.Rows.Where(r => r.IsMaster && r.Prefix.Length == 0 && r.IsLabel).Select(r => r.Variable.Name));
        Diagram = diagram;
    }

    /// <summary>
    /// 表の書き換えを本文と初期値に反映する。セルの入力や貼り付けが終わったときに呼ぶ。
    /// 自動の番号 (M(n+1)) を別の番号にした行は、新しい変数に分ける。
    /// </summary>
    public string? ApplyEdits()
    {
        RememberComments();
        var body = Body;
        var names = TemplateEngine.FindVariables(Body).Concat(_known.Keys).ToHashSet();
        var errors = new List<string>();

        void Move(string from, string to)
        {
            body = TemplateEngine.ReplaceKey(body, from, to);
            _order = _order.Select(o => o.Key == from || o.Key.StartsWith(from + ".") ? (to + o.Key[from.Length..], o.Device) : o).ToList();
            foreach (var (key, comment) in _commentByKey.ToList())
                if (key == from || key.StartsWith(from + ".")) _commentByKey[to + key[from.Length..]] = comment;
        }

        foreach (var e in _table.Rows.Where(e => e.BitOf == null && e.Typed != null))
        {
            var blank = e.IsMaster && e.Device.Length == 0;
            if (e.Error.Length > 0 && !blank) { errors.Add($"{e.Label}: {e.Error}"); continue; }
            if (blank) { e.Variable.Default = ""; continue; }
            if (!e.IsMaster && !e.IsManual) continue;
            var (prefix, number) = TemplateEngine.SplitPrefix(e.Device, Series);
            if (e.IsMaster)
            {
                var old = e.Variable.Default;
                e.Variable.Default = e.Prefix.Length > 0 ? number : e.Device;
                // ラベルの名前を変えたら、定義の名前も変える。ほかの変数でまだ使っていれば、元の定義は残す
                if (e.Prefix.Length == 0 && Label.IsLabel(old) && Label.IsLabel(e.Device) && Label.BaseName(e.Device) is var newName && Label.BaseName(old) is var oldName
                    && newName != oldName && _labels.FirstOrDefault(l => l.Name == oldName) is { } label && _labels.All(l => l.Name != newName))
                    if (UsedLabels().Any(u => Label.BaseName(u.Variable.Default) == oldName)) { var copy = label.Copy(); copy.Name = newName; _labels.Add(copy); }
                    else label.Name = newName;
                // X(n) を M5 にしたら、本文も M(n) にする
                if (e.Prefix.Length > 0 && prefix != e.Prefix)
                    foreach (var p in _table.Rows.Where(p => p.Variable == e.Variable && p.Prefix == e.Prefix && p.BitOf == null && !p.IsManual))
                        Move(p.Key, prefix + p.Key[p.Prefix.Length..]);
                continue;
            }
            var name = TemplateEngine.NewName(names);
            names.Add(name);
            _known[name] = new() { Name = name, Default = number };
            Move(e.Key, prefix.Length > 0 ? $"{prefix}({name})" : "{" + name + "}");
        }
        foreach (var r in Rows.Where(r => r.NewName != null).ToList())
        {
            var (old, name) = (r.Entry.Variable.Name, r.NewName!);
            if (!TemplateEngine.IsValidName(name)) { errors.Add("変数名に空白や { } + - ; , は使えません。"); continue; }
            if (TemplateEngine.FindVariables(body).Contains(name)) { errors.Add($"変数名「{name}」はすでに使われています。"); continue; }
            r.Entry.Variable.Name = name;
            _known.Remove(old);
            _known[name] = r.Entry.Variable;
            foreach (var (key, comment) in _commentByKey.ToList())
                if (TemplateEngine.Rename(key, old, name) is var renamed && renamed != key) _commentByKey[renamed] = comment;
            _order = _order.Select(o => (TemplateEngine.Rename(o.Key, old, name), o.Device)).ToList();
            body = TemplateEngine.Rename(body, old, name);
        }
        // 誤りがあれば、入力した文字を見て直せるように表をそのまま残す
        if (errors.Count > 0 && body == Body) return string.Join("\n", errors.Distinct());
        if (body != Body)
        {
            Rows.Clear(); // 書き方の変わった行のコメントは、もう移してある
            Body = body;
        }
        else { DeviceRow.Regroup(Rows, _table, Rank); RememberOrder(); ShowLabels(); }
        return errors.Count > 0 ? string.Join("\n", errors.Distinct()) : null;
    }

    private List<string> FindProblems()
    {
        // コピーした回路はセルの順なので、命令の並びとしての検査はしない
        if (_ladder == null) return TemplateEngine.FindProblems(Body);
        return _ladder.FindMismatch(InstructionList.Parse(Body)) is { } e ? [e] : [];
    }

    /// <summary>GX Works3 でコピーした回路を登録する。</summary>
    public void PasteClip(List<ClipFormat> formats)
    {
        var ladder = new ClipLadder(formats);
        _ladder = ladder;
        Clip = formats;
        // 前の回路のコメントと並び順は、同じ番号のデバイスにだけ引き継ぐ。書き方 (M(n) など) が同じでも、別のデバイスかもしれない
        RememberComments();
        RememberOrder();
        _order = _order.Where(o => o.Device.Length > 0).Select(o => ("", o.Device)).ToList();
        Rows.Clear();
        _commentByKey.Clear();
        foreach (var (device, comment) in ladder.Comments.Where(c => c.Comment.Trim().Length > 0)) _commentByDevice[device] = comment;
        Body = ladder.Body;
        Refresh(); // 本文が前と同じでも、図は変わっていることがある
        ConvertDevices();
        CheckUses();
        FillMemberElements();
        if (ladder.FixedParts.Count > 0) Message = "FBなど、このアプリがまだ書き換えられない部品が入っています。その部分は、コピーしたときのまま貼り付けられます。";
    }

    public void ConvertDevices()
    {
        var (body, added) = TemplateEngine.DevicesToVariables(Body, _settings.Series, IncludeConstants, Group);
        foreach (var v in added) _known[v.Name] = v;
        Body = body;
        if (Message.Length == 0)
            Message = added.Count > 0 ? $"{added.Count}個の変数を作りました。" : "変数にできるデバイスはありませんでした。";
    }

    public LadderTemplate? TryBuild(out string error)
    {
        if (ApplyEdits() is { } e) { error = e; return null; }
        ConvertDevices(); // 手で書いた番号も、保存するときにすべて変数にする
        error = Name.Trim().Length == 0 ? "テンプレート名を入力してください。"
            : Body.Trim().Length == 0 ? "回路がありません。GX Works3で回路をコピーし、Ctrl+Vで貼り付けてください。"
            : FindProblems() is { Count: > 0 } p ? string.Join("\n", p) : "";
        if (Structs.Any(s => s.Name.Trim().Length == 0) || _labels.Any(l => l.Name.Length == 0)) error = "名前が空のラベルか構造体があります。";
        if (ReferenceLink.Split(Links ?? "").FirstOrDefault(l => ReferenceLink.Parse(l) == null) is { } bad) error = $"参考URLは、https:// か http:// から始まる形で、1行に1つずつ入れてください。\n{bad}";
        if (Structs.GroupBy(s => s.Name.Trim()).FirstOrDefault(g => g.Count() > 1) is { } same) error = $"構造体 {same.Key} が2つ以上あります。1つにしてください。";
        if (error.Length > 0) return null;
        foreach (var s in Structs) if (s.Name != s.Name.Trim()) s.Name = s.Name.Trim();
        var built = new LadderTemplate
        {
            Id = _id, Name = Name.Trim(), Category = Category.Trim(), Description = Description.Trim(), Links = ReferenceLink.Split(Links ?? ""), Body = Body.TrimEnd(), Clip = Clip,
            Comments = Rows.Where(r => r.HasComment && r.Source.Trim().Length > 0).ToDictionary(r => r.Entry.Key, r => r.Source.Trim()),
            Variables = TemplateEngine.FindVariables(Body).Select(n => Copy(Known(n))).ToList(),
            Order = _order.Count == 0 ? [] : Rows.Select(r => r.Entry.Key).ToList(),
            UsesLabels = UsesLabels, UsesStructs = UsesStructs, UsesFbs = UsesFbs,
            Labels = _labels.Where(l => UsesLabels || !_auto.Contains(l)).Select(l => l.Copy()).ToList(), Structs = Structs.Select(s => s.Definition.Copy()).ToList(),
        };
        TemplateEngine.FixSpecial(built, Series); // 表で SM や SD を入れたとき
        return built;
    }
}
