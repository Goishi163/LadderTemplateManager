using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>コメントの文字置換の1組。</summary>
public partial class ReplaceRow(Action changed) : ObservableObject
{
    [ObservableProperty] private string _from = "";
    [ObservableProperty] private string _to = "";
    partial void OnFromChanged(string value) => changed();
    partial void OnToChanged(string value) => changed();
}

public sealed record TemplateItem(LadderTemplate Template) : ITreeNode
{
    public bool IsExpanded { get; set; }
    public bool IsClip => Template.Clip != null;
    public string Name => Template.Name;
    /// <summary>一覧でタイトルの横に出すタグ。</summary>
    public List<TemplateTag> Tags { get; } = TemplateTag.Of(Template);
    public string Category => Template.Category.Length > 0 ? Template.Category : "(分類なし)";
}

public sealed record TemplateTag(string Text, string Color, string Background)
{
    public static List<TemplateTag> Of(LadderTemplate t)
    {
        List<TemplateTag> tags = [];
        if (t.UsesLabels == true) tags.Add(new("ラベル", "#0B5CAD", "#E3EFFB"));
        if (t.UsesStructs == true) tags.Add(new("構造体", "#1B6E3C", "#E2F3E8"));
        if (t.UsesFbs == true) tags.Add(new("FB", "#8A4B00", "#FBEBD6"));
        return tags;
    }
}

public partial class MainViewModel : ObservableObject
{
    public TemplateStore Store { get; }
    public AppSettings Settings { get; private set; }
    private List<LadderTemplate> _all = [];
    private List<LadderLine> _completed = [];
    private ClipLadder? _clip;
    private DeviceTable? _table;

