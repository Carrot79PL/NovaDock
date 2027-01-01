using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;

namespace NovaDock;

/// <summary>Web links as dock items: added from the menu or dragged from a browser's address bar; the site's own icon is fetched.</summary>
public partial class DockWindow
{
    static readonly HttpClient web = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static bool IsUrl(string s) =>
        Uri.TryCreate(s?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");

    public void AddLink(string url, string label = null, int index = -1)
    {
        if (Cfg.Locked) return;
        url = url.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        if (!IsUrl(url)) { MessageBox.Show("To nie wygląda na adres strony:\n" + url, "NovaDock"); return; }
        var host = new Uri(url).Host;
        if (host.StartsWith("www.")) host = host[4..];
        var it = new DockItem { Label = string.IsNullOrWhiteSpace(label) ? host : label, Path = url };
        if (index < 0 || index > view.Slots.Count) index = view.Slots.Count;
        Cfg.Items.Insert(ItemAt(index), it);
        var slot = new Slot { Item = it, Image = IconLoader.Load(it) };
        view.Slots.Insert(index, slot);
        Changed();
        _ = FetchSiteIcon(slot);
    }

    /// <summary>Downloads the largest icon the site itself offers (apple-touch-icon, icon links, /favicon.ico).</summary>
    async Task FetchSiteIcon(Slot slot)
    {
        try
        {
            var page = new Uri(slot.Item.Path);
            var dir = Path.Combine(store.Dir, "icons");
            Directory.CreateDirectory(dir);
            var candidates = new List<Uri>();
            try
            {
                var html = await web.GetStringAsync(page);
                foreach (Match m in Regex.Matches(html, @"<link[^>]+>", RegexOptions.IgnoreCase))
                {
                    var tag = m.Value;
                    var rel = Regex.Match(tag, @"rel\s*=\s*[""']([^""']+)", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
                    if (!rel.Contains("icon")) continue;
                    var href = Regex.Match(tag, @"href\s*=\s*[""']([^""']+)", RegexOptions.IgnoreCase).Groups[1].Value;
                    if (string.IsNullOrEmpty(href) || !Uri.TryCreate(page, System.Net.WebUtility.HtmlDecode(href), out var u)) continue;
                    var size = Regex.Match(tag, @"sizes\s*=\s*[""'](\d+)", RegexOptions.IgnoreCase);
                    int score = rel.Contains("apple-touch") ? 180 : size.Success ? int.Parse(size.Groups[1].Value) : 32;
                    if (u.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) score = 1000;
                    candidates.Add(new Uri(u + "#" + score));
                }
            }
            catch { }
            var ordered = candidates.OrderByDescending(u => int.Parse(u.Fragment.TrimStart('#'))).Select(u => new Uri(u.GetLeftPart(UriPartial.Query))).ToList();
            ordered.Add(new Uri(page, "/apple-touch-icon.png"));
            ordered.Add(new Uri(page, "/favicon.ico"));
            foreach (var u in ordered)
            {
                try
                {
                    var bytes = await web.GetByteArrayAsync(u);
                    if (bytes.Length < 64) continue;
                    var ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
                    if (ext is not (".png" or ".ico" or ".svg" or ".webp" or ".jpg" or ".jpeg" or ".gif")) ext = bytes[0] == 0 && bytes[2] == 1 ? ".ico" : ".png";
                    var file = Path.Combine(dir, $"{page.Host}{ext}");
                    await File.WriteAllBytesAsync(file, bytes);
                    var img = IconLoader.LoadIconFile(file);
                    if (img == null) continue;
                    slot.Item.IconPath = file; slot.Image = img;
                    Changed();
                    return;
                }
                catch { }
            }
        }
        catch { }
    }
}
