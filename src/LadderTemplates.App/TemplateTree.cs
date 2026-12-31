using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LadderTemplates.Core;

namespace LadderTemplates.App;

/// <summary>左の一覧のツリーに出すもの。分類かテンプレート。</summary>
public interface ITreeNode
{
    bool IsExpanded { get; set; }
}

/// <summary>分類。「搬送/コンベア」と書いたテンプレートは、「搬送」の中の「コンベア」に入る。</summary>
public partial class CategoryNode(string name, string path, bool expanded) : ObservableObject, ITreeNode
{
    public string Name { get; } = name;
    /// <summary>上の分類からつなげた書き方。</summary>
    public string Path { get; } = path;
    public ObservableCollection<ITreeNode> Children { get; } = [];
    /// <summary>中の分類も含めた、テンプレートの数。</summary>
    public int Count => Children.Sum(c => c is CategoryNode n ? n.Count : 1);
    [ObservableProperty] private bool _isExpanded = expanded;

    /// <summary>分類を先に、テンプレートを後に並べる。分類のないものは最後に置く。並べ替えていない所は、名前順にする。</summary>
    public static ObservableCollection<ITreeNode> Build(IEnumerable<TemplateItem> items, Func<string, bool> expanded, TemplateOrder order)
    {
        var root = new CategoryNode("", "", true);
        foreach (var item in items.OrderBy(i => i.Template.Name, StringComparer.CurrentCulture)
                     .ThenBy(i => i.Template.Uses.Count).ThenBy(i => i.Template.FullName, StringComparer.Ordinal))
        {
            var node = root;
            foreach (var part in LadderTemplate.CategoryPath(item.Template.Category))
            {
                var next = node.Children.OfType<CategoryNode>().FirstOrDefault(c => c.Name == part);
                if (next == null)
                {
                    var path = node.Path.Length > 0 ? node.Path + "/" + part : part;
                    node.Children.Add(next = new(part, path, expanded(path)));
                }
                node = next;
            }
            node.Children.Add(item);
        }
        Sort(root, order);
        return root.Children;
    }

    private static void Sort(CategoryNode node, TemplateOrder order)
    {
        var group = order.Find(node.Path);
        var sorted = TemplateOrder.Sort(node.Children.OfType<CategoryNode>().OrderBy(c => c.Name, StringComparer.CurrentCulture), c => c.Name, group?.Categories).Cast<ITreeNode>()
            .Concat(TemplateOrder.Sort(node.Children.OfType<TemplateItem>(), i => i.Template.Id, group?.Templates)).ToList();
        node.Children.Clear();
        foreach (var c in sorted) node.Children.Add(c);
        foreach (var c in sorted.OfType<CategoryNode>()) Sort(c, order);
    }

    /// <summary>中の分類も含めた、上から順のテンプレート。</summary>
    public static IEnumerable<TemplateItem> Templates(IEnumerable<ITreeNode> nodes) =>
        nodes.SelectMany(n => n is CategoryNode c ? Templates(c.Children) : [(TemplateItem)n]);

    public static IEnumerable<CategoryNode> All(IEnumerable<ITreeNode> nodes) =>
        nodes.OfType<CategoryNode>().SelectMany(n => All(n.Children).Prepend(n));
}
