using System.Text;

namespace LadderTemplates.Core;

/// <summary>
/// .NET の BinaryFormatter が書いたデータを、型を作らずに読み、文字列だけを書き換える。
/// 復元 (Deserialize) は任意の型が作られて危険なので行わない。
/// 出典: Microsoft Open Specifications [MS-NRBF] 2.3～2.6。
/// この形式の中には位置を指す値がないので、文字列の長さが変わってもほかの場所は直さなくてよい。
/// </summary>
internal sealed class NrbfDocument
{
    public abstract class Node { public int Start, End; }
    public sealed class Text : Node { public int Id; public string Value = ""; }
    public sealed class Ref : Node { public int Id; }
    public sealed class Obj { public string ClassName = ""; public readonly Dictionary<string, object?> Members = []; }

    private sealed record MemberType(int Kind, int Primitive);
    private sealed record ClassInfo(string Name, string[] Members, MemberType[] Types);
    private sealed record NullRun(int Count);

    // 壊れたデータで止まらないための上限
    private const int MaxDepth = 64, MaxItems = 1_000_000;
    private static readonly object EndMark = new();

    private readonly byte[] _data;
    private readonly BinaryReader _r;
    private readonly Dictionary<int, object> _objects = [];
    private readonly Dictionary<int, ClassInfo> _classes = [];
    private readonly int _rootId;
    private int _depth, _items;

    public List<Text> Texts { get; } = [];
    /// <summary>使われていない番号。新しい文字列を足すときに使う。</summary>
    public int NextId => _objects.Keys.DefaultIfEmpty(0).Max() + 1;

    public NrbfDocument(byte[] data)
    {
        _data = data;
        _r = new BinaryReader(new MemoryStream(data, false), new UTF8Encoding(false, true));
        try
        {
            if (_r.ReadByte() != 0) throw new FormatException("先頭が違います");
            _rootId = _r.ReadInt32();
            _r.ReadInt32();
            if (_r.ReadInt32() != 1 || _r.ReadInt32() != 0) throw new FormatException("バージョンが違います");
            while (ReadRecord() != EndMark) { }
        }
        catch (Exception e) when (e is IOException or ArgumentException)
        {
            throw new FormatException("データが途中で終わっています", e);
        }
    }

    public object? Root => _objects.GetValueOrDefault(_rootId);
    public object? Resolve(object? v) => v is Ref r ? _objects.GetValueOrDefault(r.Id) : v;
    public object? Get(object? obj, string member) => obj is Obj o ? Resolve(o.Members.GetValueOrDefault(member)) : null;

    /// <summary>指定した範囲を差し替えたデータを作る。終わりの印より後ろの余白は捨てる。</summary>
    public byte[] Rewrite(IEnumerable<(Node Target, byte[] NewRecord)> edits)
    {
        var output = new MemoryStream();
        var pos = 0;
        foreach (var (target, record) in edits.OrderBy(e => e.Target.Start))
        {
            output.Write(_data, pos, target.Start - pos);
            output.Write(record);
            pos = target.End;
        }
        output.Write(_data, pos, (int)_r.BaseStream.Position - pos);
        return output.ToArray();
    }

    public static byte[] TextRecord(int id, string value)
    {
        var m = new MemoryStream();
        using var w = new BinaryWriter(m, new UTF8Encoding(false));
        w.Write((byte)6);
        w.Write(id);
        w.Write(value);
        w.Flush();
        return m.ToArray();
    }

