// 세계정세 30분 - 수집 서버
// Windows 기본 .NET Framework(C# 5)만으로 동작합니다. start.ps1이 이 파일을 메모리에서 컴파일해 실행합니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;

namespace Segye
{
    public class Item
    {
        public string id, src, org, group, lang, title, url, desc, img, region, place, spot, sname, adm, iso, video;
        public List<string> imgs;
        public long t, seen;
        public bool noTime, conflict, breaking;
        public double lat, lon;
        public int lvl;          // 위치의 정확도: 3 도시·시설, 2 주·도 또는 해역, 1 나라, 0 모름
        [ScriptIgnore] public List<Tag> tagT, tagD;
        [ScriptIgnore] public Dictionary<string, double> vec;
        [ScriptIgnore] public double norm;
        [ScriptIgnore] public int rank;
    }

    public class Tag
    {
        public string id, region, cc;
        public double w, lat, lon;
        public bool geo, conflict;
        public Place site;
        public List<string> m = new List<string>(), at = new List<string>();
        public List<string> ascii = new List<string>();
        public List<string> native = new List<string>();
    }

    public class Cluster
    {
        public List<Item> items = new List<Item>();
        public Dictionary<string, double> sum = new Dictionary<string, double>();
        public string region;
        public long last;
        public double score;
    }

    public class Program
    {
        static string root;
        static int port;
        static Dictionary<string, object> srcCfg, regCfg;
        static List<Tag> entities, concepts;
        static List<string> noise;
        static Dictionary<string, HashSet<string>> homes = new Dictionary<string, HashSet<string>>();
        static Dictionary<string, string> regionOf = new Dictionary<string, string>();
        static Dictionary<string, List<string>> regionM = new Dictionary<string, List<string>>();
        static long placesTime = 0;
        static readonly object gate = new object();
        static Dictionary<string, Item> store = new Dictionary<string, Item>();
        static List<object> history = new List<object>();
        static Dictionary<string, Dictionary<string, object>> health = new Dictionary<string, Dictionary<string, object>>();
        static Dictionary<string, object> extra = new Dictionary<string, object>();
        static List<object> videos = new List<object>(), lives = new List<object>();
        static volatile string stateJson = null;
        static volatile string frontJson = "null";
        static volatile bool running = false;
        static long lastRun = 0, nextRun = 0, startedAt = 0;
        static int cycleCount = 0;
        static HttpClient http;