    /// <summary>左の一覧。検索しているときは、当てはまるテンプレートだけを、すべて開いて出す。</summary>
    [ObservableProperty] private ObservableCollection<ITreeNode> _nodes = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanMoveUp), nameof(CanMoveDown), nameof(CanResetOrder))] private ITreeNode? _selectedNode;
    private TemplateOrder _order = new();
    private List<TemplateItem> _items = [];
    public ObservableCollection<DeviceRow> Rows { get; } = [];
    /// <summary>n、m、k などの変数と値だけの表。Rows と同じ番号を見ている。</summary>
    public ObservableCollection<ValueRow> Values { get; } = [];
    /// <summary>GX Works3 へ渡すラベルの定義。使うときに変えた名前と、文字置換を反映してある。</summary>
    public ObservableCollection<LabelRow> Labels { get; } = [];
    [ObservableProperty] private bool _hasLabels;
    [ObservableProperty] private string _labelHeader = "";
    [ObservableProperty] private bool _showsLabels;
    [ObservableProperty] private string _labelNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDefinitions), nameof(LabelCopies), nameof(StructCopies))] private List<DefinitionCopy> _definitionCopies = [];
    public IEnumerable<DefinitionCopy> LabelCopies => DefinitionCopies.Where(d => !d.IsStruct);
    public IEnumerable<DefinitionCopy> StructCopies => DefinitionCopies.Where(d => d.IsStruct);
    /// <summary>構造体のメンバの一覧。構造体ごとに見出しを付けて出す。</summary>
    [ObservableProperty] private List<StructRow> _structRows = [];
    [ObservableProperty] private bool _hasStructs;
    [ObservableProperty] private string _structNote = "";
    /// <summary>「ラベル」の表に出す行。実デバイスで出力するときは、FB のインスタンスだけにする。</summary>
    [ObservableProperty] private IEnumerable<LabelRow> _shownLabels = [];

    // ラベルを実デバイスに置き換えて出力する
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UseLabels))] private bool _useDevices;
    public bool UseLabels { get => !UseDevices; set => UseDevices = !value; }
    /// <summary>ラベルを使うテンプレートなので、出力のしかたを選べる。</summary>
    [ObservableProperty] private bool _canUseDevices;
    [ObservableProperty] private string _assignNote = "";
    public ObservableCollection<AssignRow> Assigns { get; } = [];
    /// <summary>種類ごとの先頭の番号。入れると、すべてのラベルに続きの番号が付く。</summary>
    public ObservableCollection<StartRow> Starts { get; } = [];
    private LabelAssignment? _assignment;

    // ラベルと実デバイスの変換表。読み込むと、外すかアプリを終わるまで、どのテンプレートでも使う
    private DeviceMap? _map;
    /// <summary>変換表のファイルと、最後に読み書きしたときの中身。</summary>
    public (string Name, string? Path, byte[] Data)? MapFile { get; private set; }
    public bool HasMap => _map != null;
    public string MapNote => MapFile is { } f ? $"使用中: {f.Name} ({_map!.Rows.Count}行)" : "同じラベルを、ほかのテンプレートでも同じ番号にできます";

    private void UseMap(DeviceMap? map, (string, string?, byte[])? file)
    {
        (_map, MapFile) = (map, file);
        if (_assignment != null) _assignment.Map = map;
        OnPropertyChanged(nameof(HasMap));
        OnPropertyChanged(nameof(MapNote));
        Update();
    }

    /// <summary>変換表を読み込み、いまのテンプレートにも当てはめる。</summary>
    /// <returns>知らせること。なければ空</returns>
    public List<string> ReadMap(byte[] data, string name, string? path)
    {
        var map = DeviceMap.Parse(data);
        if (map.Rows.Count == 0) throw new LadderFormatException("変換表に、ラベルの行がありません。");
        var problems = map.FindProblems(Settings.Series);
        // 表にあるラベルは、先に入れてあった番号より、表の番号を使う
        foreach (var a in Assigns.Where(a => map.Find(a.Entry.FullName) != null)) a.Entry.Typed = null;
        UseMap(map, (name, path, data));
        problems.AddRange(Assigns.Where(a => a.Entry.Error.Length > 0 && a.Entry.Device.Length > 0 && map.Find(a.Entry.FullName) != null).Select(a => $"{a.Name}: {a.Entry.Error}").Where(p => !problems.Contains(p)));
        Status = $"変換表を読み込みました: {name} ({map.Rows.Count}行、この回路で使うラベル {Assigns.Count(a => map.Find(a.Entry.FullName) != null)}件)";
        return problems;
    }

    /// <summary>いまの割り付けを加えた変換表。</summary>
    public DeviceMap CreateMap() => _assignment!.ToMap(CommentOf);

    /// <summary>書き出すときに最初に入れておくファイル名。変換表を使っていれば、同じ表に足せるよう、その名前にする。</summary>
    public string MapFileName => MapFile?.Name ?? DeviceMap.FileNameOf(Assigns.Where(a => a.Entry.Error.Length == 0 && a.Device.Length > 0).Select(a =>
        (a.Entry.Root, a.Entry.StructName.Length == 0 ? "" : Labels.FirstOrDefault(l => l.Name == a.Entry.Root) is { } l ? LabelTable.TypeName(l.DataType) : a.Entry.StructName)));

    /// <summary>変換表の画面が最初に開くフォルダ。EXE と同じ場所の「変換表」で、なければ作る。別の場所の表を使っていても、いつもここから始める。</summary>
    public static string MapFolder()
    {
        var folder = Path.Combine(App.ExeFolder, "変換表");
        try { Directory.CreateDirectory(folder); return folder; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return App.ExeFolder; } // 書き込めない場所に EXE があるとき
    }

    /// <summary>書き出した表を、次のテンプレートでもそのまま使う。</summary>
    public void MapSaved(DeviceMap map, byte[] data, string name, string? path)
    {
        var added = map.Rows.Count - (_map?.Rows.Count ?? 0);
        var left = Assigns.Count(a => a.Entry.Error.Length > 0 || a.Device.Length == 0);
        UseMap(map, (name, path, data));
        Status = $"変換表を保存しました: {name} ({map.Rows.Count}行、追加 {added}行)。続けて選ぶテンプレートでも、この表の番号を使います。" + (left > 0 ? $" 番号の決まっていないラベル {left}件は入っていません。" : "");
    }

    public void ClearMap()
    {
        UseMap(null, null);
        Status = "変換表を外しました。ファイルは消していません。";
    }
    /// <summary>利用者が出力を切り替えたとき。次のテンプレートと次の起動でも、同じ出力で始める。</summary>
    partial void OnUseDevicesChanged(bool value)
    {
        Settings.KeepsLabels = !value;
        if (value) HidesTable = false; // 割り付けを入力できるようにする
        Store.SaveSettings(Settings);
        Update();
    }

    /// <summary>回路で使っていないラベルが登録されているか。同じプログラムへ番号を変えて何度も貼り付けると名前が重複するので、ふだんは出さない。</summary>
    [ObservableProperty] private bool _hasUnusedLabels;
    [ObservableProperty] private bool _showsUnusedLabels;
    partial void OnShowsUnusedLabelsChanged(bool value) { if (Selected != null && _table != null) UpdateLabels(); }

    public bool HasDefinitions => DefinitionCopies.Count > 0;
    public ObservableCollection<ReplaceRow> Replaces { get; } = [];

    [ObservableProperty] private string _search = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowsList), nameof(IsClip), nameof(IsText))] private TemplateItem? _selected;
    [ObservableProperty] private LadderDiagram? _diagram;
    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _problem = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTemplates))] private bool _isEmpty;
    public bool HasTemplates => !IsEmpty;
    /// <summary>すべてのテンプレート。左の一覧と同じ順。</summary>
    public IReadOnlyList<LadderTemplate> Templates => CategoryNode.Templates(CategoryNode.Build(_all.Select(t => new TemplateItem(t)), _ => true, _order)).Select(i => i.Template).ToList();
    public TemplateOrder Order => _order;
    public bool HasSelection => Selected != null;
    /// <summary>GX Works3 からコピーして登録したテンプレート。直接貼り付けられる。</summary>
    public bool IsClip => Selected?.IsClip == true;
    public bool IsText => Selected?.IsClip == false;
    public string SeriesText => "機種: " + (Settings.Series == PlcSeries.IqF ? "iQ-F (FX5)、X/Yは8進数" : "iQ-R、X/Yは16進数");

    /// <summary>起動したときに、画面を出して伝えること。</summary>
    public string StartupMessage { get; } = "";

    public MainViewModel(TemplateStore store, TemplateLocation? location = null)
    {
        Store = store;
        Settings = store.LoadSettings();
        store.RemoveSamples();
        Reload(null);
        if (location == null) return;
        if (location.IsImportant) StartupMessage = location.Message;
        else if (location.Message.Length > 0) Status = location.Message;
        RememberFolder();
    }

    // 左の一覧、表、ラダーを隠す。表とラダーは、片方を隠すともう片方を出す (画面が空にならないようにするため)。次に起動したときのために覚えておく
    public bool HidesList { get => Settings.HidesList; set { if (value != Settings.HidesList) { Settings.HidesList = value; ViewChanged(); } } }
    public bool HidesTable { get => Settings.HidesTable; set { if (value != Settings.HidesTable) { Settings.HidesTable = value; if (value) Settings.HidesLadder = false; ViewChanged(); } } }
    public bool HidesLadder { get => Settings.HidesLadder; set { if (value != Settings.HidesLadder) { Settings.HidesLadder = value; if (value) Settings.HidesTable = false; ViewChanged(); } } }
    /// <summary>テンプレートを選んでいないときは、隠していても一覧を出す。</summary>
    public bool ShowsList => !HidesList || !HasSelection;

    private void ViewChanged()
    {
        foreach (var name in new[] { nameof(HidesList), nameof(HidesTable), nameof(HidesLadder), nameof(ShowsList) }) OnPropertyChanged(name);
        try { Store.SaveSettings(Settings); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void RememberFolder()
    {
        if (Settings.LastFolder == Store.TemplateFolder) return;
        Settings.LastFolder = Store.TemplateFolder;
        try { Store.SaveSettings(Settings); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>保存場所を変える。前の場所のファイルは消さない。</summary>
    public void ChangeFolder(string folder, bool copy)
    {
        var count = copy ? TemplateLocation.CopyMissing(Store.TemplateFolder, folder) : 0;
        Store.UseFolder(folder);
        RememberFolder();
        Reload(null);
        Status = $"保存場所を変えました: {folder}" + (copy ? $" ({count}件をコピーしました)" : "");
    }

    public void Reload(string? selectId)
    {
        _all = Store.LoadAll(out var failed);
        _order = Store.LoadOrder();
        foreach (var t in _all) Normalize(t, Settings.Series);
        var structs = StructLibrary.All(_all);
        foreach (var t in _all) StructLibrary.Link(t, structs);
        IsEmpty = _all.Count == 0;
        Status = failed.Count > 0 ? "読み込めないテンプレートがあります: " + string.Join(", ", failed) : "";
        selectId ??= Selected?.Template.Id;
        Selected = null;
        Filter();
        if (_items.FirstOrDefault(i => i.Template.Id == selectId) is { } found) { Selected = found; return; }
        // 起動したときなど。先頭を選んでおくが、閉じてある分類は開かない
        _keepsClosed = true;
        try { Selected = CategoryNode.Templates(Nodes).FirstOrDefault(); }
        finally { _keepsClosed = false; }
    }

    /// <summary>以前の版で保存したものを、いまの書き方に直す。</summary>
    private static void Normalize(LadderTemplate t, PlcSeries series)
    {
        TemplateEngine.MakeAllVariable(t, series);
        SampleTemplates.Upgrade(t);
        t.InferUses();
    }

    public IReadOnlyList<LadderTemplate> AllTemplates => _all;

    /// <summary>登録済みのテンプレートどうしで、選んだ構造体の定義にそろえる。元のファイルは控えを取る。</summary>
    public void UnifyStructs(List<StructDefinition> chosen)
    {
        var backup = SaveStructs(chosen, backup: true, out var count);
        Reload(null);
        Status = $"構造体の定義をそろえました。変えたテンプレート {count}件" + (backup != null ? $" (元のファイルの控え: {backup})" : "");
    }

    /// <summary>編集したテンプレートを保存し、変えた構造体を、同じ構造体を使うテンプレートにも入れる。</summary>
    public void SaveEdited(LadderTemplate saved, List<StructDefinition> chosen)
    {
        if (_all.FirstOrDefault(t => t.Id == saved.Id) is { } old) StructLibrary.FollowComments(saved, old.Structs);
        StructLibrary.Apply([saved], chosen);
        StructLibrary.Link(saved, StructLibrary.All(_all));
        Store.Save(saved);
        _all = [.. _all.Where(t => t.Id != saved.Id), saved];
        SaveStructs(chosen, backup: false, out var count);
        Reload(saved.Id);
        Status = $"「{saved.FullName}」を保存しました。" + (count > 0 ? $"同じ構造体を使うテンプレート {count}件も変えました。" : "");
    }

    private string? SaveStructs(List<StructDefinition> chosen, bool backup, out int count)
    {
        var changed = StructLibrary.Apply(_all, chosen);
        count = changed.Count;
        var folder = backup ? Store.Backup(changed, DateTime.Now) : null;
        try { foreach (var t in changed) Store.Save(t); }
        catch { Reload(null); throw; } // 途中で失敗したら、保存できたところまでを出す。残りは、次に起動したときの確認で選び直せる
        return folder;
    }

    /// <summary>読み込むことにしたテンプレートの構造体のうち、読み込んだ後に残るテンプレートと中身が違うもの。</summary>
    public List<StructConflict> ImportConflicts(IReadOnlyCollection<TransferRow> rows)
    {
        var incoming = rows.Where(r => r.Choice != TransferRow.Skip).ToList();
        var kept = _all.Except(incoming.Where(r => r.Choice == TransferRow.Overwrite).Select(r => r.Current!));
        return StructLibrary.Conflicts([.. kept, .. incoming.Select(r => r.Template)], incoming.SelectMany(r => r.Template.Structs).Select(s => s.Name));
    }

    /// <summary>書き出したファイルを読み、いまの一覧と比べる。まだ保存しない。</summary>
    public (List<ImportItem> Items, PlcSeries Series) ReadImport(byte[] file)
    {
        var (templates, series) = TemplateExchange.Read(file);
        foreach (var t in templates) Normalize(t, series);
        return (TemplateExchange.Compare(templates, _all), series);
    }

    /// <summary>選んだとおりに保存する。上書きは、選んだ行だけで行う。</summary>
    /// <param name="order">ファイルに入っていた一覧の順番</param>
    /// <param name="structs">中身の違う構造体について、選んだ定義</param>
    public void Import(IReadOnlyCollection<TransferRow> rows, TemplateOrder order, List<StructDefinition> structs)
    {
        StructLibrary.Apply(rows.Select(r => r.Template).ToList(), structs);
        var ids = new Dictionary<string, string>(); // ファイルの Id → 保存した Id
        var used = _all.ToList();
        int added = 0, replaced = 0;
        string? select = null;
        foreach (var r in rows)
        {
            var t = r.Template;
            var id = t.Id;
            if (r.Choice == TransferRow.Skip) { if (r.Current != null) ids[id] = r.Current.Id; continue; }
            if (r.Choice == TransferRow.Overwrite) { t.Id = r.Current!.Id; replaced++; }
            else
            {
                // 名前を変えずに足すときも、いまあるファイルを上書きしないように、同じ Id は使わない
                if (used.Any(u => u.Id == t.Id)) t.Id = Guid.NewGuid().ToString("N");
                if (r.Choice == TransferRow.Rename)
                    t.Name = TemplateExchange.UniqueName(t.Name, used.Where(u => u.Uses.SequenceEqual(t.Uses)).Select(u => u.Name));
                used.Add(t);
                added++;
            }
            Store.Save(t);
            ids[id] = t.Id;
            select ??= t.Id;
        }
        Search = "";
        Reload(select);
        string? backup = null;
        var unified = 0;
        if (structs.Count > 0)
        {
            backup = SaveStructs(structs, backup: true, out unified);
            Reload(select);
        }
        if (_order.Merge(order, ids, _all))
        {
            Store.SaveOrder(_order);
            Reload(select);
        }
        Status = $"インポートしました。追加 {added}件、上書き {replaced}件"
            + (unified > 0 ? $"、構造体をそろえたテンプレート {unified}件 (元のファイルの控え: {backup})" : "");
    }

    private void Filter()
    {
        var keep = Selected;
        var words = Search.Split((char[])[' ', '　'], StringSplitOptions.RemoveEmptyEntries);
        _items = [];
        foreach (var t in _all)
        {
            var text = $"{t.Name} {t.Category} {t.Description} {string.Join(' ', TemplateTag.Of(t).Select(g => g.Text))}";
            if (words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase))) _items.Add(new(t));
        }
        SaveCollapsed();
        var searching = words.Length > 0;
        Nodes = CategoryNode.Build(_items, path => searching || !Settings.Collapsed.Contains(path), _order);
        if (!searching)
            foreach (var n in CategoryNode.All(Nodes))
                n.PropertyChanged += (_, _) => SaveCollapsed();
        _searching = searching;
        RefreshMove();
        Selected = _items.FirstOrDefault(i => i.Template == keep?.Template);
    }

    private bool _searching;

    /// <summary>並べ替えられる相手。同じ分類の中の、分類どうしかテンプレートどうし。検索中は一部しか出ていないので、並べ替えない。</summary>
    public IReadOnlyList<ITreeNode> Siblings(ITreeNode? node) =>
        node == null || _searching ? [] : ListOf(node).List.Where(n => n is CategoryNode == node is CategoryNode).ToList();

    private (string Path, ObservableCollection<ITreeNode> List) ListOf(ITreeNode node) =>
        CategoryNode.All(Nodes).FirstOrDefault(c => c.Children.Contains(node)) is { } parent ? (parent.Path, parent.Children) : ("", Nodes);

    private int IndexOfSelected => SelectedNode is { } n ? Siblings(n).ToList().IndexOf(n) : -1;
    public bool CanMoveUp => IndexOfSelected > 0;
    public bool CanMoveDown => IndexOfSelected is >= 0 and var i && i < Siblings(SelectedNode).Count - 1;
    /// <summary>選んでいるものの並びを、手で変えてあるか。</summary>
    public bool CanResetOrder => !_searching && SelectedNode is { } n && _order.Find(ListOf(n).Path) is { } g && (n is CategoryNode ? g.Categories : g.Templates).Count > 0;
    private void RefreshMove() { foreach (var name in new[] { nameof(CanMoveUp), nameof(CanMoveDown), nameof(CanResetOrder) }) OnPropertyChanged(name); }

    public void MoveSelected(int step)
    {
        if (step < 0 ? CanMoveUp : CanMoveDown) MoveTo(SelectedNode!, IndexOfSelected + step);
    }

    /// <summary>並べ替えて、すぐに保存する。</summary>
    /// <param name="index">Siblings の中での、動かした後の番号</param>
    public void MoveTo(ITreeNode node, int index)
    {
        var siblings = Siblings(node).ToList();
        if (index < 0 || index >= siblings.Count || siblings.IndexOf(node) == index) return;
        var (path, list) = ListOf(node);
        var to = list.IndexOf(siblings[index]);
        siblings.Remove(node);
        siblings.Insert(index, node);
        _order.Set(path, node is CategoryNode, siblings.Select(n => n is CategoryNode c ? c.Name : ((TemplateItem)n).Template.Id).ToList());
        Store.SaveOrder(_order);
        list.Move(list.IndexOf(node), to);
        SelectedNode = node; // 動かすと、一覧の選択が外れることがある
        RefreshMove();
        Status = "";
    }

    /// <summary>選んでいるものと同じ並びを、名前順に戻す。</summary>
    public void ResetOrder()
    {
        if (!CanResetOrder) return;
        var (node, key) = (SelectedNode!, SelectedNode is CategoryNode c ? c.Path : null);
        _order.Set(ListOf(node).Path, node is CategoryNode, []);
        Store.SaveOrder(_order);
        Filter();
        if (key != null) SelectedNode = CategoryNode.All(Nodes).FirstOrDefault(n => n.Path == key);
        Status = "名前順に戻しました。";
    }

    /// <summary>閉じてある分類を覚える。検索中の開閉は覚えない。</summary>
    private void SaveCollapsed()
    {
        if (_searching || _expandingAll || Nodes.Count == 0) return;
        var all = CategoryNode.All(Nodes).ToList();
        var closed = Settings.Collapsed.Where(p => all.All(n => n.Path != p)).Concat(all.Where(n => !n.IsExpanded).Select(n => n.Path)).Distinct().ToList();
        if (closed.SequenceEqual(Settings.Collapsed)) return;
        Settings.Collapsed = closed;
        try { Store.SaveSettings(Settings); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private bool _expandingAll;
    public bool HasCategories => Nodes.Any(n => n is CategoryNode);
    partial void OnNodesChanged(ObservableCollection<ITreeNode> value) => OnPropertyChanged(nameof(HasCategories));

    /// <summary>中の分類も含めて、すべて開くか閉じる。設定に書くのは最後の1回だけにする。</summary>
    public void ExpandAll(bool expand)
    {
        _expandingAll = true;
        try { foreach (var n in CategoryNode.All(Nodes).ToList()) n.IsExpanded = expand; }
        finally { _expandingAll = false; }
        SaveCollapsed();
    }

    /// <summary>新しいテンプレートの分類。選んでいる分類か、選んでいるテンプレートの分類にする。</summary>
    public string CurrentCategory => SelectedNode is CategoryNode c ? c.Path : Selected?.Template.Category ?? "";
    public List<string> Categories => _all.Select(t => string.Join('/', LadderTemplate.CategoryPath(t.Category))).Where(c => c.Length > 0).Distinct().Order().ToList();

    partial void OnSelectedNodeChanged(ITreeNode? value)
    {
        if (value is TemplateItem item) Selected = item;
    }

    partial void OnSearchChanged(string value) => Filter();

    private bool _keepsClosed;
    partial void OnSelectedChanged(TemplateItem? value)
    {
        // 閉じた分類の中にあれば、見えるように開く
        if (value != null && !_keepsClosed)
            foreach (var n in CategoryNode.All(Nodes).Where(n => CategoryNode.Templates(n.Children).Contains(value))) n.IsExpanded = true;
        SelectedNode = value;
        _useDevices = false; // 置き換えられるラベルがあるかを調べてから、最後に決める
        _assignment = null;
        Assigns.Clear();
        Starts.Clear();
        Labels.Clear();
        Rows.Clear();
        Values.Clear();
        _clip = null;
        _table = null;
        if (value != null)
        {
            var t = value.Template;
            try { if (t.Clip != null) _clip = new(t.Clip); }
            catch (LadderFormatException) { } // Update で「壊れている」と出す
            Replaces.Clear();
            AddReplace(); // 何を置き換えるかは利用者が決めるので、空の1行だけを出す
            _table = new(t) { Replace = Replace };
            _table.Update(Settings.Series);
            _assignment = new(t.Structs, t.UsesFbs == true) { Map = _map };
            foreach (var r in DeviceRow.Sorted(_table.Rows.Select(e => new DeviceRow(e, t.Comments.GetValueOrDefault(e.Key, ""), Replace, Update)), Rank)) Rows.Add(r);
            // 変数の値も、デバイスの表と同じ順に並べる
            foreach (var r in Rows.Where(r => r.Entry.IsMaster)) Values.Add(new(r.Entry, () => Settings.Series, Update));
        }
        else CanUseDevices = false;
        Update();
        // 登録はラベル、使うときは実デバイスということが多いので、置き換えられるなら実デバイスで始める
        if (CanUseDevices && !Settings.KeepsLabels)
        {
            _useDevices = true;
            Update();
        }
        OnPropertyChanged(nameof(UseDevices));
        OnPropertyChanged(nameof(UseLabels));
    }

    public void AddReplace() => Replaces.Add(new(Update));

    private string Replace(string text) => CommentText.Replace(text, Replaces.Select(p => (p.From.Trim(), p.To.Trim())));

    private int Rank(DeviceRow r) => RowOrder.Rank(Selected!.Template.Order, r.Entry.Key);

    /// <summary>種類が変わった行を、その種類の見出しの下へ移す。入力が終わったときに呼ぶ。</summary>
    public void Regroup()
    {
        if (_table != null) DeviceRow.Regroup(Rows, _table, Rank);
    }

    public void ApplySettings(AppSettings s)
    {
        Settings = s;
        OnPropertyChanged(nameof(Settings));
        Store.SaveSettings(s);
        OnPropertyChanged(nameof(SeriesText));
        Update();
    }

    private void Update()
    {
        if (Selected == null || _table == null) { Diagram = null; Problem = ""; IsReady = false; return; }
        _table.Update(Settings.Series);
        foreach (var r in Rows) r.Refresh();
        foreach (var v in Values) v.Refresh();
        var raw = InstructionList.Parse(Selected.Template.Body);
        // 誤った値は図に入れず、変数のまま見せる
        _completed = TemplateEngine.Apply(raw, new Dictionary<string, string>(), Settings.Series, _table.Devices)
            .Select(l => l with { Note = Replace(l.Note) }).ToList();
        Problem = _table.Rows.FirstOrDefault(r => r.Error.Length > 0) is { } bad ? $"{bad.Label}: {bad.Error}"
            : !IsClip ? string.Join(" / ", TemplateEngine.FindProblems(Selected.Template.Body))
            : _clip == null ? "保存された回路を読めません。もう一度登録してください。" : _clip.FindMismatch(raw) ?? "";
        UpdateLabels();
        UpdateAssigns(raw);
        string Describe(LadderLine line) => DeviceRow.Describe(line, Rows);
        Diagram = _clip?.CreateDiagram(raw, _completed, Describe) ?? LadderDiagram.Create(raw, _completed, Describe);
        IsReady = Problem.Length == 0;
    }

    /// <summary>割り付けの表を作り、実デバイスで出力するときは命令を置き換える。</summary>
    private void UpdateAssigns(List<LadderLine> raw)
    {
        var assignment = _assignment!;
        assignment.Update(raw, _completed, Labels.Select(r => r.Definition).ToList(),
            _table!.Rows.Where(r => r.IsUsed && r.Error.Length == 0 && !r.IsLabel).Select(r => r.Device), Settings.Series);
        CanUseDevices = assignment.Rows.Count > 0 || UseDevices;
        if (assignment.Rows.Select(r => (r, r.StructName)).SequenceEqual(Assigns.Select(a => (a.Entry, a.Entry.StructName)))) foreach (var a in Assigns) a.Refresh();
        else
        {
            Assigns.Clear();
            foreach (var r in assignment.Rows) Assigns.Add(new(r, CommentOf, Update));
        }
        if (assignment.Starts.SequenceEqual(Starts.Select(s => s.Start))) foreach (var s in Starts) s.Refresh();
        else
        {
            Starts.Clear();
            foreach (var s in assignment.Starts) Starts.Add(new(s, Update));
        }
        if (!UseDevices) return;
        _completed = assignment.Apply(_completed);
        if (Problem.Length == 0) Problem = assignment.Problem;
        List<string> notes = [];
        if (assignment.Instances.Count > 0)
            notes.Add($"FBのインスタンス {string.Join("、", assignment.Instances)} は、デバイスに置き換えられないのでラベルのまま出力します。FBの中のラベルも変わりません。");
        if (IsClip) notes.Add("貼り付けた後に、ラベルがデバイスになっているか確認してください。");
        AssignNote = string.Join("\n", notes);
    }

    private string CommentOf(AssignEntry e) =>
        Rows.FirstOrDefault(r => r.Entry.Key == e.Key)?.Comment is { Length: > 0 } c ? c : Replace(e.DefinitionComment);

    /// <summary>GX Works3 のデバイスコメントの画面に貼り付ける範囲。</summary>
    public List<DeviceCommentRange> DeviceComments() => DeviceCommentRange.Create(Assigns.Where(a => a.Entry.Error.Length == 0).Select(a => (a.Device, a.Comment))
        .Concat(Rows.Where(r => r.HasComment && !Label.IsLabel(r.Device)).Select(r => (r.Device, r.Comment)))
        .Where(p => p.Comment.Length > 0 && TemplateEngine.IsCommentable(p.Device) && !Label.IsLabel(p.Device)), Settings.Series);

    /// <summary>配列の要素のコメント。回路で使う要素は、表のコメントと、変えた番号 (Data[0] を Data[5] にした) に合わせる。</summary>
    private void SetElements(LabelDefinition source, LabelDefinition result, List<DeviceEntry> used)
    {
        foreach (var (i, c) in source.Elements?.ToList() ?? []) result.SetElement(i, Replace(c));
        var rows = used.Where(r => r.Error.Length == 0 && Label.BaseName(r.Device) == result.Name)
            .Select(r => (Was: LabelElements.TrySplit(r.Variable.Default, out var name, out var a) && name == source.Name ? a : (int?)null,
                Now: LabelElements.TrySplit(r.Device, out _, out var b) ? b : (int?)null, Rows.FirstOrDefault(x => x.Entry == r)?.Comment))
            .Where(r => r is { Was: not null, Now: not null }).ToList();
        foreach (var r in rows.Where(r => r.Was != r.Now)) result.SetElement(r.Was!.Value, "");
        foreach (var r in rows)
            // 要素のコメントがなく、ラベル全体のコメントが出ているだけなら、要素のコメントにはしない
            if (r.Comment != result.Comment || source.GetElement(r.Was!.Value).Length > 0) result.SetElement(r.Now!.Value, r.Comment ?? "");
    }

    /// <summary>「ラベルコメント」ウィンドウへ渡せる、要素のコメントのある配列。</summary>
    public List<ElementCopy> ElementCopies(bool structs) =>
        [.. DefinitionCopies.Where(d => d.IsStruct == structs).SelectMany(d => d.Labels.Select(l => (d, l, Comments: LabelElements.Comments(l)))).Where(x => x.Comments.Count > 0)
            .Select(x => new ElementCopy(structs ? $"{x.d.Title} の {x.l.Name}" : x.l.Name, structs,
                $"{x.l.Name}[{LabelElements.RangeOf(x.l.DataType)!.Value.First}]", x.d.Title + "の画面", x.Comments))];
    [ObservableProperty] private bool _hasLabelElements;
    [ObservableProperty] private bool _hasStructElements;

    private void UpdateLabels()
    {
        var t = Selected!.Template;
        var used = _table!.Rows.Where(r => r.IsMaster && r.Prefix.Length == 0 && Label.IsLabel(r.Variable.Default)).ToList();
        var fbs = InstructionList.Parse(t.Body).Where(l => l.IsFbCall && l.Args.Count > 0).Select(l => l.Args[0]).Distinct().ToList();
        bool labels = t.UsesLabels == true, structs = t.UsesStructs == true, fb = t.UsesFbs == true;
        var header = UseDevices ? "FB" : string.Join("・", TemplateTag.Of(t).Select(g => g.Text).Where(g => g != "構造体"));
        if (header != LabelHeader) HasLabels = false; // 出したまま文字だけ変えると、タブの幅が前のままになって見切れる
        LabelHeader = header;
        HasLabels = UseDevices ? fb : labels || fb;
        ShowsLabels = labels;

        var rows = LabelTable.Resolve(t.Labels, used.Select(r => (r.Variable.Default, r.Error.Length > 0 ? r.Variable.Default : r.Device)).ToList());
        foreach (var (source, result) in rows)
        {
            result.Name = Replace(result.Name);
            var comment = used.FirstOrDefault(r => Label.BaseName(r.Variable.Default) == source.Name && Label.BaseName(r.Device) == result.Name && Label.BaseName(r.Device) == r.Device);
            result.Comment = comment != null && Rows.FirstOrDefault(r => r.Entry == comment)?.Comment is { Length: > 0 } c ? c : Replace(result.Comment);
            SetElements(source, result, used);
        }
        // 割付けを入力している途中で行を作り直さないよう、並びが同じなら中身だけを直す
        if (Labels.Count == rows.Count && Labels.Zip(rows).All(p => p.First.DataType == p.Second.Result.DataType && p.First.Class == p.Second.Result.Class))
            foreach (var (row, (_, result)) in Labels.Zip(rows))
            {
                (row.Definition.Name, row.Definition.Comment, row.Definition.Elements) = (result.Name, result.Comment, result.Elements);
                row.Refresh();
            }
        else
        {
            var devices = Labels.GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.First().Device);
            Labels.Clear();
            foreach (var (_, result) in rows)
            {
                result.Device = devices.GetValueOrDefault(result.Name, result.Device);
                Labels.Add(new(result, linked: true, use: true));
            }
        }

        var instances = used.Where(r => r.FbType.Length > 0).Select(r => Label.BaseName(r.Device)).ToHashSet();
        // 変数にしていないラベルは、回路の文字に名前がそのまま残っている
        var inCircuit = rows.Select(r => used.Any(u => Label.BaseName(u.Variable.Default) == r.Source.Name) || t.Body.Contains(r.Source.Name)).ToList();
        HasUnusedLabels = labels && !UseDevices && inCircuit.Contains(true) && inCircuit.Contains(false);
        var hidesUnused = HasUnusedLabels && !ShowsUnusedLabels;
        List<LabelRow> shown = Labels.Where((r, i) => UseDevices ? instances.Contains(r.Name) || fbs.Contains(LabelTable.TypeName(r.DataType)) : !hidesUnused || inCircuit[i]).ToList();
        if (!shown.SequenceEqual(ShownLabels)) ShownLabels = shown;

        List<string> notes = [];
        var known = t.Labels.Select(l => l.Name).ToHashSet();
        if (labels && !UseDevices && used.Where(r => fb || r.FbType.Length == 0).Select(r => Label.BaseName(r.Variable.Default)).Where(n => !known.Contains(n)).Distinct().ToList() is { Count: > 0 } missing)
            notes.Add("定義を登録していないラベル: " + string.Join("、", missing));
        if (labels && !UseDevices && t.Labels.Where(l => l.DataType.Length == 0).Select(l => l.Name).ToList() is { Count: > 0 } blank)
            notes.Add("データ型を登録していないラベル: " + string.Join("、", blank));
        if (fb && fbs.Count > 0) notes.Add($"貼り付け先のプロジェクトに用意するFB: {string.Join("、", fbs)} (FBの中身は、このアプリでは渡せません)");
        LabelNote = string.Join("\n", notes);

        List<DefinitionCopy> copies = [];
        void Add(string title, IEnumerable<LabelDefinition> labels, bool global, bool isStruct = false)
        {
            if (labels.ToList() is { Count: > 0 } list) copies.Add(new(title, list, global, isStruct));
        }
        Add("グローバルラベル", (labels ? shown : []).Select(r => r.Definition).Where(d => d.IsGlobal), true);
        Add("ローカルラベル", (labels ? shown : []).Select(r => r.Definition).Where(d => !d.IsGlobal), false);
        foreach (var s in structs && !UseDevices ? t.Structs : [])
            Add("構造体 " + s.Name, s.Members.Select(m => { m = m.Copy(); m.Comment = Replace(m.Comment); foreach (var (i, c) in m.Elements?.ToList() ?? []) m.SetElement(i, Replace(c)); return m; }), false, true);
        if (!copies.Select(c => c.Title).SequenceEqual(DefinitionCopies.Select(c => c.Title))) DefinitionCopies = copies;
        else foreach (var (old, now) in DefinitionCopies.Zip(copies)) (old.Labels, old.Global) = (now.Labels, now.Global);
        (HasLabelElements, HasStructElements) = (ElementCopies(false).Count > 0, ElementCopies(true).Count > 0);

        HasStructs = structs && !UseDevices;
        // 配列のメンバは、コメントのある要素も出す
        var members = copies.Where(c => c.IsStruct).SelectMany(c => c.Labels.SelectMany(m => LabelElements.Comments(m)
            .Select((x, i) => new StructRow(c.Title, $"{m.Name}[{LabelElements.RangeOf(m.DataType)!.Value.First + i}]", "", "", "", "", x)).Where(r => r.Comment.Length > 0)
            .Prepend(new(c.Title, m.Name, m.DataType, m.Class, m.Initial, m.Constant, m.Comment)))).ToList();
        if (!members.SequenceEqual(StructRows)) StructRows = members;
        // 回路で使っていないラベルの型は、FBかもしれないので数えない
        var unknown = rows.Where((_, i) => inCircuit[i]).Select(r => r.Source).Concat(t.Structs.SelectMany(s => s.Members)).Select(l => LabelTable.TypeName(l.DataType))
            .Where(n => n.Length > 0 && !LabelTable.IsBasicType(n) && !fbs.Contains(n)).Concat(t.Structs.Where(s => s.Members.Count == 0).Select(s => s.Name))
            .Where(n => t.Structs.All(s => s.Name != n || s.Members.Count == 0)).Distinct().ToList();
        StructNote = !HasStructs || unknown.Count == 0 && members.Count > 0 ? ""
            : (unknown.Count > 0 ? $"定義を登録していない構造体: {string.Join("、", unknown)}" : "構造体の定義をまだ登録していません。")
                + "\nリボンの「編集」を押し、「構造体」のタブに、GX Works3の構造体の画面でコピーした行を貼り付けると、ここに出ます。";
    }

    public List<ClipFormat> BuildClip()
    {
        var comments = new Dictionary<string, string>();
        foreach (var r in Rows.Where(r => r.HasComment).OrderBy(r => r.Comment.Length == 0)) comments.TryAdd(r.Device, r.Comment);
        if (UseDevices) foreach (var a in Assigns.Where(a => a.Comment.Length > 0)) comments[a.Device] = a.Comment;
        return _clip!.Build(_completed, Settings.Series, comments);
    }
}