    private object? ReadRecord()
    {
        if (++_depth > MaxDepth) throw new FormatException("入れ子が深すぎます");
        try
        {
            while (true)
            {
                var start = (int)_r.BaseStream.Position;
                int type = _r.ReadByte();
                switch (type)
                {
                    case 1: // ClassWithId
                    {
                        var id = _r.ReadInt32();
                        return ReadMembers(id, _classes.GetValueOrDefault(_r.ReadInt32()) ?? throw new FormatException("型の情報がありません"));
                    }
                    case 4 or 5: // SystemClass / Class WithMembersAndTypes
                    {
                        var id = _r.ReadInt32();
                        return ReadMembers(id, ReadClassInfo(type == 5));
                    }
                    case 6: // BinaryObjectString
                    {
                        var t = new Text { Start = start, Id = _r.ReadInt32(), Value = _r.ReadString() };
                        t.End = (int)_r.BaseStream.Position;
                        Texts.Add(t);
                        return _objects[t.Id] = t;
                    }
                    case 7: return ReadBinaryArray();
                    case 8: return ReadPrimitive(_r.ReadByte());
                    case 9: return new Ref { Start = start, Id = _r.ReadInt32(), End = start + 5 };
                    case 10: return null;
                    case 11: return EndMark;
                    case 12: _r.ReadInt32(); _r.ReadString(); continue; // BinaryLibrary
                    case 13: return new NullRun(_r.ReadByte());
                    case 14: return new NullRun(_r.ReadInt32());
                    case 15: // ArraySinglePrimitive
                    {
                        int id = _r.ReadInt32(), length = _r.ReadInt32();
                        return ReadArray(id, length, new(0, _r.ReadByte()));
                    }
                    case 16 or 17: // ArraySingleObject / String
                    {
                        var id = _r.ReadInt32();
                        return ReadArray(id, _r.ReadInt32(), new(2, 0));
                    }
                    default: throw new FormatException($"読めない記録があります(種類 {type})");
                }
            }
        }
        finally { _depth--; }
    }

    private ClassInfo ReadClassInfo(bool hasLibrary)
    {
        var name = _r.ReadString();
        var members = new string[CheckCount(_r.ReadInt32())];
        for (var i = 0; i < members.Length; i++) members[i] = _r.ReadString();
        var kinds = new int[members.Length];
        for (var i = 0; i < kinds.Length; i++) kinds[i] = _r.ReadByte();
        var types = new MemberType[kinds.Length];
        for (var i = 0; i < kinds.Length; i++) types[i] = ReadType(kinds[i]);
        if (hasLibrary) _r.ReadInt32();
        return new(name, members, types);
    }

    private MemberType ReadType(int kind)
    {
        switch (kind)
        {
            case 0 or 7: return new(kind, _r.ReadByte());
            case 3: _r.ReadString(); break;
            case 4: _r.ReadString(); _r.ReadInt32(); break;
            case 1 or 2 or 5 or 6: break;
            default: throw new FormatException("型の種類が不明です");
        }
        return new(kind, 0);
    }

    private Obj ReadMembers(int id, ClassInfo info)
    {
        var obj = new Obj { ClassName = info.Name };
        _objects[id] = obj;
        _classes[id] = info;
        for (var i = 0; i < info.Members.Length; i++) obj.Members[info.Members[i]] = ReadValue(info.Types[i]);
        return obj;
    }

    private object? ReadValue(MemberType t)
    {
        if (t.Kind == 0) return ReadPrimitive(t.Primitive);
        var v = ReadRecord();
        return v != EndMark ? v : throw new FormatException("途中で終わっています");
    }

    private object ReadBinaryArray()
    {
        int id = _r.ReadInt32(), shape = _r.ReadByte(), rank = _r.ReadInt32();
        if (shape > 1 || rank != 1) throw new FormatException("対応していない配列です");
        var length = _r.ReadInt32();
        return ReadArray(id, length, ReadType(_r.ReadByte()));
    }

    private object ReadArray(int id, int length, MemberType t)
    {
        CheckCount(length);
        var items = new List<object?>();
        while (items.Count < length)
        {
            var v = ReadValue(t);
            if (v is not NullRun run) { items.Add(v); continue; }
            if (run.Count < 1 || run.Count > length - items.Count) throw new FormatException("配列の数が合いません");
            for (var i = 0; i < run.Count; i++) items.Add(null);
        }
        return _objects[id] = items.ToArray();
    }

    private int CheckCount(int count)
    {
        if (count < 0 || count > MaxItems - _items) throw new FormatException("数が大きすぎます");
        _items += count;
        return count;
    }

    private object? ReadPrimitive(int type) => type switch
    {
        1 => _r.ReadBoolean(), 2 => _r.ReadByte(), 3 => _r.ReadChar(), 5 or 18 => _r.ReadString(),
        6 => _r.ReadDouble(), 7 => _r.ReadInt16(), 8 => _r.ReadInt32(), 9 or 12 or 13 => _r.ReadInt64(),
        10 => _r.ReadSByte(), 11 => _r.ReadSingle(), 14 => _r.ReadUInt16(), 15 => _r.ReadUInt32(),
        16 => _r.ReadUInt64(), 17 => null, _ => throw new FormatException("値の種類が不明です"),
    };
}