        // ---------- 공용 도구 ----------
        static JavaScriptSerializer Js()
        {
            var j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; j.RecursionLimit = 200; return j;
        }
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static long Now() { return (long)(DateTime.UtcNow - Epoch).TotalMilliseconds; }
        static Dictionary<string, object> D(object o) { return o as Dictionary<string, object>; }
        static object G(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        static string S(Dictionary<string, object> d, string k) { var v = G(d, k); return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture); }
        static double N(object v) { try { return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return 0; } }
        static bool B(Dictionary<string, object> d, string k) { var v = G(d, k); return v is bool && (bool)v; }
        static IEnumerable<object> L(object o)
        {
            var e = o as IEnumerable; if (e == null || o is string) yield break;
            foreach (var x in e) yield return x;
        }
        static Dictionary<string, object> Obj(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }
        static void Log(string s) { Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + s); }
        static string Data(string f) { return Path.Combine(root, "data", f); }
        static void Save(string f, string text)
        {
            var p = Data(f); var tmp = p + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(p)) File.Delete(p);
            File.Move(tmp, p);
        }
        static string Cut(string s, int n) { if (s == null) return ""; s = s.Trim(); return s.Length <= n ? s : s.Substring(0, n).TrimEnd() + "…"; }
        static string Clean(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            var s = html;
            for (int i = 0; i < 2; i++)
            {
                s = Regex.Replace(s, @"<(script|style)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                s = Regex.Replace(s, @"<br\s*/?>|</p>|</div>|</li>", " \n", RegexOptions.IgnoreCase);
                s = Regex.Replace(s, @"<[a-zA-Z/!][^>]*>", "");
                s = WebUtility.HtmlDecode(s);
            }
            s = Regex.Replace(s, @"[ \t\u00a0\r]+", " ");
            return Regex.Replace(s, @"\s*\n\s*", "\n").Trim();
        }
        static string HttpOnly(string u)
        {
            if (string.IsNullOrEmpty(u)) return null;
            u = WebUtility.HtmlDecode(u.Trim());
            if (u.StartsWith("//")) u = "https:" + u;
            return u.StartsWith("https://") || u.StartsWith("http://") ? u : null;
        }
        static long ParseTime(string s, bool kst)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            s = s.Trim();
            s = Regex.Replace(s, @" ([+-]\d{2})(\d{2})$", " $1:$2");
            s = s.Replace(" EST", " -05:00").Replace(" EDT", " -04:00");
            bool zoned = Regex.IsMatch(s, @"(GMT|UTC|Z|[+-]\d{2}:\d{2})$");
            DateTimeOffset o;
            if (zoned && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out o))
                return (long)(o.UtcDateTime - Epoch).TotalMilliseconds;
            DateTime t;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
                return (long)(DateTime.SpecifyKind(t, DateTimeKind.Utc) - Epoch).TotalMilliseconds - (kst ? 9 * 3600000L : 0);
            return 0;
        }

        // ---------- 네트워크 ----------
        static async Task<byte[]> Fetch(string url, bool moved = false)
        {
            using (var cts = new CancellationTokenSource(25000))
            using (var r = await http.GetAsync(url, cts.Token).ConfigureAwait(false))
            {
                // .NET Framework는 307/308 이동을 스스로 따라가지 않아 한 번 직접 따라갑니다.
                if (((int)r.StatusCode == 308 || (int)r.StatusCode == 307) && r.Headers.Location != null && !moved)
                    return await Fetch(new Uri(new Uri(url), r.Headers.Location).ToString(), true).ConfigureAwait(false);
                if (!r.IsSuccessStatusCode) throw new Exception("HTTP " + (int)r.StatusCode);
                return await r.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }
        static async Task<string> FetchText(string url) { return Encoding.UTF8.GetString(await Fetch(url).ConfigureAwait(false)); }
        static async Task<Dictionary<string, object>> FetchJson(string url)
        {
            return D(Js().DeserializeObject(await FetchText(url).ConfigureAwait(false)));
        }

        // ---------- 피드 해석 ----------
        static XmlDocument LoadXml(byte[] raw)
        {
            var st = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = false };
            var doc = new XmlDocument { XmlResolver = null };
            try
            {
                using (var r = XmlReader.Create(new MemoryStream(raw), st)) doc.Load(r);
            }
            catch (XmlException)
            {
                var t = Encoding.UTF8.GetString(raw).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
                t = Regex.Replace(t, @"[\x00-\x08\x0B\x0C\x0E-\x1F]", "");
                t = Regex.Replace(t, @"&(?!#?\w{1,8};)", "&amp;");
                using (var r = XmlReader.Create(new StringReader(t), st)) doc.Load(r);
            }
            return doc;
        }
        static string Child(XmlNode n, params string[] names)
        {
            foreach (var name in names)
                foreach (XmlNode c in n.ChildNodes)
                    if (c.LocalName == name && c.Prefix != "media" && !string.IsNullOrWhiteSpace(c.InnerText)) return c.InnerText.Trim();
            return null;
        }
        static string Attr(XmlNode n, string a) { return n.Attributes != null && n.Attributes[a] != null ? n.Attributes[a].Value : null; }
        static string PickImage(XmlNode item, string html)
        {
            string best = null; double bw = -1;
            foreach (XmlNode n in item.SelectNodes(".//*"))
            {
                string u = null;
                if (n.LocalName == "thumbnail") u = Attr(n, "url");
                else if (n.LocalName == "content" && n.Prefix == "media")
                {
                    var ty = (Attr(n, "type") ?? "") + (Attr(n, "medium") ?? "");
                    if (ty.Contains("image") || Regex.IsMatch(Attr(n, "url") ?? "", @"\.(jpe?g|png|webp)", RegexOptions.IgnoreCase)) u = Attr(n, "url");
                }
                else if (n.LocalName == "enclosure" && (Attr(n, "type") ?? "").StartsWith("image")) u = Attr(n, "url");
                if (HttpOnly(u) == null) continue;
                double w = N(Attr(n, "width"));
                if (w > 1400) w = 1;
                if (w > bw) { bw = w; best = u; }
            }
            if (best == null && html != null)
            {
                var m = Regex.Match(WebUtility.HtmlDecode(html), "<img[^>]+src=[\"']?([^\"' >]+)", RegexOptions.IgnoreCase);
                if (m.Success) best = m.Groups[1].Value;
            }
            best = HttpOnly(best);
            if (best != null) best = best.Replace("/ace/standard/240/", "/ace/standard/976/").Replace("/ace/ws/240/", "/ace/ws/800/");
            return best;
        }
        static string FixTitle(string t)
        {
            t = Clean(t).Replace("\n", " ");
            return Regex.Replace(t, @"\s+", " ").Trim();
        }
        static List<Item> ParseRss(byte[] raw, Dictionary<string, object> s, long now)
        {
            var list = new List<Item>();
            bool gnews = S(s, "kind") == "gnews"; bool ko = S(s, "lang") == "ko"; bool truth = S(s, "id") == "truth";
            int max = G(s, "max") == null ? 100 : (int)N(G(s, "max"));
            var doc = LoadXml(raw);
            var nodes = doc.SelectNodes("//*[local-name()='item' or local-name()='entry']");
            Item lastText = null; var pending = new List<KeyValuePair<long, string>>();
            foreach (XmlNode n in nodes)
            {
                if (list.Count >= max && !truth) break;
                var it = new Item();
                it.title = FixTitle(Child(n, "title"));
                it.url = Child(n, "link");
                foreach (XmlNode c in n.ChildNodes)
                    if (c.LocalName == "link" && Attr(c, "href") != null && (Attr(c, "rel") == null || Attr(c, "rel") == "alternate")) { it.url = Attr(c, "href"); break; }
                it.url = HttpOnly(it.url);
                if (it.url == null || string.IsNullOrEmpty(it.title)) continue;
                var html = Child(n, "description", "summary", "encoded");
                it.t = ParseTime(Child(n, "pubDate", "published", "date", "updated"), ko);
                it.img = PickImage(n, gnews ? null : (html ?? Child(n, "encoded")));
                it.desc = gnews ? "" : Clean(html).Replace("Continue reading...", "").Trim();
                if (it.t == 0 && it.img != null)
                {
                    // 한겨레 RSS에는 시각이 없어, 사진 주소에 든 등록 시각(예: 53_17984466360033)을 씁니다.
                    var stamp = Regex.Match(it.img, @"_(1[6-9]\d{8})\d{4}_");
                    if (stamp.Success) { long at = long.Parse(stamp.Groups[1].Value) * 1000; if (at <= now && now - at < 3 * 86400000L) it.t = at; }
                }
                if (it.t == 0) { it.t = list.Count > 0 ? list[list.Count - 1].t : now; it.noTime = true; }
                if (gnews)
                {
                    var cut = it.title.LastIndexOf(" - "); var headline = cut > 0 ? it.title.Substring(0, cut) : it.title;
                    // 기사가 아닌 섹션 첫 화면(예: "Arizona - AP News - AP News")은 버립니다.
                    if (S(s, "id") != "pizza" && (headline.EndsWith("- AP News") || Regex.IsMatch(headline, @"\b(Scores|Stats|Standings|Schedule)\b") || headline.Split(' ').Length < 4)) continue;
                    if (S(s, "id") != "pizza" && cut > 10) it.title = it.title.Substring(0, cut);
                }
                if (S(s, "id") == "pizza" && !Regex.IsMatch(it.title, "pizza|피자", RegexOptions.IgnoreCase)) continue;
                if (truth)
                {
                    if (it.title.StartsWith("Image post") || it.title.StartsWith("Video post") || it.title.StartsWith("[No Title]"))
                    {
                        if (it.img != null) pending.Add(new KeyValuePair<long, string>(it.t, it.img));
                        continue;
                    }
                    it.desc = Regex.Replace(it.desc, @"\n?View (image|video)\s*$", "").Trim();
                    it.title = Cut(Regex.Replace(it.title, @"^A STATEMENT FROM THE PRESIDENT OF THE UNITED STATES\s*", ""), 170);
                }
                if (list.Count < max) list.Add(it);
            }
            // 사진만 있는 Truth Social 글은 바로 앞뒤 1시간 안의 본문 글에 붙입니다.
            foreach (var p in pending)
            {
                lastText = list.Where(x => Math.Abs(x.t - p.Key) < 3600000L).OrderBy(x => Math.Abs(x.t - p.Key)).FirstOrDefault();
                if (lastText == null) continue;
                if (lastText.imgs == null) lastText.imgs = new List<string>();
                if (lastText.imgs.Count < 8 && !lastText.imgs.Contains(p.Value)) lastText.imgs.Add(p.Value);
            }
            return list;
        }
        static List<Item> ParseTelegram(string html, long now)
        {
            var list = new List<Item>();
            foreach (var part in Regex.Split(html, "<div class=\"tgme_widget_message_wrap").Skip(1))
            {
                var post = Regex.Match(part, "data-post=\"([^\"]+)\"").Groups[1].Value;
                var text = Regex.Match(part, "<div class=\"tgme_widget_message_text[^>]*>(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
                var time = Regex.Matches(part, "<time[^>]*datetime=\"([^\"]+)\"");
                text = Clean(text);
                text = Regex.Replace(text, @"https?://\S+|\S+\.liveuamap\.com/\S*|Subscribe to @\w+.*|@\w+ Chat room.*|#(?=\w)", "", RegexOptions.IgnoreCase).Trim();
                if (post == "" || text.Length < 12 || time.Count == 0) continue;
                var it = new Item();
                it.url = "https://t.me/" + post;
                it.t = ParseTime(time[time.Count - 1].Groups[1].Value, false);
                if (it.t == 0) continue;
                var first = text.Split('\n').First(x => x.Trim().Length > 0);
                it.title = Cut(first.Length < 25 ? text.Replace("\n", " ") : first, 190);
                it.desc = text.Replace("\n", " ");
                var im = Regex.Match(part, @"tgme_widget_message_(?:photo_wrap|video_thumb)[^>]*background-image:url\('([^']+)'\)");
                if (im.Success) it.img = HttpOnly(im.Groups[1].Value);
                list.Add(it);
            }
            return list;
        }

        // ---------- 분류 ----------
        static Tag MakeTag(Dictionary<string, object> d)
        {
            var t = new Tag { id = S(d, "id"), region = S(d, "r"), w = N(G(d, "w")), conflict = N(G(d, "c")) > 0 };
            var g = L(G(d, "g")).ToList();
            if (g.Count == 2) { t.geo = true; t.lat = N(g[0]); t.lon = N(g[1]); }
            t.cc = S(d, "cc"); t.at = L(G(d, "at")).Select(x => ((string)x).ToLowerInvariant()).ToList(); t.m = L(G(d, "m")).Select(x => (string)x).ToList();
            var p = L(G(d, "p")).ToList();
            if (p.Count == 3) t.site = new Place { ko = (string)p[0], label = (string)p[1], lvl = (int)N(p[2]), iso = t.cc, lat = t.lat, lon = t.lon };
            foreach (var k in L(G(d, "k")))
            {
                var s = ((string)k).ToLowerInvariant();
                if (s.All(c => c < 128)) t.ascii.Add(" " + s + " "); else t.native.Add(s);
            }
            return t;
        }
        static bool IsHangul(char c) { return c >= 0xAC00 && c <= 0xD7A3; }
        static string NormAscii(string s)
        {
            var sb = new StringBuilder(" ");
            foreach (var ch in s.ToLowerInvariant().Replace('\u2019', '\''))
                sb.Append(char.IsLetterOrDigit(ch) || ch == '\'' || ch == '.' || ch == '-' ? ch : ' ');
            sb.Append(' ');
            var r = Regex.Replace(sb.ToString().Replace("'s ", " "), @"(?<!\b[a-z])\.(?= )", "");
            r = Regex.Replace(r, @"\bus(?= (military|strike|strikes|president|says|hits|hit|launches|launched|attack|forces|congress|court|senate|navy|officials|ambassador|judge|and|to|in|on|for|with|will|has|is)\b)", "u.s.");
            return Regex.Replace(r, @" +", " ");
        }
        static bool Hit(Tag t, string norm, string low, bool wordStart)
        {
            foreach (var k in t.ascii) if (norm.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            foreach (var k in t.native)
            {
                int i = -1;
                while ((i = low.IndexOf(k, i + 1, StringComparison.Ordinal)) >= 0)
                    if (!wordStart || i == 0 || !IsHangul(low[i - 1]) || !IsHangul(k[0])) return true;
            }
            return false;
        }
        static readonly HashSet<string> Stop = new HashSet<string>(("the and for with from that this has have had was were are will not its his her their they but after over into about amid says said say new more than who what when how why you your our out off can could would should may been being also just now news live updates update watch video first two three one all some any his him she them there here year years day days week people man woman "
            + "기자 특파원 연합뉴스 속보 종합 영상 단독 이번 오늘 내일 지난 올해 대한 위해 통해 관련 이후 가운데 것으로 있다 했다 한다 된다 밝혔다 말했다").Split(' '));
        static readonly string[] Josa = { "에서는", "으로는", "에서", "으로", "까지", "부터", "에게", "이라", "라고", "에는", "과의", "와의", "은", "는", "이", "가", "을", "를", "에", "의", "로", "도", "과", "와", "만" };
        static void Analyze(Item it, string home, bool useNative)
        {
            var title = it.title ?? ""; var desc = Cut(it.desc, 320);
            string tn = NormAscii(title), tl = title.ToLowerInvariant(), dn = NormAscii(desc), dl = desc.ToLowerInvariant();
            var vec = new Dictionary<string, double>(); var score = new Dictionary<string, double>();
            it.tagT = new List<Tag>(); it.tagD = new List<Tag>();
            foreach (var e in entities)
            {
                bool a = Hit(e, tn, tl, true), b = !a && Hit(e, dn, dl, true);
                if (!a && !b) continue;
                double cur; score.TryGetValue(e.region, out cur);
                score[e.region] = cur + (a ? e.w * 2 : e.w * 0.7);
                vec["e:" + e.id] = a ? 1.5 : 0.35;
                if (a) it.tagT.Add(e); else it.tagD.Add(e);
            }
            double own = score.Count == 0 ? 0 : score.Values.Max();
            if (!string.IsNullOrEmpty(home)) { double cur; score.TryGetValue(home, out cur); score[home] = cur + 3; }
            it.region = score.Count == 0 ? "etc" : score.OrderByDescending(x => x.Value).First().Key;
            it.conflict = false;
            foreach (var c in concepts)
            {
                bool a = Hit(c, tn, tl, false), b = !a && Hit(c, dn, dl, false);
                if (a) { vec["c:" + c.id] = 1.2; if (c.conflict) it.conflict = true; }
                else if (b) vec["c:" + c.id] = 0.3;
            }
            foreach (Match m in Regex.Matches(tl, @"[\p{L}\p{N}]+"))
            {
                var w = m.Value;
                if (Regex.IsMatch(w, @"^\d+$")) { if (w.Length >= 2 && w.Length <= 5) vec["n:" + w] = 0.7; continue; }
                var num = Regex.Match(w, @"^(\d{2,5})\D"); if (num.Success) vec["n:" + num.Groups[1].Value] = 0.7;
                if (IsHangul(w[0]))
                {
                    foreach (var j in Josa) if (w.Length - j.Length >= 2 && w.EndsWith(j)) { w = w.Substring(0, w.Length - j.Length); break; }
                    if (w.Length < 2) continue;
                }
                else if (w.Length < 4) continue;
                if (Stop.Contains(w) || vec.ContainsKey(w)) continue;
                vec[w] = 0.8;
            }
            it.vec = vec;
            SetPlace(it, null);
            it.breaking = Regex.IsMatch(title, @"\[속보\]|\[\d보\]|^(BREAKING|JUST IN|FLASH|URGENT)\b");
            it.norm = own;
        }
        // ---------- 사건 위치 ----------
        static bool Aside(Item x) { return x.group == "pizza" || x.group == "market"; }
        static readonly HashSet<string> CityState = new HashSet<string> { "SG", "HK", "MO", "MC", "VA" };
        static void SetPlace(Item it, Place p)
        {
            it.lat = p == null ? 0 : p.lat; it.lon = p == null ? 0 : p.lon; it.lvl = p == null ? 0 : p.lvl == 1 && CityState.Contains(p.iso) ? 3 : p.lvl; it.adm = p == null ? null : p.adm; it.iso = p == null ? null : p.iso;
            it.spot = p == null ? null : p.label; it.sname = p == null ? null : p.ko; it.place = p == null ? null : p.label;
        }
        static readonly HashSet<string> War = new HashSet<string> { "cuba", "ukraine", "iran", "levant", "korea" };
        static void PlaceItems(List<Item> items)
        {
            var common = Gazetteer.CommonWords(items.Where(x => x.lang != "ko").Select(x => x.title + " " + x.desc));
            foreach (var it in items)
            {
                if (Aside(it)) continue;
                var tagged = new HashSet<string>(it.tagT.Concat(it.tagD).Where(t => t.cc != null && t.id != "trump" && t.id != "rubio").Select(t => t.cc));
                // "at"이 있으면 그 낱말이 실제로 나올 때만 시설 위치로 봅니다(정당 이름만으로 국회에 찍히지 않게).
                string tl = (it.title ?? "").ToLowerInvariant(), dl = Cut(it.desc, 320).ToLowerInvariant();
                Func<Tag, string, bool> here = (t, x) => t.site != null && (t.at.Count == 0 || t.at.Any(k => x.Contains(k)));
                var sites = it.tagT.Where(t => here(t, tl)).Select(t => new Mention { p = t.site, w = 1, loc = true }).Concat(it.tagD.Where(t => here(t, dl)).Select(t => new Mention { p = t.site, w = .5, loc = true })).ToList();
                HashSet<string> home; homes.TryGetValue(it.region, out home);
                var p = Gazetteer.Locate(it.title, it.desc, common, tagged, sites, home, War.Contains(it.region));
                if (p == null && it.region != "etc" && it.tagT.Concat(it.tagD).Any(t => t.cc != null && t.region == it.region)) p = Gazetteer.Nation(it.tagT.Concat(it.tagD).First(t => t.cc != null && t.region == it.region).cc);
                SetPlace(it, p);
                string r;
                // 제목에 적힌 도시·주가 다른 지역에 있으면 지역 묶음도 그쪽으로 옮깁니다.
                if (p != null && p.lvl >= 2 && p.iso != null && it.region != "etc" && !War.Contains(it.region) && home != null && !home.Contains(p.iso) && it.tagT.Count == 0 && regionOf.TryGetValue(p.iso, out r)) it.region = r;
                if (it.region == "etc" && p != null && p.iso != null && it.vec.Keys.Any(k => k.StartsWith("c:")) && regionOf.TryGetValue(p.iso, out r)) it.region = r;
            }
        }
        // 한 사건으로 묶인 보도의 위치가 한 곳으로 모이면, 지명을 적지 않은 나머지 보도도 그곳에 함께 셉니다.
        static void Settle(Cluster c)
        {
            var exact = c.items.Where(x => x.lvl >= 2).GroupBy(x => x.place).OrderByDescending(g => g.Select(x => x.org).Distinct().Count()).ThenByDescending(g => g.Count()).ToList();
            if (exact.Count == 0) return;
            var top = exact[0].ToList(); int all = exact.Sum(g => g.Count());
            if (top.Select(x => x.org).Distinct().Count() < 2 || top.Count * 2 < all || top.Count * 20 < c.items.Count) return;
            foreach (var x in c.items.Where(x => x.lvl < 2 && (x.iso == null || x.iso == top[0].iso)))
            {
                x.lat = top[0].lat; x.lon = top[0].lon; x.lvl = top[0].lvl; x.adm = top[0].adm; x.iso = top[0].iso; x.spot = top[0].spot; x.sname = top[0].sname; x.place = top[0].place;
            }
        }
        static readonly HashSet<string> Serious = new HashSet<string>("strike missile drone explosion killed nuclear blockade protest evacuate quake flood fire crash collapse arrest".Split(' '));
        static List<object> Spots(List<Item> items, List<Cluster> clusters, long now)
        {
            var size = new Dictionary<string, int>(); var first = new Dictionary<string, string>();
            foreach (var c in clusters) foreach (var x in c.items) { size[x.id] = c.items.Count; first[x.id] = c.items[0].id; }
            var use = items.Where(x => x.place != null && !Aside(x) && now - x.t < 48 * 3600000L && (x.region != "etc" || x.vec.Keys.Any(k => k.StartsWith("c:") && Serious.Contains(k.Substring(2)))));
            return use.GroupBy(x => x.place).Select(g =>
            {
                var a = g.First(); int s;
                // 같은 사건에서는 대표 하나만 골라 서로 다른 사건이 보이게 합니다.
                var ev = g.GroupBy(x => first.ContainsKey(x.id) ? first[x.id] : x.id)
                    .Select(e => new { n = e.Count(), best = e.OrderByDescending(x => (x.lang == "ko" ? 3 : 0) + (Press(x) ? 2 : 0) + (x.img != null ? 1 : 0) + x.rank * .1 - (now - x.t) / 36e5 * .05).First() })
                    .OrderByDescending(e => e.n * 2 + (size.TryGetValue(e.best.id, out s) ? Math.Min(s, 20) * .2 : 0) - (now - e.best.t) / 36e5 * .1).ToList();
                return (object)Obj("label", a.spot, "name", a.sname, "lvl", a.lvl, "iso", a.iso, "lat", a.lat, "lon", a.lon, "n", g.Count(), "hot", g.Count(x => x.conflict), "events", ev.Count,
                    "t", g.Max(x => x.t), "fresh", g.Count(x => x.seen >= now), "items", ev.Take(6).Select(e => new object[] { e.best.id, e.n })
                        // 한 사건뿐인 곳은 다른 매체의 최신 보도로 채웁니다.
                        .Concat(ev.Count >= 6 ? new object[0][] : g.Where(x => !ev.Any(e => e.best == x)).OrderByDescending(x => (x.lang == "ko" ? 4 : 0) - (now - x.t) / 36e5).GroupBy(x => x.org).Select(o => new object[] { o.First().id, 1 }).Take(6 - ev.Count)).ToList());
            }).OrderByDescending(x => N(D(x)["n"])).ToList();
        }
        static bool IsNoise(Item it)
        {
            var x = " " + (it.title ?? "") + " "; var n = NormAscii(x); var low = x.ToLowerInvariant();
            foreach (var k in noise)
            {
                var kk = k.ToLowerInvariant();
                if (kk.All(c => c < 128) ? n.IndexOf(" " + kk + " ", StringComparison.Ordinal) >= 0 : low.IndexOf(kk, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        // ---------- 묶기 ----------
        static double Cos(Dictionary<string, double> a, double an, Dictionary<string, double> b, double bn)
        {
            if (an == 0 || bn == 0) return 0; double s = 0; double v;
            foreach (var p in a) if (b.TryGetValue(p.Key, out v)) s += p.Value * v;
            return s / (an * bn);
        }
        static double Len(Dictionary<string, double> a) { double s = 0; foreach (var v in a.Values) s += v * v; return Math.Sqrt(s); }
        static List<Cluster> MakeClusters(List<Item> items, long now)
        {
            var use = items.Where(x => !Aside(x) && x.region != "etc" && now - x.t < 48 * 3600000L).OrderBy(x => x.t).ToList();
            var df = new Dictionary<string, int>();
            foreach (var it in use) foreach (var k in it.vec.Keys) { int c; df.TryGetValue(k, out c); df[k] = c + 1; }
            double total = Math.Max(use.Count, 1);
            foreach (var it in use)
            {
                var v = new Dictionary<string, double>();
                foreach (var p in it.vec) v[p.Key] = p.Value * Math.Log(1 + total / df[p.Key]);
                it.vec = v; it.norm = Len(v);
            }
            var cl = new List<Cluster>();
            foreach (var it in use)
            {
                Cluster best = null; double bs = 0;
                foreach (var c in cl)
                {
                    if (c.region != it.region || it.t - c.last > 26 * 3600000L) continue;
                    var s = Cos(it.vec, it.norm, c.sum, c.score);
                    if (s > bs) { bs = s; best = c; }
                }
                if (best == null || bs < 0.36) { best = new Cluster { region = it.region }; cl.Add(best); }
                best.items.Add(it); best.last = it.t;
                foreach (var p in it.vec) { double v; best.sum.TryGetValue(p.Key, out v); best.sum[p.Key] = v + p.Value; }
                best.score = Len(best.sum);
            }
            return Merge(cl);
        }
        // 한글·영문 기사는 낱말이 겹치지 않으므로, 공통 표지(지명·인물·사건 유형·숫자)만으로 한 번 더 묶습니다.
        static Dictionary<string, double> Canon(Cluster c)
        {
            var d = new Dictionary<string, double>(); double n = c.items.Count;
            foreach (var p in c.sum)
                if (p.Key.StartsWith("e:") || p.Key.StartsWith("c:"))
                {
                    double share = c.items.Count(x => x.vec.ContainsKey(p.Key)) / n;
                    if (share >= 0.3) d[p.Key] = share * (p.Key.StartsWith("c:") ? 1.3 : 1.0);
                }
            return d;
        }
        static List<Cluster> Merge(List<Cluster> cl)
        {
            foreach (var g in cl.GroupBy(c => c.region).ToList())
            {
                double need = g.Key == "domestic" || g.Key == "us" || g.Key == "etc" ? 0.86 : 0.66;
                var list = g.OrderByDescending(c => c.items.Count).ToList();
                bool again = true; int guard = 0;
                while (again && guard++ < 400)
                {
                    again = false;
                    var canon = list.Select(Canon).ToList(); var lens = canon.Select(Len).ToList();
                    for (int i = 0; i < list.Count && !again; i++)
                        for (int k = i + 1; k < list.Count && !again; k++)
                        {
                            var a = canon[i]; var b = canon[k];
                            int ce = b.Keys.Count(x => x.StartsWith("e:") && a.ContainsKey(x)), cc = b.Keys.Count(x => x.StartsWith("c:") && a.ContainsKey(x));
                            if (ce < 1 || cc < 1 || ce + cc < 3) continue;
                            if (Math.Abs(list[i].last - list[k].last) > 20 * 3600000L) continue;
                            if (Cos(a, lens[i], b, lens[k]) < need) continue;
                            list[i].items.AddRange(list[k].items); list[i].items.Sort((x, y) => x.t.CompareTo(y.t));
                            foreach (var p in list[k].sum) { double v; list[i].sum.TryGetValue(p.Key, out v); list[i].sum[p.Key] = v + p.Value; }
                            list[i].last = Math.Max(list[i].last, list[k].last); cl.Remove(list[k]); list.RemoveAt(k); again = true;
                        }
                }
            }
            return cl;
        }
        static string TidyTitle(string t) { return Regex.Replace(t, @"^\s*(\[(속보|\d보|영상|단독|종합|포착|자막뉴스|현장영상|World Now)\]\s*)+|\((종합\d*보?|\d보|종합)\)\s*$|<\s*[A-Z]+\s*>\s*$", "").Trim(); }
        static string Lead(string d)
        {
            d = (d ?? "").Replace("\n", " ");
            d = Regex.Replace(d, @"^\s*\([^)]{2,40}=[^)]{2,20}\)\s*([^=]{2,30}=\s*)?", "");
            // 경향신문 RSS는 사진 설명이 본문 앞에 띄어쓰기 없이 붙어 옵니다.
            d = Regex.Replace(d, @"^.{4,240}?(연합뉴스|갈무리|게티이미지코리아|게티이미지)(?!(는|가|에|와|의|를|도|에서|에게)\s)(?=[가-힣A-Z0-9“""‘'])", "");
            d = Regex.Replace(d, @"^\s*\[[^\]]{2,30}\]\s*", "");
            var m = Regex.Match(d, @"^.{40,190}?(다\.|요\.|[.!?])(?=\s|$|[가-힣""“])");
            return Cut(m.Success ? m.Value : d, 190);
        }
        static bool Press(Item x) { return x.group == "kr" || x.group == "world" || x.group == "depth"; }
        static Dictionary<string, object> Describe(Cluster c, long now, long prev)
        {
            var orgs = c.items.Where(Press).GroupBy(x => x.org).ToList();
            var oth = c.items.Where(x => !Press(x)).Select(x => x.org).Distinct().ToList();
            double n = Len(c.sum);
            Func<Item, double> fit = x => Cos(x.vec, x.norm, c.sum, n);
            double score = 0;
            foreach (var g in c.items.GroupBy(x => x.org))
            {
                var age = (now - g.Max(x => x.t)) / 3600000.0;
                score += (Press(g.First()) ? 1.0 : 0.45) * (0.5 + g.Max(x => x.rank) / 20.0) * Math.Exp(-age / 9.0) * (1 + 0.12 * Math.Log(g.Count()));
            }
            if (c.items.Count(x => x.conflict) * 2 >= c.items.Count) score *= 1.3;
            if (c.region == "domestic") score *= 0.75;
            var titled = c.items.OrderByDescending(x => fit(x) * 4 + (x.lang == "ko" ? 3 : 0) + (Press(x) ? 1 : 0) + x.rank * 0.08 - (now - x.t) / 3600000.0 * 0.05 - (x.title.Contains("[영상]") ? 2 : 0) - (x.breaking ? 0.6 : 0)).First();
            var geo = c.items.Where(x => x.place != null).GroupBy(x => x.place).OrderByDescending(g => g.Count() * (g.First().lvl >= 2 ? 3 : 1)).Select(g => g.First()).FirstOrDefault();
            // 보도가 한 시간 안에 몰리기 시작한 때를 사건이 알려진 시각으로 봅니다.
            var ts = c.items.Where(x => !x.noTime).Select(x => x.t).OrderBy(x => x).ToList(); int need = Math.Max(4, (int)Math.Ceiling(ts.Count * .25));
            long burst = ts.Where((x, i) => i + need - 1 < ts.Count && ts[i + need - 1] - x <= 3600000L).FirstOrDefault();
            var mk = concepts.Where(k => k.m.Count > 0 && c.items.Count(x => x.vec.ContainsKey("c:" + k.id)) * 3 >= c.items.Count).SelectMany(k => k.m.Take(2)).ToList();
            List<string> rm; if (regionM.TryGetValue(c.region, out rm)) mk.AddRange(rm);
            var sum = new List<object>(); var usedOrg = new HashSet<string>(); var usedVec = new List<HashSet<string>>();
            foreach (var x in c.items.Where(x => !string.IsNullOrEmpty(x.desc) && x.desc.Length > 40 && Press(x)).OrderByDescending(x => (x.lang == "ko" ? 2 : 0) + fit(x) + x.rank * 0.03 - (now - x.t) / 3600000.0 * 0.03))
            {
                if (sum.Count >= 3 || usedOrg.Contains(x.org)) continue;
                var text = Lead(x.desc);
                var set = new HashSet<string>(Regex.Matches(text, @"[\p{L}\p{N}]{2,}").Cast<Match>().Select(m => m.Value.Length > 2 ? m.Value.Substring(0, 2) : m.Value));
                if (usedVec.Any(u => u.Intersect(set).Count() > 0.55 * Math.Min(u.Count, set.Count))) continue;
                usedOrg.Add(x.org); usedVec.Add(set);
                sum.Add(Obj("text", text, "org", x.org, "url", x.url, "lang", x.lang));
            }
            var imgItem = c.items.Where(x => x.img != null && Press(x)).OrderByDescending(x => fit(x) + (x.lang == "ko" ? 0.1 : 0) - (Regex.IsMatch(x.img, "PCM|PGH|GYH|logo", RegexOptions.IgnoreCase) ? 1 : 0)).FirstOrDefault()
                ?? c.items.Where(x => x.img != null).OrderByDescending(fit).FirstOrDefault();
            var truth = c.items.FirstOrDefault(x => x.imgs != null && x.imgs.Count > 0);
            var items = c.items.OrderByDescending(x => x.t).ToList();
            return Obj("id", c.items[0].id, "title", TidyTitle(titled.title), "lang", titled.lang, "url", titled.url, "region", c.region,
                "spot", geo == null ? null : geo.spot, "lvl", geo == null ? 0 : geo.lvl, "lat", geo == null ? 0 : geo.lat, "lon", geo == null ? 0 : geo.lon, "burst", burst, "mk", mk.Distinct().Take(4).ToList(),
                "n", c.items.Count, "press", orgs.Select(g => g.Key).ToList(), "other", oth,
                "t0", c.items.Min(x => x.t), "t1", c.items.Max(x => x.t), "fresh", prev > 0 ? c.items.Count(x => x.seen > prev) : 0,
                "img", imgItem == null ? null : imgItem.img, "imgOrg", imgItem == null ? null : imgItem.org,
                "gallery", truth == null ? null : truth.imgs, "sum", sum, "conflict", c.items.Count(x => x.conflict) * 2 >= c.items.Count,
                "score", Math.Round(score, 3), "items", items.Take(40).Select(x => x.id).ToList());
        }

        // ---------- 부가 데이터 ----------
        static readonly Dictionary<string, string> AirCat = BuildAir();
        static Dictionary<string, string> BuildAir()
        {
            var d = new Dictionary<string, string>();
            Action<string, string> add = (cat, codes) => { foreach (var c in codes.Split(' ')) d[c] = cat; };
            add("tanker", "K35R K35E K35T B762 A332 DC10 KC10 K46A KC46 IL78 A310");
            add("recon", "R135 E3TF E3CF E3 E7 P8 P3 P1 Q4 U2 E2 Q9 GLEX E8 E390 SW4 DH8A DH8B DH8C E145 S37 SB20 B350");
            add("command", "E4 B742 E6 E6B E4B");
            add("lift", "C17 C5 C5M C130 C30J A400 C295 CN35 C27J AN32 AN12 AN26 A124 IL76 K C160 C2 B748 B744 A319 B737 B738 B739 B752 A321 C40");
            add("combat", "F15 F16 F18 F18S F18H F22 F35 F35A EUFI RFAL A10 B52 B1 B1B B2 TOR M346 M339 T38 HAWK MG29 SU27 F5 FA50 T50 A29 AV8B");
            add("heli", "H60 H47 H64 H53 H53S EH10 A139 A169 A119 A109 AS55 AS50 AS32 AS65 B407 EC35 EC45 EC25 EC75 W3 NH90 V22 LYNX WILD UH1 B06 S61 S92 H1 GAZL TIGR MI8 MI17 A149 B412 R66 H2 B212 B429");
            return d;
        }
        static async Task GetAircraft()
        {
            var j = await FetchJson("https://api.adsb.lol/v2/mil").ConfigureAwait(false);
            var list = new List<object>(); var cats = new Dictionary<string, int>(); var areas = new Dictionary<string, int>();
            foreach (var o in L(G(j, "ac")))
            {
                var a = D(o); if (G(a, "lat") == null || G(a, "lon") == null) continue;
                if (G(a, "alt_baro") == null || G(a, "alt_baro") is string) continue; // 지상 기체 제외
                if (N(G(a, "seen_pos")) > 600) continue;
                var type = S(a, "t") ?? ""; if (type == "TWR") continue;
                string cat; if (!AirCat.TryGetValue(type, out cat)) cat = "other";
                double la = N(G(a, "lat")), lo = N(G(a, "lon"));
                int c; cats.TryGetValue(cat, out c); cats[cat] = c + 1;
                string area = la > 14 && la < 32 && lo > -92 && lo < -68 ? "carib" : la > 43 && la < 66 && lo > 13 && lo < 45 ? "eeur" : la > 10 && la <= 43 && lo > 28 && lo < 64 ? "mideast" : la > 18 && la < 47 && lo > 115 && lo < 150 ? "eastasia" : "rest";
                areas.TryGetValue(area, out c); areas[area] = c + 1;
                list.Add(Obj("f", (S(a, "flight") ?? "").Trim(), "r", S(a, "r"), "hex", S(a, "hex"), "type", type, "cat", cat, "lat", Math.Round(la, 3), "lon", Math.Round(lo, 3), "alt", N(G(a, "alt_baro")), "gs", N(G(a, "gs")), "trk", N(G(a, "track")), "near", Gazetteer.Near(la, lo)));
            }
            if (list.Count == 0) throw new Exception("항공기 자료 없음");
            lock (gate) extra["air"] = Obj("t", Now(), "total", list.Count, "cats", cats, "areas", areas, "list", list);
        }
        static async Task GetMarkets()
        {
            var sem = new SemaphoreSlim(8); Dictionary<string, object> before;
            lock (gate) before = L(G(extra, "markets")).Where(o => S(D(o), "kind") != null).ToDictionary(o => S(D(o), "symbol"), o => o);
            int failed = 0;
            var tasks = L(G(srcCfg, "markets")).Select(async o =>
            {
                var m = D(o); var sym = S(m, "symbol"); await sem.WaitAsync().ConfigureAwait(false);
                try
                {
                    var j = await FetchJson("https://query1.finance.yahoo.com/v8/finance/chart/" + Uri.EscapeDataString(sym) + "?range=1mo&interval=1d").ConfigureAwait(false);
                    var r = D(L(G(D(G(j, "chart")), "result")).First()); var meta = D(G(r, "meta"));
                    var ts = L(G(r, "timestamp")).Select(N).ToList();
                    var cl = L(G(D(L(G(D(G(r, "indicators")), "quote")).First()), "close")).ToList();
                    var pts = new List<object>();
                    for (int i = 0; i < Math.Min(ts.Count, cl.Count); i++) if (cl[i] != null) pts.Add(new object[] { (long)(ts[i] * 1000), Math.Round(N(cl[i]), 4) });
                    double price = N(G(meta, "regularMarketPrice"));
                    double prev = G(meta, "previousClose") != null ? N(G(meta, "previousClose")) : 0;
                    long mt = (long)(N(G(meta, "regularMarketTime")) * 1000);
                    if (prev == 0 && pts.Count > 1)
                    {   // 당일 봉이 이미 들어 있으면 그 전 봉이 전일 종가입니다.
                        var lastT = (long)((object[])pts[pts.Count - 1])[0];
                        bool same = Epoch.AddMilliseconds(lastT + N(G(meta, "gmtoffset")) * 1000).Date == Epoch.AddMilliseconds(mt + N(G(meta, "gmtoffset")) * 1000).Date;
                        prev = N(((object[])pts[pts.Count - (same ? 2 : 1)])[1]);
                    }
                    if (G(meta, "regularMarketChangePercent") != null)
                    {   // 일봉의 전일 값은 정산가와 다를 수 있어, 같은 제공처의 등락률로 전일 종가를 맞춥니다.
                        prev = price / (1 + N(G(meta, "regularMarketChangePercent")) / 100);
                        if (pts.Count > 1) ((object[])pts[pts.Count - 2])[1] = Math.Round(prev, 4);
                    }
                    // 정규장 시간이고 최근 40분 안에 체결이 있으면 장중으로 봅니다(휴장일에는 체결 시각이 멈춥니다).
                    var reg = D(G(D(G(meta, "currentTradingPeriod")), "regular")); long now = Now();
                    bool live = reg != null && now >= N(G(reg, "start")) * 1000 && now < N(G(reg, "end")) * 1000 && now - mt < 40 * 60000L;
                    var fine = new List<object>();
                    if (B(m, "intra"))
                    {
                        try
                        {
                            var j2 = await FetchJson("https://query1.finance.yahoo.com/v8/finance/chart/" + Uri.EscapeDataString(sym) + "?range=5d&interval=15m").ConfigureAwait(false);
                            var r2 = D(L(G(D(G(j2, "chart")), "result")).First()); var t2 = L(G(r2, "timestamp")).Select(N).ToList();
                            var c2 = L(G(D(L(G(D(G(r2, "indicators")), "quote")).First()), "close")).ToList();
                            for (int i = 0; i < Math.Min(t2.Count, c2.Count); i++) if (c2[i] != null) fine.Add(new object[] { (long)(t2[i] * 1000), Math.Round(N(c2[i]), 4) });
                        }
                        catch { }
                    }
                    return Obj("symbol", sym, "kind", S(m, "kind"), "set", S(m, "set"), "name", S(m, "name"), "unit", S(m, "unit"), "digits", G(m, "digits"), "price", price, "prev", prev, "t", mt, "live", live, "zone", S(meta, "exchangeTimezoneName"), "pts", pts, "fine", fine);
                }
                catch { object old; Interlocked.Increment(ref failed); return before.TryGetValue(sym, out old) ? D(old) : null; }
                finally { sem.Release(); }
            }).ToArray();
            var res = (await Task.WhenAll(tasks).ConfigureAwait(false)).Where(x => x != null).Cast<object>().ToList();
            if (res.Count == 0) throw new Exception("시세 응답 없음");
            lock (gate) extra["markets"] = res;
            if (failed * 3 > tasks.Length) throw new Exception(tasks.Length + "개 가운데 " + failed + "개 응답 없음");
        }
        static async Task GetQuakes()
        {
            var j = await FetchJson("https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/4.5_day.geojson").ConfigureAwait(false);
            var list = new List<object>();
            foreach (var o in L(G(j, "features")))
            {
                var f = D(o); var p = D(G(f, "properties")); var c = L(G(D(G(f, "geometry")), "coordinates")).Select(N).ToList();
                list.Add(Obj("mag", N(G(p, "mag")), "place", S(p, "place"), "t", (long)N(G(p, "time")), "url", HttpOnly(S(p, "url")), "lon", c[0], "lat", c[1], "depth", c[2], "near", Gazetteer.Near(c[1], c[0])));
            }
            lock (gate) extra["quakes"] = list;
        }
        static async Task GetLosses()
        {
            var last = D(G(await FetchJson("https://russianwarship.rip/api/v2/statistics/latest").ConfigureAwait(false), "data"));
            int day = (int)N(G(last, "day"));
            var recs = L(G(D(G(await FetchJson("https://russianwarship.rip/api/v2/statistics?offset=" + Math.Max(0, day - 2 - 29) + "&limit=30").ConfigureAwait(false), "data")), "records"));
            var daily = recs.Select(o => { var r = D(o); return (object)new object[] { S(r, "date"), N(G(D(G(r, "increase")), "personnel_units")) }; }).ToList();
            lock (gate) extra["losses"] = Obj("date", S(last, "date"), "day", day, "stats", G(last, "stats"), "increase", G(last, "increase"), "daily", daily);
        }
        static double RingArea(List<object> ring)
        {
            double s = 0; const double R = 6371.0088; int n = ring.Count;
            for (int i = 0; i < n; i++)
            {
                var a = L(ring[i]).Select(N).ToList(); var b = L(ring[(i + 1) % n]).Select(N).ToList();
                s += (b[0] - a[0]) * Math.PI / 180 * (2 + Math.Sin(a[1] * Math.PI / 180) + Math.Sin(b[1] * Math.PI / 180));
            }
            return Math.Abs(s * R * R / 2);
        }
        static double GeoArea(Dictionary<string, object> geo)
        {
            double t = 0;
            foreach (var f in L(G(geo, "features")))
            {
                var g = D(G(D(f), "geometry")); var c = G(g, "coordinates");
                var polys = S(g, "type") == "Polygon" ? new List<object> { c } : L(c).ToList();
                foreach (var p in polys) { int k = 0; foreach (var r in L(p)) { var a = RingArea(L(r).ToList()); t += k++ == 0 ? a : -a; } }
            }
            return t;
        }
        static async Task GetFront()
        {
            const string b = "https://raw.githubusercontent.com/cyterat/deepstate-map-data/main/data/deepstatemap_data_";
            var series = new Dictionary<string, object>();
            if (File.Exists(Data("front_series.json"))) series = D(Js().DeserializeObject(File.ReadAllText(Data("front_series.json"), Encoding.UTF8))) ?? series;
            string got = null;
            for (int back = 0; back < 6 && got == null; back++)
            {
                var d = DateTime.UtcNow.AddDays(-back).ToString("yyyyMMdd");
                if (series.ContainsKey(d) && File.Exists(Data("front.json"))) { got = d; break; }
                try
                {
                    var txt = await FetchText(b + d + ".geojson").ConfigureAwait(false);
                    series[d] = Math.Round(GeoArea(D(Js().DeserializeObject(txt)))); got = d;
                    txt = Regex.Replace(txt, @"(\d+\.\d{3})\d+", "$1");
                    Save("front.json", Regex.Replace(txt, @"\s+", " "));
                }
                catch { }
            }
            if (got == null) throw new Exception("전선 자료 없음");
            var end = DateTime.ParseExact(got, "yyyyMMdd", CultureInfo.InvariantCulture);
            for (int w = 1; w <= 25; w++)
            {
                var d = end.AddDays(-7 * w).ToString("yyyyMMdd");
                // 주간 점은 날짜가 매일 밀리므로 가까운 날짜 자료가 있으면 다시 받지 않습니다.
                if (Enumerable.Range(-3, 7).Any(k => series.ContainsKey(end.AddDays(-7 * w + k).ToString("yyyyMMdd")))) continue;
                try { series[d] = Math.Round(GeoArea(D(Js().DeserializeObject(await FetchText(b + d + ".geojson").ConfigureAwait(false))))); } catch { }
            }
            Save("front_series.json", Js().Serialize(series));
            frontJson = File.ReadAllText(Data("front.json"), Encoding.UTF8);
            var pts = series.OrderBy(x => x.Key).Where(x => string.CompareOrdinal(x.Key, end.AddDays(-178).ToString("yyyyMMdd")) >= 0).Select(x => (object)new object[] { x.Key, N(x.Value) }).ToList();
            lock (gate) extra["front"] = Obj("date", got, "area", N(series[got]), "series", pts);
        }
        static async Task GetPizza()
        {
            string st;
            try { await Fetch("https://www.pizzint.watch/").ConfigureAwait(false); st = "up"; } catch (Exception e) { st = e.Message.StartsWith("HTTP") ? e.Message : "연결 실패"; }
            lock (gate) extra["pizzint"] = Obj("status", st, "t", Now());
        }

        // ---------- 한 주기 ----------
        static void SetHealth(string id, string name, string group, string note, bool ok, int count, long newest, string err)
        {
            lock (gate)
            {
                Dictionary<string, object> old; health.TryGetValue(id, out old);
                health[id] = Obj("id", id, "name", name, "group", group, "note", note, "ok", ok, "count", count, "newest", newest, "err", err,
                    "lastOk", ok ? Now() : (old == null ? 0L : (long)N(G(old, "lastOk"))));
            }
        }
        static async Task Side(string id, string name, Func<Task> f)
        {
            try { await f().ConfigureAwait(false); SetHealth(id, name, "data", null, true, 0, Now(), null); }
            catch (Exception e) { SetHealth(id, name, "data", null, false, 0, 0, Reason(e)); }
        }
        static string Reason(Exception e)
        {
            while (e.InnerException != null) e = e.InnerException;
            return e is OperationCanceledException ? "시간 초과" : Cut(e.Message, 90);
        }
        static async Task OneSource(Dictionary<string, object> s, SemaphoreSlim sem, List<Item> bag, long now)
        {
            string id = S(s, "id"); await sem.WaitAsync().ConfigureAwait(false);
            try
            {
                var raw = await Fetch(S(s, "url")).ConfigureAwait(false);
                var items = S(s, "kind") == "telegram" ? ParseTelegram(Encoding.UTF8.GetString(raw), now) : ParseRss(raw, s, now);
                if (items.Count == 0) throw new Exception("읽을 수 있는 글이 없음");
                int kept = 0;
                foreach (var it in items)
                {
                    if (it.t > now) it.t = now;
                    it.src = id; it.org = S(s, "org"); it.group = S(s, "group"); it.lang = S(s, "lang"); it.rank = (int)N(G(s, "rank"));
                    it.id = Hash(it.url); it.seen = now;
                    if (IsNoise(it)) continue;
                    Analyze(it, S(s, "home"), true);
                    if (B(s, "strict") && it.norm <= 0) continue;
                    it.desc = Cut(it.desc, it.group == "social" ? 1200 : 420);
                    kept++;
                    lock (bag) bag.Add(it);
                }
                SetHealth(id, S(s, "name"), S(s, "group"), S(s, "note"), true, items.Count, items.Max(x => x.noTime ? 0 : x.t), null);
            }
            catch (Exception e) { SetHealth(id, S(s, "name"), S(s, "group"), S(s, "note"), false, 0, 0, Reason(e)); }
            finally { sem.Release(); }
        }
        static string Hash(string s)
        {
            ulong h = 14695981039346656037UL;
            foreach (var b in Encoding.UTF8.GetBytes(s)) { h ^= b; h *= 1099511628211UL; }
            return h.ToString("x");
        }
        static async Task OneVideo(Dictionary<string, object> y, SemaphoreSlim sem, List<object> bag, List<object> onAir)
        {
            await sem.WaitAsync().ConfigureAwait(false);
            string id = S(y, "id"), name = "YouTube " + S(y, "name");
            try
            {
                var doc = LoadXml(await Fetch("https://www.youtube.com/feeds/videos.xml?channel_id=" + S(y, "channel")).ConfigureAwait(false));
                int n = 0; long newest = 0;
                foreach (XmlNode e in doc.SelectNodes("//*[local-name()='entry']"))
                {
                    if (n >= 8) break;
                    var it = new Item { title = FixTitle(Child(e, "title")), desc = "", t = ParseTime(Child(e, "published"), false), lang = "" };
                    var vid = Child(e, "videoId"); if (vid == null || !Regex.IsMatch(vid, @"^[\w-]{6,20}$") || IsNoise(it)) continue;
                    Analyze(it, null, true);
                    n++; newest = Math.Max(newest, it.t);
                    lock (bag) bag.Add(Obj("v", vid, "title", it.title, "ch", S(y, "name"), "t", it.t, "region", it.region, "conflict", it.conflict));
                }
                SetHealth(id, name, "video", null, true, n, newest, null);
                // 지금 생방송 중이고 다른 사이트에서 재생이 허용된 방송만 고릅니다.
                var page = Encoding.UTF8.GetString(await Fetch("https://www.youtube.com/channel/" + S(y, "channel") + "/live").ConfigureAwait(false));
                var on = Regex.Match(page, "<link rel=\"canonical\" href=\"https://www\\.youtube\\.com/watch\\?v=([\\w-]{11})\"");
                if (on.Success && page.Contains("\"isLive\":true") && page.Contains("\"playableInEmbed\":true"))
                    lock (onAir) onAir.Add(Obj("name", S(y, "name"), "v", on.Groups[1].Value, "title", Clean(Regex.Match(page, "<meta name=\"title\" content=\"([^\"]*)\"").Groups[1].Value)));
            }
            catch (Exception e) { SetHealth(id, name, "video", null, false, 0, 0, Reason(e)); }
            finally { sem.Release(); }
        }
        static async Task Cycle()
        {
            if (running) return; running = true;
            long now = Now(), prev = lastRun; var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                LoadConfig();
                var bag = new List<Item>(); var vids = new List<object>(); var onAir = new List<object>();
                var sem = new SemaphoreSlim(8); var srcs = L(G(srcCfg, "sources")).Select(D).ToList();
                var tasks = srcs.Where(s => S(s, "kind") != "gnews").Select(s => OneSource(s, sem, bag, now)).ToList();
                tasks.AddRange(L(G(srcCfg, "youtube")).Select(o => OneVideo(D(o), sem, vids, onAir)));
                tasks.Add(Task.Run(async () =>
                {
                    // Google 뉴스는 한꺼번에 부르면 막히므로 하나씩, 실패한 것은 잠시 뒤 한 번 더 부릅니다.
                    var gn = srcs.Where(x => S(x, "kind") == "gnews").ToList();
                    for (int round = 0; round < 2 && gn.Count > 0; round++)
                    {
                        if (round > 0) await Task.Delay(12000).ConfigureAwait(false);
                        foreach (var s in gn) { await OneSource(s, new SemaphoreSlim(1), bag, now).ConfigureAwait(false); await Task.Delay(3000).ConfigureAwait(false); }
                        lock (gate) gn = gn.Where(s => { Dictionary<string, object> st; return health.TryGetValue(S(s, "id"), out st) && !(bool)st["ok"]; }).ToList();
                    }
                }));
                tasks.Add(Side("adsb", "adsb.lol 군용기 위치", GetAircraft));
                tasks.Add(Side("yahoo", "Yahoo Finance 시세", GetMarkets));
                tasks.Add(Side("usgs", "USGS 지진", GetQuakes));
                tasks.Add(Side("losses", "우크라이나군 총참모부 발표 집계", GetLosses));
                tasks.Add(Side("deepstate", "DeepState 점령지 지도", GetFront));
                tasks.Add(GetPizza());
                await Task.WhenAll(tasks).ConfigureAwait(false);

                lock (gate)
                {
                    foreach (var it in bag)
                    {
                        Item old;
                        if (store.TryGetValue(it.id, out old)) { it.seen = old.seen; if (it.noTime) it.t = old.t; if (it.img == null) it.img = old.img; }
                        store[it.id] = it;
                    }
                    long keep = now - (long)(N(G(srcCfg, "keepHours")) * 3600000L);
                    foreach (var k in store.Where(x => x.Value.t < keep && x.Value.group != "pizza" || x.Value.t < now - 15 * 86400000L).Select(x => x.Key).ToList()) store.Remove(k);
                    if (vids.Count > 0) videos = vids;
                    if (onAir.Count > 0) lives = L(G(srcCfg, "youtube")).Select(o => S(D(o), "name")).Select(n => onAir.FirstOrDefault(v => S(D(v), "name") == n)).Where(v => v != null).ToList();
                    lastRun = now; cycleCount++;
                }
                Build(now, prev);
                Save("store.json", Js().Serialize(Obj("lastRun", lastRun, "startedAt", startedAt, "items", store.Values.ToList(), "history", history, "extra", extra, "videos", videos, "lives", lives, "health", health)));
                int bad = health.Values.Count(h => !(bool)h["ok"]);
                Log("수집 완료: 글 " + store.Count + "건, 소스 " + (health.Count - bad) + "/" + health.Count + " 정상, " + (clock.ElapsedMilliseconds / 1000.0).ToString("0.0") + "초");
            }
            catch (Exception e) { Log("수집 오류: " + e); }
            finally { running = false; }
        }
        static void Build(long now, long prev)
        {
            List<Item> items; lock (gate) items = store.Values.ToList();
            var home = L(G(srcCfg, "sources")).Select(D).ToDictionary(s => S(s, "id"), s => s);
            foreach (var it in items)
            {
                Dictionary<string, object> s; home.TryGetValue(it.src, out s);
                it.rank = s == null ? 1 : (int)N(G(s, "rank"));
                Analyze(it, s == null ? null : S(s, "home"), true);
            }
            PlaceItems(items);
            var raw = MakeClusters(items, now); foreach (var c in raw) Settle(c);
            var spots = Spots(items, raw, now);
            var clusters = raw.Select(c => Describe(c, now, prev)).OrderByDescending(c => (double)c["score"]).ToList();
            var top = clusters.Where(c => (int)c["n"] >= 2 || (double)c["score"] > 0.6).Take(90).ToList();
            var regions = new List<object>();
            foreach (var o in L(G(regCfg, "regions")))
            {
                var r = D(o); var id = S(r, "id");
                var mine = items.Where(x => x.region == id && !Aside(x)).ToList();
                var where = mine.Where(x => x.lvl >= 2 && now - x.t < 48 * 3600000L).GroupBy(x => x.place).OrderByDescending(g => g.Count()).Take(8)
                    .Select(g => Obj("label", g.Key, "n", g.Count(), "hot", g.Count(x => x.conflict), "t", g.Max(x => x.t), "lat", g.First().lat, "lon", g.First().lon, "lvl", g.First().lvl)).ToList();
                var timed = mine.Where(x => !x.noTime).ToList(); var hours = new int[24]; var hot = new int[24];
                foreach (var x in timed) { int h = (int)((now - x.t) / 3600000L); if (h >= 0 && h < 24) { hours[23 - h]++; if (x.conflict) hot[23 - h]++; } }
                int n24 = hours.Sum(), n6 = hours.Skip(18).Sum(), p6 = hours.Skip(12).Take(6).Sum(), c24 = hot.Sum();
                var own = top.Where(c => (string)c["region"] == id).Take(6).ToList();
                regions.Add(Obj("id", id, "name", S(r, "name"), "g", G(r, "g"), "z", G(r, "z"), "n24", n24, "n6", n6, "p6", p6, "conflict", n24 == 0 ? 0 : Math.Round(100.0 * c24 / n24),
                    "hours", hours, "hot", hot, "press", mine.Where(x => Press(x) && now - x.t < 86400000L).Select(x => x.org).Distinct().Count(),
                    "places", where, "m", G(r, "m"), "mw", S(r, "mw"), "fresh", prev > 0 ? mine.Count(x => x.seen >= now) : 0, "top", own.Select(c => c["id"]).ToList()));
            }
            var air = D(G(extra, "air"));
            if (cycleHistoryTime() != now && air != null)
            {
                history.Add(Obj("t", now, "n", items.Count, "air", G(air, "cats"), "areas", G(air, "areas"), "airTotal", G(air, "total")));
                while (history.Count > 336) history.RemoveAt(0);
            }
            var feed = items.OrderByDescending(x => x.t).Take(900).ToList();
            var known = new HashSet<string>(feed.Select(x => x.id));
            foreach (var c in top) foreach (var id in (List<string>)c["items"]) if (known.Add(id)) feed.Add(store[id]);
            foreach (var p in spots) foreach (var x in (List<object[]>)D(p)["items"]) if (known.Add((string)x[0])) feed.Add(store[(string)x[0]]);
            var state = Obj("lastRun", now, "prevRun", prev, "startedAt", startedAt, "interval", G(srcCfg, "intervalMinutes"), "regions", regions, "clusters", top, "spots", spots,
                "items", feed, "videos", videos.OrderByDescending(v => N(D(v)["t"])).ToList(), "live", lives,
                "history", history, "extra", extra, "health", health.Values.ToList());
            var txt = Js().Serialize(state);
            stateJson = txt.Substring(0, txt.Length - 1);
        }
        static long cycleHistoryTime() { return history.Count == 0 ? 0 : (long)N(G(D(history[history.Count - 1]), "t")); }

        // ---------- 설정과 저장소 ----------
        static void LoadConfig()
        {
            srcCfg = D(Js().DeserializeObject(File.ReadAllText(Path.Combine(root, "config", "sources.json"), Encoding.UTF8)));
            regCfg = D(Js().DeserializeObject(File.ReadAllText(Path.Combine(root, "config", "regions.json"), Encoding.UTF8)));
            entities = L(G(regCfg, "entities")).Select(o => MakeTag(D(o))).ToList();
            concepts = L(G(regCfg, "concepts")).Select(o => MakeTag(D(o))).ToList();
            noise = L(G(regCfg, "noise")).Select(o => (string)o).ToList();
            var hm = new Dictionary<string, HashSet<string>>(); var ro = new Dictionary<string, string>(); var rm = new Dictionary<string, List<string>>();
            foreach (var o in L(G(regCfg, "regions")))
            {
                var r = D(o); var id = S(r, "id"); var set = new HashSet<string>(entities.Where(e => e.region == id && e.cc != null).Select(e => e.cc));
                foreach (var c in (S(r, "cc") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) { set.Add(c); ro[c] = id; }
                foreach (var c in set) if (c != "KR" && !ro.ContainsKey(c)) ro[c] = id;
                hm[id] = set; rm[id] = L(G(r, "m")).Select(x => (string)x).ToList();
            }
            homes = hm; regionOf = ro; regionM = rm;
            var pf = Path.Combine(root, "config", "places.json"); long pt = File.GetLastWriteTimeUtc(pf).Ticks;
            if (pt != placesTime) { Gazetteer.Load(pf); placesTime = pt; }
        }
        static void LoadStore()
        {
            if (!File.Exists(Data("store.json"))) return;
            try
            {
                var j = Js(); var d = D(j.DeserializeObject(File.ReadAllText(Data("store.json"), Encoding.UTF8)));
                foreach (var o in L(G(d, "items"))) { var it = j.ConvertToType<Item>(o); store[it.id] = it; }
                history = L(G(d, "history")).ToList(); extra = D(G(d, "extra")) ?? extra; videos = L(G(d, "videos")).ToList(); lives = L(G(d, "lives")).ToList();
                var h = D(G(d, "health")); if (h != null) foreach (var p in h) health[p.Key] = D(p.Value);
                lastRun = (long)N(G(d, "lastRun")); startedAt = (long)N(G(d, "startedAt"));
                if (File.Exists(Data("front.json"))) frontJson = File.ReadAllText(Data("front.json"), Encoding.UTF8);
                Build(lastRun, lastRun);
                Log("이전 수집분 " + store.Count + "건을 불러왔습니다.");
            }
            catch (Exception e) { Log("저장분을 읽지 못해 새로 시작합니다: " + e.Message); store.Clear(); lastRun = 0; }
        }
        static long NextSlot(long now)
        {
            long step = Math.Max(5, (long)N(G(srcCfg, "intervalMinutes"))) * 60000L; return (now / step + 1) * step;
        }

        // ---------- 웹 서버 ----------
        static readonly Dictionary<string, string> Mime = new Dictionary<string, string> { { ".html", "text/html; charset=utf-8" }, { ".css", "text/css; charset=utf-8" }, { ".js", "text/javascript; charset=utf-8" }, { ".svg", "image/svg+xml" }, { ".png", "image/png" }, { ".json", "application/json; charset=utf-8" } };
        static void Send(HttpListenerContext c, int code, string type, byte[] body)
        {
            var r = c.Response; r.StatusCode = code; r.ContentType = type;
            r.Headers["Cache-Control"] = "no-store"; r.Headers["X-Content-Type-Options"] = "nosniff";
            r.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self' https://unpkg.com; worker-src blob:; style-src 'self' 'unsafe-inline' https://unpkg.com https://fonts.googleapis.com https://cdn.jsdelivr.net; font-src https://fonts.gstatic.com https://cdn.jsdelivr.net; img-src * data: blob:; frame-src https://www.youtube-nocookie.com https://www.youtube.com; connect-src 'self' https://tiles.openfreemap.org; base-uri 'none'; form-action 'none'";
            r.ContentLength64 = body.Length;
            if (c.Request.HttpMethod != "HEAD") r.OutputStream.Write(body, 0, body.Length);
            r.OutputStream.Close();
        }
        static void Handle(HttpListenerContext c)
        {
            try
            {
                var p = c.Request.Url.AbsolutePath; var utf = Encoding.UTF8;
                if (p == "/api/state")
                {
                    string an = "null"; long at = 0; var f = Data("analysis.json");
                    if (File.Exists(f)) { an = File.ReadAllText(f, utf); at = (long)(File.GetLastWriteTimeUtc(f) - Epoch).TotalMilliseconds; }
                    var s = stateJson;
                    Send(c, 200, Mime[".json"], utf.GetBytes(s == null ? "{\"ready\":false,\"running\":true}" : s + ",\"ready\":true,\"running\":" + (running ? "true" : "false") + ",\"nextRun\":" + nextRun + ",\"now\":" + Now() + ",\"analysis\":" + an + ",\"analysisFileTime\":" + at + "}"));
                }
                else if (p == "/api/status") Send(c, 200, Mime[".json"], utf.GetBytes("{\"lastRun\":" + lastRun + ",\"nextRun\":" + nextRun + ",\"running\":" + (running ? "true" : "false") + ",\"now\":" + Now() + "}"));
                else if (p == "/api/front") Send(c, 200, Mime[".json"], utf.GetBytes(frontJson));
                else if (p == "/api/refresh")
                {
                    if (c.Request.HttpMethod != "POST" || c.Request.Headers["X-Requested-With"] != "segye") { Send(c, 403, "text/plain", utf.GetBytes("forbidden")); return; }
                    bool ok = !running && Now() - lastRun > 120000;
                    if (ok) { var t = Task.Run(() => Cycle()); Thread.Sleep(150); }
                    Send(c, ok ? 202 : 429, Mime[".json"], utf.GetBytes("{\"started\":" + (ok ? "true" : "false") + "}"));
                }
                else
                {
                    var web = Path.GetFullPath(Path.Combine(root, "web")) + Path.DirectorySeparatorChar;
                    var full = Path.GetFullPath(Path.Combine(web, p == "/" ? "index.html" : Uri.UnescapeDataString(p.TrimStart('/'))));
                    string mt;
                    if (!full.StartsWith(web, StringComparison.OrdinalIgnoreCase) || !File.Exists(full) || !Mime.TryGetValue(Path.GetExtension(full).ToLowerInvariant(), out mt)) { Send(c, 404, "text/plain; charset=utf-8", utf.GetBytes("없는 페이지입니다.")); return; }
                    Send(c, 200, mt, File.ReadAllBytes(full));
                }
            }
            catch (Exception e) { try { c.Response.Abort(); } catch { } if (!(e is HttpListenerException)) Log("요청 오류: " + e.Message); }
        }
        public static void Run(string rootDir, int portNo, bool open)
        {
            root = rootDir; port = portNo; Directory.CreateDirectory(Path.Combine(root, "data"));
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; ServicePointManager.DefaultConnectionLimit = 40;
            http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(40), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; Segye30/1.0; news reader)");
            http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "ko,en;q=0.8");
            LoadConfig(); startedAt = Now(); LoadStore(); if (startedAt == 0) startedAt = Now();
            var l = new HttpListener(); l.Prefixes.Add("http://localhost:" + port + "/"); l.Start();
            Log("열렸습니다: http://localhost:" + port + "/  (이 창을 닫으면 멈춥니다)");
            if (open) System.Diagnostics.Process.Start("http://localhost:" + port + "/");
            nextRun = Now() - lastRun > (long)N(G(srcCfg, "intervalMinutes")) * 60000L ? Now() : NextSlot(Now());
            var ticker = new Thread(() =>
            {
                while (true)
                {
                    if (Now() >= nextRun && !running) { nextRun = NextSlot(Now()); Cycle().Wait(); }
                    Thread.Sleep(2000);
                }
            }); ticker.IsBackground = true; ticker.Start();
            while (true) { var c = l.GetContext(); ThreadPool.QueueUserWorkItem(_ => Handle(c)); }
        }
    }
}
