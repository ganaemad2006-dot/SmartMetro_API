using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SmartMetro.API.Data;
using SmartMetro.API.Services;

namespace SmartMetro.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class ChatbotController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IConfiguration _config;
        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static string? _cachedWorkingModel;
        private static readonly Dictionary<string, string[]> ArMap = GetArabicStationMap();

        public ChatbotController(AppDbContext context, IConfiguration config)
        {
            _context = context;
            _config = config;
        }

        [HttpPost("ask")]
        public async Task<IActionResult> AskAssistant([FromBody] ChatQuery query)
        {
            if (string.IsNullOrWhiteSpace(query.Message))
                return BadRequest(new { reply = "اكتب سؤالك الأول." });

            bool isArabic = query.Message.Any(c => c >= '\u0600' && c <= '\u06FF');
            string exactCalculatedFact = TryCalculateRouteFact(query.Message, isArabic);
            Console.WriteLine($"[CHATBOT] Q: {query.Message} | FACT: [{exactCalculatedFact}]");

            if (!string.IsNullOrEmpty(exactCalculatedFact))
                return Ok(new { reply = exactCalculatedFact });

            string? apiKey = _config["Groq:ApiKey"]?.Trim();
            if (string.IsNullOrWhiteSpace(apiKey) || apiKey == "gsk_YOUR_GROQ_API_KEY_HERE")
            {
                return Ok(new { reply = "مفتاح Groq مش موجود في appsettings.json" });
            }

            string activeModel = await GetActiveGroqModelAsync(apiKey);

            string stationsList = string.Join("\n", MetroNetwork.Segments
                .Select(s => $"الخط {s.Line}: " + string.Join(" - ", s.Stations.Select(ArName))));

            string systemPrompt = $@"أنت المساعد الذكي الرسمي لنظام مترو القاهرة (Cairo Smart Metro).
قواعد إلزامية للإجابة:
1. رد بنفس لغة سؤال المستخدم (لو بالعربي رد بعربي مصري واضح ومرتب، ولو بالإنجليزي رد بالإنجليزي).
2. رتب الإجابة في سطور منفصلة (كل نقطة في سطر مستقل يبدأ بـ -).
3. ممنوع استخدام علامات التنسيق مثل ** أو # وممنوع استخدام أي إيموجي نهائياً.
4. لو سأل المستخدم عن موعد وصول القطار القادم أو بعد كام دقيقة: لا تقل 'لا يتوفر معلومات'، بل وضح له معدل تقاطر القطارات الرسمي: كل 3 إلى 4 دقائق في أوقات الذروة، وكل 5 إلى 7 دقائق في الأوقات العادية، وأن التشغيل يومياً من 5:15 صباحاً حتى 1:00 بعد منتصف الليل.
5. ممنوع منعاً باتاً تخترع محطات أو تحويلات أو أعداد محطات أو أسعار رحلات. استخدم فقط المحطات المذكورة في القائمة.
6. لو سأل المستخدم عن رحلة بين محطتين ومقدرتش تحدد المحطتين بوضوح، اطلب منه يكتب اسم محطة البداية واسم محطة النهاية بشكل واضح، ولا تحسب عدد محطات من عندك.

قائمة محطات المترو الحقيقية مرتبة على كل خط (الخط 3 له فرعان بعد محطة الكيت كات):
{stationsList}

البيانات الرسمية لمترو القاهرة:
- أسعار التذاكر (ذهاب فقط): من 1 إلى 9 محطات = 10 جنيه، من 10 إلى 16 محطة = 15 جنيه، 17 محطة فأكثر = 20 جنيه. (الذهاب والعودة ضعف السعر).
- الاشتراكات: اشتراك الطلبة = 75 جنيه (60 رحلة / 90 يوم)، الشهري = 120 جنيه (60 رحلة / 30 يوم)، الربع سنوي = 280 جنيه (180 رحلة / 90 يوم).
- محطات التبادل: السادات (الخط 1 و 2)، الشهداء (الخط 1 و 2)، جمال عبد الناصر (الخط 1 و 3)، العتبة (الخط 2 و 3)، جامعة القاهرة (الخط 2 و 3).
- مواعيد العمل: يومياً من 5:15 صباحاً حتى 1:00 بعد منتصف الليل.";

            var payload = new
            {
                model = activeModel,
                temperature = 0.1,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = query.Message.Trim() }
                }
            };

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.groq.com/openai/v1/chat/completions");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                var response = await _httpClient.SendAsync(request);
                var rawBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    _cachedWorkingModel = null;
                    return Ok(new { reply = $"خطأ من Groq ({(int)response.StatusCode}):\n- {rawBody}" });
                }

                using var doc = JsonDocument.Parse(rawBody);
                string? aiReply = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString();

                if (string.IsNullOrWhiteSpace(aiReply))
                    return Ok(new { reply = "لم يصل رد، جربي مرة أخرى." });

                var cleanLines = aiReply
                    .Replace("**", "")
                    .Replace("###", "")
                    .Replace("##", "")
                    .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim())
                    .Where(l => !string.IsNullOrWhiteSpace(l));

                return Ok(new { reply = string.Join("\n", cleanLines) });
            }
            catch (Exception ex)
            {
                return Ok(new { reply = $"حدث خطأ في الاتصال:\n- {ex.Message}" });
            }
        }

        private static string TryCalculateRouteFact(string msg, bool isArabic)
        {
            string norm = NormalizeArabic(msg.ToLower());
            var candidates = new List<(string Key, string Alias)>();
            foreach (var key in MetroNetwork.AllKeys)
            {
                candidates.Add((key, key.ToLower()));
                if (ArMap.TryGetValue(key, out var arNames))
                {
                    foreach (var ar in arNames)
                        candidates.Add((key, NormalizeArabic(ar.ToLower())));
                }
            }
            var matched = new List<(int Index, string Key)>();
            var usedKeys = new HashSet<string>();
            foreach (var c in candidates.Where(c => c.Alias.Length >= 2).OrderByDescending(c => c.Alias.Length))
            {
                if (usedKeys.Contains(c.Key)) continue;

                int idx = FindWholeWord(norm, c.Alias);
                if (idx < 0) continue;

                matched.Add((idx, c.Key));
                usedKeys.Add(c.Key);
                norm = norm.Remove(idx, c.Alias.Length).Insert(idx, new string(' ', c.Alias.Length));
            }

            matched = matched.OrderBy(m => m.Index).Take(2).ToList();
            if (matched.Count < 2) return string.Empty;

            var route = MetroNetwork.FindRoute(matched[0].Key, matched[1].Key);
            if (route == null) return string.Empty;

            int stops = Math.Max(1, route.Stops);
            decimal fare = stops <= 9 ? 10 : (stops <= 16 ? 15 : 20);
            int mins = stops * 2 + (route.Transfers.Count * 5);

            var keysOnPath = new List<string>();
            foreach (var p in route.Path)
                if (keysOnPath.Count == 0 || keysOnPath[^1] != p.Key) keysOnPath.Add(p.Key);

            string from = isArabic ? ArName(matched[0].Key) : EnName(matched[0].Key);
            string to = isArabic ? ArName(matched[1].Key) : EnName(matched[1].Key);
            string pathNames = string.Join(" -> ", keysOnPath.Select(k => isArabic ? ArName(k) : EnName(k)));

            if (isArabic)
            {
                string transferNote = route.Transfers.Count == 0
                    ? $"مباشر على الخط {route.Path[0].Line} بدون تحويل"
                    : "تحويل في: " + string.Join("، ", route.Transfers.Select(t => $"{ArName(t.Key)} (من الخط {t.FromLine} إلى الخط {t.ToLine})"));

                return $"- من: {from} إلى: {to}\n" +
                       $"- عدد المحطات: {stops} محطة (حوالي {mins} دقيقة)\n" +
                       $"- المسار: {transferNote}\n" +
                       $"- المحطات على المسار: {pathNames}\n" +
                       $"- سعر التذكرة: {fare} جنيه (ذهاب وعودة: {fare * 2} جنيه)";
            }

            string transferNoteEn = route.Transfers.Count == 0
                ? $"Direct on Line {route.Path[0].Line}, no transfer"
                : "Transfer at: " + string.Join(", ", route.Transfers.Select(t => $"{EnName(t.Key)} (Line {t.FromLine} -> Line {t.ToLine})"));

            return $"- From: {from} To: {to}\n" +
                   $"- Stops: {stops} (about {mins} minutes)\n" +
                   $"- Route: {transferNoteEn}\n" +
                   $"- Stations on the way: {pathNames}\n" +
                   $"- Ticket price: {fare} EGP (round trip: {fare * 2} EGP)";
        }

        // يدوّر على الكلمة كاملة (عشان "دقي" متتطابقش جوه "دقيقة")، ويسمح بحروف الجر الملتصقة زي: للعتبة، بالمعادي
        private static int FindWholeWord(string text, string alias)
        {
            int from = 0;
            while (from < text.Length)
            {
                int idx = text.IndexOf(alias, from, StringComparison.Ordinal);
                if (idx < 0) return -1;

                int end = idx + alias.Length;
                bool afterOk = end >= text.Length || !char.IsLetter(text[end]);

                int s = idx;
                while (s > 0 && char.IsLetter(text[s - 1])) s--;
                string prefix = text.Substring(s, idx - s);
                bool beforeOk = prefix.Length == 0 || (prefix.Length <= 3 && prefix.All(ch => "لبوفكا".Contains(ch)));

                if (afterOk && beforeOk) return idx;
                from = idx + 1;
            }
            return -1;
        }

        private static string ArName(string key)
            => ArMap.TryGetValue(key, out var names) && names.Length > 0 ? names[0] : EnName(key);

        private static string EnName(string key)
            => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key.Replace("-", " "));

        private static string NormalizeArabic(string text)
        {
            return text
                .Replace("أ", "ا").Replace("إ", "ا").Replace("آ", "ا")
                .Replace("ى", "ي").Replace("ة", "ه");
        }

        private static Dictionary<string, string[]> GetArabicStationMap()
        {
            return new Dictionary<string, string[]>
            {
                ["helwan"] = new[] { "حلوان" },
                ["ain helwan"] = new[] { "عين حلوان" },
                ["helwan university"] = new[] { "جامعة حلوان", "جامعه حلوان" },
                ["wadi hof"] = new[] { "وادي حوف" },
                ["hadayek helwan"] = new[] { "حدائق حلوان" },
                ["elmasraa"] = new[] { "المعصرة", "المعصره" },
                ["tura el-esmant"] = new[] { "طرة الأسمنت", "طره الاسمنت" },
                ["kozzika"] = new[] { "كوتسيكا" },
                ["tora el-balad"] = new[] { "طرة البلد", "طره البلد" },
                ["sakanat el-maadi"] = new[] { "ثكنات المعادي" },
                ["maadi"] = new[] { "المعادي", "معادي" },
                ["hadayek el-maadi"] = new[] { "حدائق المعادي" },
                ["dar el-salam"] = new[] { "دار السلام" },
                ["el-zahraa"] = new[] { "الزهراء", "الزهرا" },
                ["mar girgis"] = new[] { "مار جرجس" },
                ["el-malek el-saleh"] = new[] { "الملك الصالح" },
                ["al-sayeda zeinab"] = new[] { "السيدة زينب", "السيده زينب" },
                ["saad zaghloul"] = new[] { "سعد زغلول" },
                ["sadat"] = new[] { "السادات", "سادات" },
                ["nasser"] = new[] { "جمال عبد الناصر", "عبد الناصر", "ناصر" },
                ["orabi"] = new[] { "عرابي" },
                ["al-shohadaa"] = new[] { "الشهداء", "رمسيس" },
                ["ghamra"] = new[] { "غمرة", "غمره" },
                ["el-demerdash"] = new[] { "الدمرداش" },
                ["manshiet el-sadr"] = new[] { "منشية الصدر", "منشيه الصدر" },
                ["kobri el-qobba"] = new[] { "كوبري القبة", "كوبري القبه" },
                ["hammamat el-qobba"] = new[] { "حمامات القبة", "حمامات القبه" },
                ["saray el-qobba"] = new[] { "سراي القبة", "سراي القبه" },
                ["hadayeq el-zaitoun"] = new[] { "حدائق الزيتون" },
                ["helmeyet el-zaitoun"] = new[] { "حلمية الزيتون" },
                ["el-matareyya"] = new[] { "المطرية", "المطريه" },
                ["ain shams"] = new[] { "عين شمس" },
                ["ezbet el-nakhl"] = new[] { "عزبة النخل", "عزبه النخل" },
                ["el-marg"] = new[] { "المرج" },
                ["new el-marg"] = new[] { "المرج الجديدة", "المرج الجديده" },
                ["shubra el-kheima"] = new[] { "شبرا الخيمة", "شبرا الخيمه", "شبرا" },
                ["koliet el-zeraa"] = new[] { "كلية الزراعة", "كليه الزراعه" },
                ["mezallat"] = new[] { "المظلات" },
                ["khalafawy"] = new[] { "الخلفاوي" },
                ["st. teresa"] = new[] { "سانت تريزا" },
                ["rod el-farag"] = new[] { "روض الفرج" },
                ["masarra"] = new[] { "مسرة", "مسره" },
                ["attaba"] = new[] { "العتبة", "العتبه", "عتبه" },
                ["mohamed naguib"] = new[] { "محمد نجيب" },
                ["opera"] = new[] { "الأوبرا", "الاوبرا", "اوبرا" },
                ["dokki"] = new[] { "الدقي", "دقي" },
                ["el bohoth"] = new[] { "البحوث" },
                ["cairo university"] = new[] { "جامعة القاهرة", "جامعه القاهره" },
                ["faisal"] = new[] { "فيصل" },
                ["giza"] = new[] { "الجيزة", "الجيزه", "جيزه" },
                ["omm el-masryeen"] = new[] { "أم المصريين", "ام المصريين" },
                ["sakiat mekky"] = new[] { "ساقية مكي", "ساقيه مكي" },
                ["el-mounib"] = new[] { "المنيب", "منيب" },
                ["adly mansour"] = new[] { "عدلي منصور" },
                ["haykestep"] = new[] { "الهايكستب", "هايكستب" },
                ["omar ibn el khattab"] = new[] { "عمر بن الخطاب" },
                ["qubaa"] = new[] { "قباء" },
                ["hesham barakat"] = new[] { "هشام بركات" },
                ["el nozha"] = new[] { "النزهة", "النزهه" },
                ["el shams club"] = new[] { "نادي الشمس", "نادي شمس" },
                ["alf maskan"] = new[] { "ألف مسكن", "الف مسكن" },
                ["heliopolis"] = new[] { "هليوبوليس", "مصر الجديدة", "مصر الجديده" },
                ["haroun"] = new[] { "هارون" },
                ["al-ahram"] = new[] { "الأهرام", "الاهرام" },
                ["koleyat el-banat"] = new[] { "كلية البنات", "كليه البنات" },
                ["stadium"] = new[] { "ستاد القاهرة", "الاستاد", "استاد" },
                ["fair zone"] = new[] { "أرض المعارض", "ارض المعارض", "المعرض" },
                ["abbassiya"] = new[] { "العباسية", "العباسيه" },
                ["abdou pasha"] = new[] { "عبده باشا" },
                ["el-geish"] = new[] { "الجيش" },
                ["bab el shaariya"] = new[] { "باب الشعرية", "باب الشعريه" },
                ["maspero"] = new[] { "ماسبيرو" },
                ["safaa hegazy"] = new[] { "صفاء حجازي", "الزمالك" },
                ["kit kat"] = new[] { "الكيت كات", "كيت كات" },

                // محطات فرعي الخط الثالث
                ["sudan"] = new[] { "السودان" },
                ["imbaba"] = new[] { "إمبابة", "امبابة" },
                ["el-bohy"] = new[] { "البوهي", "البوهى" },
                ["el-qawmia el-arabia"] = new[] { "القومية العربية" },
                ["ring road"] = new[] { "الطريق الدائري", "الطريق الدائرى" },
                ["rod el-farag corridor"] = new[] { "محور روض الفرج" },
                ["tawfikia"] = new[] { "التوفيقية" },
                ["wadi el-nil"] = new[] { "وادي النيل" },
                ["gamaat el-dowal"] = new[] { "جامعة الدول العربية", "جامعه الدول العربيه", "جامعة الدول" },
                ["bulaq el-dakrour"] = new[] { "بولاق الدكرور" }
            };
        }

        private async Task<string> GetActiveGroqModelAsync(string apiKey)
        {
            if (!string.IsNullOrWhiteSpace(_cachedWorkingModel))
                return _cachedWorkingModel;

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.groq.com/openai/v1/models");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

                var res = await _httpClient.SendAsync(req);
                if (res.IsSuccessStatusCode)
                {
                    var json = await res.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    var availableModels = doc.RootElement
                        .GetProperty("data")
                        .EnumerateArray()
                        .Select(m => m.GetProperty("id").GetString())
                        .Where(id => !string.IsNullOrWhiteSpace(id)
                                     && !id.Contains("whisper", StringComparison.OrdinalIgnoreCase)
                                     && !id.Contains("tts", StringComparison.OrdinalIgnoreCase)
                                     && !id.Contains("guard", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    string[] preferred = new[]
                    {
                        "llama-3.3-70b-versatile",
                        "llama-3.1-8b-instant",
                        "openai/gpt-oss-120b",
                        "openai/gpt-oss-20b"
                    };

                    foreach (var p in preferred)
                    {
                        if (availableModels.Contains(p))
                        {
                            _cachedWorkingModel = p;
                            return p;
                        }
                    }

                    if (availableModels.Any())
                    {
                        _cachedWorkingModel = availableModels.First()!;
                        return _cachedWorkingModel;
                    }
                }
            }
            catch { }

            return "llama-3.1-8b-instant";
        }
    }

    public class ChatQuery
    {
        public string Message { get; set; } = string.Empty;
    }
}
