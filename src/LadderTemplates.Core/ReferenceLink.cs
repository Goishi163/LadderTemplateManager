namespace LadderTemplates.Core;

/// <summary>テンプレートの参考URL。ほかの人のテンプレートを読み込むこともあるので、開けるのは Web のページ (http、https) だけにする。</summary>
public static class ReferenceLink
{
    public static Uri? Parse(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length > 0 ? uri : null;

    /// <summary>1行に1つずつ書いた文字を分ける。空の行と、同じ URL の2つ目は除く。</summary>
    public static List<string> Split(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
}
