using System.Net;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using SteamLuaManager.Models;

namespace SteamLuaManager.Services;

// 中文元数据源与上游 1.5.5.3 一致，只读取公开的游戏名称和 AppID。
internal static class SteamDbKeylolService
{
    private static readonly Regex NameSeparators = new(@"[\s\p{P}\p{S}]+", RegexOptions.Compiled);

    internal static async Task<List<HeiHeGame>> SearchByNameAsync(
        IHttpClientProvider http, string keyword, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Normalize(keyword))) return [];
        try
        {
            var url = $"https://steamdb.keylol.com/search/{Uri.EscapeDataString(keyword)}";
            var html = await http.SendWithProxyRetryAsync(
                "keylol-game-search", TimeSpan.FromSeconds(8),
                client => client.GetStringAsync(url, ct), HttpHeaderHelper.ConfigureApp, maxAttempts: 1);
            ct.ThrowIfCancellationRequested();
            return ParseResults(html, keyword);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Warn(L.Get("LogCat_Home"), ex.Message);
            return [];
        }
    }

    internal static List<HeiHeGame> ParseResults(string html, string keyword)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        var games = new List<HeiHeGame>();
        var seen = new HashSet<int>();
        foreach (var row in document.DocumentNode.Descendants("tr"))
        {
            var columns = row.Elements("td").Take(4).ToArray();
            if (columns.Length != 4 ||
                !int.TryParse(columns[1].InnerText.Trim(), out var id) || id <= 0 ||
                !columns[2].InnerText.Trim().Equals("app", StringComparison.OrdinalIgnoreCase))
                continue;

            var name = WebUtility.HtmlDecode(columns[3].SelectSingleNode(".//a")?.InnerText ?? "").Trim();
            if (name.Length > 0 && seen.Add(id))
                games.Add(new HeiHeGame(id, name, "", [], Type: "app"));
        }

        var normalized = Normalize(keyword);
        return games.OrderBy(game =>
        {
            var name = Normalize(game.Name);
            if (name.StartsWith(normalized, StringComparison.Ordinal)) return 0;
            return name.Contains(normalized, StringComparison.Ordinal) ? 1 : 2;
        }).Take(10).ToList();
    }

    private static string Normalize(string value) => NameSeparators.Replace(value, "").ToLowerInvariant();
}
