// 지명 찾기. 기사 제목과 본문 첫머리에서 도시, 주·도, 나라 이름을 찾아 위치를 정합니다.
// start.ps1이 server.cs 뒤에 이어 붙여 함께 컴파일하므로 using 선언을 따로 두지 않습니다.
namespace Segye
{
    public class Place
    {
        public string ko, en, iso, adm, label;
        public double lat, lon;
        public int pop;      // 천 명
        public int lvl;      // 3 도시·시설, 2 주·도 또는 해역, 1 나라
        public bool cap, area;   // area: 군·섬처럼 넓은 곳이라 "가까운 도시" 기준으로는 쓰지 않음
    }

    public class Mention
    {
        public Place p; public double w; public bool loc;
    }

    public static class Gazetteer
    {
        class Entry { public Place p; public bool cut; public bool spaced; }
        static Dictionary<string, List<Entry>> ko = new Dictionary<string, List<Entry>>(), en = new Dictionary<string, List<Entry>>();
        static Dictionary<string, Place> nations = new Dictionary<string, Place>(), adms = new Dictionary<string, Place>();
        static List<Place> cities = new List<Place>();
        static List<KeyValuePair<string, Place>> stems = new List<KeyValuePair<string, Place>>();
        public static int Count { get { return cities.Count; } }

        // 흔한 낱말이나 사람 이름과 겹쳐 지명으로 보면 안 되는 이름
        static readonly HashSet<string> BlockKo = new HashSet<string>("오렌지 유니언 유니온 빅토리아 산타 센트럴 마리아 카르멘 링컨 잭슨 워런 루이스 윌슨 존슨 모건 클린턴 카터 밴스 넬슨 앨런 테일러 해밀턴 로건 리치먼드 프리덤 리버티 스타 메리 세종 고양 이천 사천 나주 공주 양주 영동 고성 장수 진주 상주 구리 하남 예산 오산 화성 동해 남해 기장 진도 강진 장성 연기 부여 영주 보은 단양 말리 기니 가나 오만 차드 토고 하마 가자 경기 대한 이리 한국 조선 자유 중앙 북구 남구 동구 서구 중구 강서 신안 정선 인제 고창 함안 의성 청송 무주 완주 임실 곡성 아산 양산 연동 한중 지시 소말리".Split(' '));
        static readonly HashSet<string> Short = new HashSet<string>("도쿄 뉴욕 런던 파리 카불 다카 서울 부산 인천 대전 대구 광주 울산 수원 창원 포항 여수 목포 군산 강릉 춘천 청주 천안 평택 파주 김포 제주 안산 안양 성남 용인 의정부 경주 구미 안동 김해 거제 통영 순천 익산 전주 당진 서산 태안 평창 양양 속초 철원 연천 강원 전남 전북 경남 경북 충남 충북 평양 개성 원산 신의주 독도 울릉도 로마 고베 교토".Split(' '));
        static readonly HashSet<string> BlockEn = new HashSet<string>("nice reading mobile bath orange split male san santa victoria victory jackson lincoln jordan chad madison marine union central south north east west eastern western northern southern capital national trump vance carter clinton nelson allen moore taylor warren hamilton norman logan gary irving arnold hope independence liberty freedom enterprise commerce christian police army navy man most lens tours nancy essen darwin march sale hit van batman ordu sur same kim lee park barry sandy troy columbia normal johnson wilson carson burke marshall franklin lawrence henry pierce monroe jefferson murphy scott harris mercer berkeley hayward douglas sterling fox bush powell rice king guinea world green king peace media republic star times post court senate house congress white black red blue new christmas lord brest mary paul martin george elizabeth alexander cruz diaz garcia lopez hegseth stone lake river valley island bay beach forest hills grant mission corona chester lancaster kent essex cambridge oxford bristol pine riverside ontario pasadena xinhua gaza somali volodymyr vladimir".Split(' '));
        static readonly HashSet<string> Prep = new HashSet<string>("in near at outside off around of into hit hits strikes struck rocks inside downtown northern southern eastern western central greater".Split(' '));
        static readonly HashSet<string> After = new HashSet<string>("port airport region oblast city county province state suburb suburbs area district harbour harbor southern northern eastern western shoreline attack attacks strike strikes explosion explosions shooting blast fire protest protests protesters".Split(' '));
        // 신문사, 대학, 운동 팀 이름에 든 지명
        static readonly HashSet<string> Brand = new HashSet<string>("times post journal herald tribune stock fed university fc united bears giants jets knicks yankees mets dodgers lakers bulls cowboys texans".Split(' '));
        static readonly HashSet<string> Joiner = new HashSet<string>("of de la el al upon du do da del und am".Split(' '));
        static readonly Regex LocKo = new Regex(@"^(에서|서$|서는$|서도$|에$|에는$|에도$|항|공항|국제공항|시내|인근|외곽|상공|일대|남부|북부|동부|서부|중부|도심|근교|근처|앞바다|해안|해역|지역|주에|주서|시에|시서|주의|발$)");
        static readonly Regex JosaKo = new Regex(@"^(은|는|이|가|을|를|의|도|과|와|로|으로|만|까지|부터|행|시|주|현|성|구|군|읍|면|시의|주는|주가|시는|시가|시장|주지사|시민|측|당국|까지도|이나|이라|이며|이고|인|처럼|보다|대|산|판|급|식|상륙|공습|공격|타격|전투|전선|교구|대교|주민)$");
        static readonly Regex NextKo = new Regex(@"^\s(인근|외곽|상공|시내|도심|공항|항구|항만|항|남부|북부|동부|서부|중부|공습|공격|폭격|폭발|총격|지진|홍수|화재|일대|지역|근처|앞바다|해안|해역|군사시설|시위|집회|주택가|쇼핑몰|아파트)");

