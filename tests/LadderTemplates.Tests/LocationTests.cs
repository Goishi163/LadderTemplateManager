using LadderTemplates.Core;
using Xunit;

namespace LadderTemplates.Tests;

public sealed class LocationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private string At(params string[] p) => Path.Combine([_dir, .. p]);
    private void Put(string folder, string name, string text = "{}")
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }
    private TemplateLocation Run(string exe, string chosen = "", string last = "", string temp = "") =>
        TemplateLocation.Resolve(At(exe), At("doc"), chosen, last, temp.Length > 0 ? temp : At("temp"));

    [Fact]
    public void The_default_is_next_to_the_exe_and_old_templates_are_copied_once()
    {
        Put(At("doc", "Templates"), "a.json");
        Put(At("doc", "Templates"), "b.json");
        Directory.CreateDirectory(At("app"));
        var r = Run("app");
        Assert.Equal((At("app", "テンプレート"), true), (r.Folder, r.IsImportant));
        Assert.Equal((2, 2), (TemplateLocation.Count(r.Folder), TemplateLocation.Count(At("doc", "Templates"))));
        // 消したテンプレートが、次の起動で戻ってこない
        File.Delete(Path.Combine(r.Folder, "a.json"));
        r = Run("app");
        Assert.Equal(("", 1), (r.Message, TemplateLocation.Count(r.Folder)));
        // EXE を別のフォルダに置き直したら、古い場所ではなく、前回使った場所から引き継ぐ
        Directory.CreateDirectory(At("app2"));
        Assert.Equal(1, TemplateLocation.Count(Run("app2", last: r.Folder).Folder));
        // 何もなければ、何も伝えない
        Directory.CreateDirectory(At("app3"));
        Directory.Delete(At("doc"), true);
        Assert.Equal("", Run("app3").Message);
    }

    [Fact]
    public void Falls_back_when_the_place_cannot_be_used()
    {
        Put(At("doc", "Templates"), "a.json");
        // フォルダを作れない場所 (同じ名前のファイルがある)
        Put(At("app"), "テンプレート");
        var r = Run("app");
        Assert.Equal((At("doc", "Templates"), false), (r.Folder, r.IsImportant));
        Assert.NotEqual("", r.Message);
        r = Run("app", chosen: At("app", "テンプレート", "x"));
        Assert.Equal((At("doc", "Templates"), true), (r.Folder, r.IsImportant));
        // ZIP の中から起動した。前回使った場所があれば、そちらを使う
        Put(At("mine"), "m.json");
        Directory.CreateDirectory(At("temp", "zip"));
        r = Run(Path.Combine("temp", "zip"), last: At("mine"));
        Assert.Equal((At("mine"), true), (r.Folder, r.IsImportant));
        Assert.False(Directory.Exists(At("temp", "zip", "テンプレート")));
        Assert.Equal(At("mine"), Run("app", chosen: At("mine")).Folder);
    }

    [Fact]
    public void Copying_never_overwrites()
    {
        Put(At("x"), "a.json", "new");
        Put(At("x"), "b.json", "new");
        Put(At("y"), "a.json", "keep");
        Assert.Equal(1, TemplateLocation.CopyMissing(At("x"), At("y")));
        Assert.Equal("keep", File.ReadAllText(At("y", "a.json")));
        Assert.True(TemplateLocation.IsSame(At("x"), At("x") + Path.DirectorySeparatorChar));
        Assert.False(TemplateLocation.IsSame(At("x"), At("y")));
    }
}
