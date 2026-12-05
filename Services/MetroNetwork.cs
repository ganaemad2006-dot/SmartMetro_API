namespace SmartMetro.API.Services
{
    public record RouteStep(string Key, int Line);
    public record TransferInfo(string Key, int FromLine, int ToLine);
    public record RouteResult(List<RouteStep> Path, int Stops, List<TransferInfo> Transfers);

    /// <summary>
    /// شبكة مترو القاهرة مكتوبة يدوياً من الخريطة الرسمية، بترتيب المحطات الحقيقي على كل خط.
    /// مفيش أي اعتماد على ترتيب StationId في الداتابيز.
    /// </summary>
    public static class MetroNetwork
    {
        private const int RideCost = 1;      // الانتقال بين محطتين متجاورتين
        private const int TransferCost = 4;  // التحويل بين خطين (عشان نفضل أقل تحويلات)

        // كل "قطاع" هو مجموعة محطات متتالية على نفس الخط. الخط 3 له فرعين بعد كيت كات.
        public static readonly (int Line, string[] Stations)[] Segments = new (int Line, string[] Stations)[]
        {
            // الخط الأول: حلوان -> المرج الجديدة
            (1, new[]
            {
                "helwan", "ain helwan", "helwan university", "wadi hof", "hadayek helwan", "elmasraa",
                "tura el-esmant", "kozzika", "tora el-balad", "sakanat el-maadi", "maadi", "hadayek el-maadi",
                "dar el-salam", "el-zahraa", "mar girgis", "el-malek el-saleh", "al-sayeda zeinab",
                "saad zaghloul", "sadat", "nasser", "orabi", "al-shohadaa", "ghamra", "el-demerdash",
                "manshiet el-sadr", "kobri el-qobba", "hammamat el-qobba", "saray el-qobba",
                "hadayeq el-zaitoun", "helmeyet el-zaitoun", "el-matareyya", "ain shams", "ezbet el-nakhl",
                "el-marg", "new el-marg"
            }),

            // الخط الثاني: شبرا الخيمة -> المنيب
            (2, new[]
            {
                "shubra el-kheima", "koliet el-zeraa", "mezallat", "khalafawy", "st. teresa", "rod el-farag",
                "masarra", "al-shohadaa", "attaba", "mohamed naguib", "sadat", "opera", "dokki", "el bohoth",
                "cairo university", "faisal", "giza", "omm el-masryeen", "sakiat mekky", "el-mounib"
            }),

            // الخط الثالث: عدلي منصور -> كيت كات
            (3, new[]
            {
                "adly mansour", "haykestep", "omar ibn el khattab", "qubaa", "hesham barakat", "el nozha",
                "el shams club", "alf maskan", "heliopolis", "haroun", "al-ahram", "koleyat el-banat",
                "stadium", "fair zone", "abbassiya", "abdou pasha", "el-geish", "bab el shaariya",
                "attaba", "nasser", "maspero", "safaa hegazy", "kit kat"
            }),

            // الخط الثالث - فرع روض الفرج: كيت كات -> محور روض الفرج
            (3, new[]
            {
                "kit kat", "sudan", "imbaba", "el-bohy", "el-qawmia el-arabia", "ring road", "rod el-farag corridor"
            }),

            // الخط الثالث - فرع جامعة القاهرة: كيت كات -> جامعة القاهرة
            (3, new[]
            {
                "kit kat", "tawfikia", "wadi el-nil", "gamaat el-dowal", "bulaq el-dakrour", "cairo university"
            })
        };

        private static readonly Dictionary<string, List<(string To, int Cost)>> Adj = new();
        private static readonly Dictionary<string, HashSet<int>> KeyLines = new();

        public static IEnumerable<string> AllKeys => KeyLines.Keys;

        static MetroNetwork()
        {
            foreach (var (line, stations) in Segments)
            {
                foreach (var k in stations)
                {
                    if (!KeyLines.TryGetValue(k, out var set))
                        KeyLines[k] = set = new HashSet<int>();
                    set.Add(line);
                }

                for (int i = 0; i < stations.Length - 1; i++)
                    AddEdge(Node(stations[i], line), Node(stations[i + 1], line), RideCost);
            }

            // محطات التبادل: نفس المحطة على أكتر من خط
            foreach (var (key, lines) in KeyLines)
            {
                var l = lines.OrderBy(x => x).ToList();
                for (int i = 0; i < l.Count; i++)
                    for (int j = i + 1; j < l.Count; j++)
                        AddEdge(Node(key, l[i]), Node(key, l[j]), TransferCost);
            }
        }

        private static string Node(string key, int line) => $"{key}|{line}";

        private static void AddEdge(string a, string b, int cost)
        {
            if (!Adj.ContainsKey(a)) Adj[a] = new List<(string, int)>();
            if (!Adj.ContainsKey(b)) Adj[b] = new List<(string, int)>();
            Adj[a].Add((b, cost));
            Adj[b].Add((a, cost));
        }

        public static RouteResult? FindRoute(string fromKey, string toKey)
        {
            if (fromKey == toKey) return null;
            if (!KeyLines.ContainsKey(fromKey) || !KeyLines.ContainsKey(toKey)) return null;

            var dist = new Dictionary<string, int>();
            var prev = new Dictionary<string, string>();
            var pq = new PriorityQueue<string, int>();

            // نبدأ من كل خطوط محطة البداية بتكلفة صفر
            foreach (var line in KeyLines[fromKey])
            {
                var n = Node(fromKey, line);
                dist[n] = 0;
                pq.Enqueue(n, 0);
            }

            string? target = null;
            while (pq.TryDequeue(out var cur, out var d))
            {
                if (d > dist[cur]) continue;
                if (KeyOf(cur) == toKey) { target = cur; break; }

                foreach (var (to, cost) in Adj[cur])
                {
                    int nd = d + cost;
                    if (!dist.TryGetValue(to, out var old) || nd < old)
                    {
                        dist[to] = nd;
                        prev[to] = cur;
                        pq.Enqueue(to, nd);
                    }
                }
            }

            if (target == null) return null;

            var nodes = new List<string> { target };
            while (prev.TryGetValue(nodes[^1], out var p))
                nodes.Add(p);
            nodes.Reverse();

            var path = nodes.Select(n => new RouteStep(KeyOf(n), LineOf(n))).ToList();

            int stops = 0;
            var transfers = new List<TransferInfo>();
            for (int i = 1; i < path.Count; i++)
            {
                if (path[i].Key == path[i - 1].Key)
                    transfers.Add(new TransferInfo(path[i].Key, path[i - 1].Line, path[i].Line));
                else
                    stops++;
            }

            return new RouteResult(path, stops, transfers);
        }

        private static string KeyOf(string node) => node.Substring(0, node.LastIndexOf('|'));
        private static int LineOf(string node) => int.Parse(node.Substring(node.LastIndexOf('|') + 1));
    }
}