        static Dictionary<string, object> D(object o) { return o as Dictionary<string, object>; }
        static List<object> L(object o) { var e = o as IEnumerable; return e == null || o is string ? new List<object>() : e.Cast<object>().ToList(); }
        static double N(object o) { return o == null ? 0 : Convert.ToDouble(o, CultureInfo.InvariantCulture); }

        static void Put(Dictionary<string, List<Entry>> ix, string key, Place p, bool cut, bool spaced)
        {
            if (string.IsNullOrEmpty(key) || key.Length < 2) return;
            List<Entry> l; if (!ix.TryGetValue(key, out l)) ix[key] = l = new List<Entry>();
            if (!l.Any(x => x.p == p)) l.Add(new Entry { p = p, cut = cut, spaced = spaced });
        }
        static string Plain(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c == '-' ? ' ' : c == '\u2019' ? '\'' : c);
            return sb.ToString().ToLowerInvariant().Trim();
        }
        static void AddKo(string name, Place p)
        {
            if (string.IsNullOrEmpty(name)) return;
            var k = name.Replace(" ", ""); Put(ko, k, p, false, name.Contains(" "));
            if (p.lvl == 1 || name == "워싱턴주" || name == "이란현") return;   // 줄이면 다른 곳 이름이 됨
            var m = Regex.Match(k, p.iso == "KR" ? @"^(.{2,})(시|군)$" : p.lvl == 2 ? @"^(.{2,})(특별행정구|자치공화국|공화국|특별시|광역시|주|도|현|부|성|시)$" : @"^(.{2,})시$");
            if (m.Success) Put(ko, m.Groups[1].Value, p, true, name.Contains(" "));
        }
        static void AddEn(string name, Place p)
        {
            if (string.IsNullOrEmpty(name)) return;
            var k = Plain(name); Put(en, k, p, false, false);
            var m = Regex.Match(k, @"^(.{3,}?) (oblast|region|province|governorate|prefecture|state|county|district|city|raion|department|metropolitan city)$");
            if (m.Success) Put(en, m.Groups[1].Value, p, true, false);
        }
        public static void Load(string file)
        {
            var j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue;
            var d = D(j.DeserializeObject(File.ReadAllText(file, Encoding.UTF8)));
            ko.Clear(); en.Clear(); nations.Clear(); adms.Clear(); cities.Clear(); stems.Clear();
            foreach (var x in D(d["countries"]))
            {
                var a = L(x.Value); var p = new Place { ko = (string)a[0], en = (string)a[1], iso = x.Key, lat = N(a[2]), lon = N(a[3]), lvl = 1, pop = 1000 };
                p.label = p.ko; nations[x.Key] = p; AddKo(p.ko, p); AddEn(p.en, p);
                for (int i = 4; i < a.Count; i++) { var s = (string)a[i]; if (s.Any(c => c > 0x3000)) AddKo(s, p); else AddEn(s, p); }
            }
            foreach (var x in D(d["adm"]))
            {
                var a = L(x.Value); var iso = x.Key.Substring(0, 2);
                var p = new Place { ko = (string)a[0], en = (string)a[1], iso = iso, adm = x.Key, lat = N(a[2]), lon = N(a[3]), lvl = 2, pop = 300 };
                p.label = Join(iso, p.ko, null); adms[x.Key] = p; AddKo(p.ko, p); AddEn(p.en, p);
                for (int i = 4; i < a.Count; i++) { var s = (string)a[i]; if (s.Any(c => c > 0x3000)) AddKo(s, p); else AddEn(s, p); }
            }
            foreach (var x in L(d["cities"]))
            {
                var a = L(x); var code = (string)a[2]; var iso = code.Substring(0, 2);
                Place ad = null; if (code.Length > 2) adms.TryGetValue(code, out ad);
                var p = new Place { ko = (string)a[0], en = (string)a[1], iso = iso, adm = ad == null ? null : code, lat = N(a[3]), lon = N(a[4]), pop = (int)N(a[5]), lvl = 3, cap = N(a[6]) > 0 };
                if (iso != "KR" && Regex.IsMatch(p.ko, "(주|섬|현|군|지구|카운티|구|성|도)$")) { p.area = true; if (p.ko.EndsWith("주") || p.ko.EndsWith("섬")) p.lvl = 2; }
                p.label = Join(iso, ad == null ? null : ad.ko, p.ko); cities.Add(p); AddKo(p.ko, p); AddEn(p.en, p);
                for (int i = 7; i < a.Count; i++) { var s = (string)a[i]; if (s.Any(c => c > 0x3000)) AddKo(s, p); else AddEn(s, p); }
            }
            foreach (var x in D(d["stems"])) { Place p; if (adms.TryGetValue((string)x.Value, out p)) stems.Add(new KeyValuePair<string, Place>(x.Key, p)); }
        }
        static string Join(string iso, string adm, string city)
        {
            Place n; nations.TryGetValue(iso, out n); var parts = new List<string>();
            if (iso != "KR" && n != null) parts.Add(n.ko);
            if (adm != null && adm != "컬럼비아 특별구" && !(city != null && (adm.StartsWith(city) || !adm.Any(Hangul)))) parts.Add(adm);
            if (city != null && !(n != null && n.ko == city)) parts.Add(city);
            return parts.Count == 0 ? (city ?? adm) : string.Join(" ", parts);
        }
        public static Place Nation(string iso) { Place p; return iso != null && nations.TryGetValue(iso, out p) ? p : null; }

        // ---------- 글에서 찾기 ----------
        static bool Hangul(char c) { return c >= 0xAC00 && c <= 0xD7A3; }
        static Entry Choose(List<Entry> l, HashSet<string> near, bool loc)
        {
            return l.OrderByDescending(x => (near.Contains(x.p.iso) && x.p.lvl > 1 ? 4 : 0) + (x.cut ? 0 : 1) + (x.p.lvl == 1 ? l.Any(o => o != x && o.p.iso == x.p.iso) ? 6 : 3 : 0) + (x.p.lvl == 3 ? 0.5 : 0)).ThenByDescending(x => x.p.pop).First();
        }
        static void FindKo(string t, HashSet<string> near, double w, List<Mention> found, bool wide)
        {
            for (int i = 0; i < t.Length; i++)
            {
                if (!Hangul(t[i]) || (i > 0 && Hangul(t[i - 1]))) continue;
                var sb = new StringBuilder(); var ends = new List<int>(); var crossed = new List<bool>(); bool x = false;
                for (int k = i; k < t.Length && sb.Length < 14; k++)
                {
                    if (t[k] == ' ' && k + 1 < t.Length && Hangul(t[k + 1])) { x = true; continue; }
                    if (!Hangul(t[k])) break;
                    sb.Append(t[k]); ends.Add(k + 1); crossed.Add(x);
                }
                var run = sb.ToString();
                for (int n = run.Length; n >= 2; n--)
                {
                    List<Entry> l; var key = run.Substring(0, n);
                    if (!ko.TryGetValue(key, out l) || BlockKo.Contains(key)) continue;
                    if (crossed[n - 1] && !(n >= 5 && l.Any(e => e.spaced))) continue;
                    int end = ends[n - 1], stop = end; while (stop < t.Length && Hangul(t[stop])) stop++;
                    var rest = t.Substring(end, stop - end); var after = t.Substring(stop, Math.Min(8, t.Length - stop));
                    bool loc = LocKo.IsMatch(rest) || (rest == "" && NextKo.IsMatch(after)), fine = rest == "" || loc || JosaKo.IsMatch(rest);
                    if (!fine && n < 4) continue;
                    var pick = Choose(l, near, loc); var p = pick.p; bool backed = near.Contains(p.iso);
                    if (p.lvl != 1)
                    {
                        if (n == 2 && !Short.Contains(key) && (!backed || (pick.cut && !loc) || p.iso == "KR")) continue;
                        if (n == 3 && pick.cut && p.lvl == 3 && !loc && p.pop < 300 && p.iso != "KR") continue;
                        if (n > 2 && !(p.lvl == 2 || p.pop >= 100 || backed || p.iso == "KR")) continue;
                        if (p.iso == "US" && p.lvl == 3 && p.pop < 100 && !(backed && loc)) continue;
                    }
                    if (wide && p.lvl == 3) break;
                    found.Add(new Mention { p = p, w = w, loc = loc }); i = end - 1; break;
                }
            }
        }
        static readonly Regex Word = new Regex(@"[\p{L}\p{N}][\p{L}\p{N}'\u2019.\-]*");
        static void FindEn(string t, HashSet<string> near, HashSet<string> common, double w, List<Mention> found, bool wide)
        {
            var ms = Word.Matches(t).Cast<Match>().ToList(); if (ms.Count == 0) return;
            var ws = ms.Select(m => Regex.Replace(m.Value.Replace('\u2019', '\''), @"('s|'|\.)$", "")).ToList();
            bool shout = ws.Count(x => x.Length > 3 && x == x.ToUpperInvariant()) * 2 > ws.Count(x => x.Length > 3);
            bool titled = ws.Count(x => x.Length > 3 && char.IsUpper(x[0])) * 10 > ws.Count(x => x.Length > 3) * 7;
            for (int i = 0; i < ws.Count; i++)
            {
                if (!char.IsUpper(ws[i][0]) || ws[i][0] > 0x24F) continue;
                for (int n = Math.Min(4, ws.Count - i); n >= 1; n--)
                {
                    bool ok = true;
                    for (int k = 1; k < n && ok; k++)
                    {
                        int a = ms[i + k - 1].Index + ms[i + k - 1].Length; var gap = t.Substring(a, ms[i + k].Index - a);
                        ok = gap == " " && !Regex.IsMatch(ms[i + k - 1].Value, @"['\u2019]s$") && (char.IsUpper(ws[i + k][0]) || (k < n - 1 && Joiner.Contains(ws[i + k])));
                    }
                    if (!ok) continue;
                    var key = Plain(string.Join(" ", ws.Skip(i).Take(n))); List<Entry> l;
                    if (!en.TryGetValue(key, out l)) continue;
                    var prev = i > 0 ? ws[i - 1] : ""; var next = i + n < ws.Count ? ws[i + n].ToLowerInvariant() : "";
                    if (Brand.Contains(next)) continue;
                    bool loc = Prep.Contains(prev.ToLowerInvariant()) || After.Contains(next) || (i > 0 && Regex.IsMatch(ms[i - 1].Value, @"['\u2019]s$"));
                    var p = Choose(l, near, loc).p; bool backed = near.Contains(p.iso);
                    if (n == 1)
                    {
                        if (BlockEn.Contains(key) || (common.Contains(key) && p.pop < 3000) || shout && p.lvl > 1) continue;
                        if (key.Length < 4 && p.lvl > 1) continue;
                        if (p.lvl == 3 && !loc && !titled && i > 0 && char.IsUpper(prev[0]) && p.pop < 1000) continue;
                    }
                    if (p.lvl == 3 && p.iso == "US" && !(p.pop >= 500 || ((loc || n >= 2) && (backed || p.pop >= 250)))) continue;
                    if (p.lvl == 3 && p.iso != "US" && !(p.pop >= 300 || backed)) continue;
                    if (p.lvl == 2 && !backed && !(key.Length >= 5 && (p.iso == "US" || loc || n >= 2))) continue;
                    if (wide && p.lvl == 3) break;
                    found.Add(new Mention { p = p, w = w, loc = loc }); i += n - 1; break;
                }
            }
        }
        // 기자가 있는 곳을 뜻하는 첫머리 "(도쿄=연합뉴스)", "KYIV, Ukraine (AP) —"는 사건 위치가 아니므로 뺍니다.
        static string NoDateline(string s)
        {
            s = Regex.Replace(s ?? "", @"[\(\[][^)\]]{2,30}=[^)\]]{2,20}[\)\]]\s*([^=]{2,30}=\s*)?", " ");
            return Regex.Replace(s, @"^[^a-z(]{2,20}[^()]{0,40}\((AP|Reuters|AFP)\)\s*[-\u2013\u2014]*", "");
        }
        public static HashSet<string> CommonWords(IEnumerable<string> texts)
        {
            var s = new HashSet<string>();
            foreach (var t in texts) foreach (Match m in Regex.Matches(t ?? "", @"\b[a-z]{3,}\b")) s.Add(m.Value);
            return s;
        }
        // sites: 설정에 적힌 시설·해역, home: 그 지역 묶음에 드는 나라들
        public static Place Locate(string title, string desc, HashSet<string> common, HashSet<string> tagged, List<Mention> sites, HashSet<string> home, bool war)
        {
            title = NoDateline(title); desc = NoDateline(desc); if (desc.Length > 320) desc = desc.Substring(0, 320);
            var near = new HashSet<string>(tagged); var wide = new List<Mention>();
            FindKo(title, near, 1, wide, true); FindEn(title, near, common, 1, wide, true); FindKo(desc, near, .5, wide, true); FindEn(desc, near, common, .5, wide, true);
            foreach (var m in wide) near.Add(m.p.iso);
            if (home != null && home.Count <= 6) near.UnionWith(home);
            var found = new List<Mention>(sites);
            FindKo(title, near, 1, found, false); FindEn(title, near, common, 1, found, false);
            FindKo(desc, near, .5, found, false); FindEn(desc, near, common, .5, found, false);
            foreach (var s in stems) if ((title + " " + desc).IndexOf(s.Key, StringComparison.OrdinalIgnoreCase) >= 0) { found.Add(new Mention { p = s.Value, w = 1, loc = true }); break; }
            foreach (var iso in tagged) { var n = Nation(iso); if (n != null) found.Add(new Mention { p = n, w = .4 }); }
            // "모스크바는 ~라고 밝혔다"처럼 수도 이름이 정부를 뜻할 때는 나라 단위로만 셉니다.
            foreach (var m in found) if (m.p.cap && !m.loc && Nation(m.p.iso) != null) m.p = Nation(m.p.iso);
            // "플로리다에서 쿠바 공습을 발표"처럼 분쟁 소식은 그 분쟁 지역 안의 지명을 먼저 씁니다. 다른 소식은 제목에 적힌 도시를 따릅니다.
            Func<Mention, bool> mine = m => m.p.iso != null && home.Contains(m.p.iso);
            if (home != null && home.Count > 0 && found.Any(m => mine(m) && (war || m.p.lvl > 1) && (m.w >= 1 || !found.Any(o => o.w >= 1 && o.p.lvl > 1)))) found = found.Where(m => m.p.iso == null || home.Contains(m.p.iso)).ToList();
            if (found.Count == 0) return null;
            int at = 0; var score = new Dictionary<Place, double>();
            foreach (var m in found)
            {
                double v = (m.p.lvl == 3 ? 5 : m.p.lvl == 2 ? 3.6 : 1) * (m.w < 1 && !m.loc && m.p.iso == "KR" && m.p.lvl > 1 ? .15 : m.w) * (m.loc ? 1.3 : 1) - 0.02 * at++, old;
                score.TryGetValue(m.p, out old); score[m.p] = Math.Max(old, v) + (old > 0 ? .3 : 0);
            }
            return score.OrderByDescending(x => x.Value).First().Key;
        }

        // ---------- 가까운 도시 ----------
        static readonly string[] Dir = { "북쪽", "북동쪽", "동쪽", "남동쪽", "남쪽", "남서쪽", "서쪽", "북서쪽" };
        public static string Near(double lat, double lon)
        {
            Place best = null, big = null; double bd = 1e9, gd = 1e9; double cos = Math.Cos(lat * Math.PI / 180);
            foreach (var c in cities)
            {
                if (c.pop < 20 || c.area) continue;
                double dy = c.lat - lat, dx = Math.Abs(c.lon - lon); if (dx > 180) dx = 360 - dx; dx *= cos;
                double d = Math.Sqrt(dx * dx + dy * dy) * 111.2;
                if (d < bd) { bd = d; best = c; }
                if (c.pop >= 200 && d < gd) { gd = d; big = c; }
            }
            if (best == null) return null;
            if (big != null && gd < Math.Max(60, bd * 1.6)) { best = big; bd = gd; }
            if (bd < 15) return best.label + " 부근";
            double ex = best.lon - lon; if (ex > 180) ex -= 360; if (ex < -180) ex += 360;
            double ang = Math.Atan2(-ex * cos, lat - best.lat) * 180 / Math.PI; if (ang < 0) ang += 360;
            return best.label + "에서 " + Dir[(int)Math.Round(ang / 45) % 8] + " " + Math.Round(bd / (bd < 100 ? 1 : 10)) * (bd < 100 ? 1 : 10) + "km";
        }
    }
}
