using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace BalatroAssistant
{
    public class LuaJitRng
    {
        private readonly ulong[] u = new ulong[4];

        public LuaJitRng() { }
        public LuaJitRng(double seed) { RandomSeed(seed); }

        public void RandomSeed(double d)
        {
            uint r = 0x11090601u;
            for (int i = 0; i < 4; i++)
            {
                ulong m = 1UL << (int)(r & 255u);
                r >>= 8;
                d = d * 3.14159265358979323846 + 2.7182818284590452354;
                ulong bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(d));
                if (bits < m) bits += m;
                u[i] = bits;
            }
            for (int i = 0; i < 10; i++) Step();
        }

        public ulong Step()
        {
            ulong z, r = 0UL;
            z = u[0];
            z = (((z << 31) ^ z) >> 45) ^ ((z & (ulong.MaxValue << 1)) << 18);
            r ^= z; u[0] = z;

            z = u[1];
            z = (((z << 19) ^ z) >> 30) ^ ((z & (ulong.MaxValue << 6)) << 28);
            r ^= z; u[1] = z;

            z = u[2];
            z = (((z << 24) ^ z) >> 48) ^ ((z & (ulong.MaxValue << 9)) << 7);
            r ^= z; u[2] = z;

            z = u[3];
            z = (((z << 21) ^ z) >> 39) ^ ((z & (ulong.MaxValue << 17)) << 8);
            r ^= z; u[3] = z;

            return r;
        }

        public double RandomFloat()
        {
            ulong bits = (Step() & 0x000FFFFFFFFFFFFFUL) | 0x3FF0000000000000UL;
            return BitConverter.Int64BitsToDouble(unchecked((long)bits)) - 1.0;
        }

        public int RandomInt(int max)
        {
            return (int)Math.Floor(RandomFloat() * max) + 1;
        }

        public int RandomInt(int min, int max)
        {
            return (int)Math.Floor(RandomFloat() * (max - min + 1)) + min;
        }
    }

    public class PRState
    {
        public string Seed;
        public double HashedSeed;
        public Dictionary<string, double> Map;
        private readonly LuaJitRng rng = new LuaJitRng();

        public PRState(string seed, Dictionary<string, double> initialMap)
        {
            Seed = (seed ?? "").Trim().ToUpperInvariant();
            Map = initialMap != null ? new Dictionary<string, double>(initialMap) : new Dictionary<string, double>();
            // The Lua export rounds doubles. Restore the original bits for LuaJIT's randomseed.
            HashedSeed = Pseudohash(Seed);
        }

        public PRState Clone()
        {
            return new PRState(Seed, Map);
        }

        public static double Pseudohash(string str)
        {
            double num = 1.0;
            for (int i = str.Length; i >= 1; i--)
            {
                int b = (int)str[i - 1];
                double val = ((1.1239285023 / num) * b * Math.PI + Math.PI * i) % 1.0;
                if (val < 0) val += 1.0;
                num = val;
            }
            return num;
        }

        public double Pseudoseed(string key)
        {
            double cur;
            if (!Map.TryGetValue(key, out cur))
            {
                cur = Pseudohash(key + Seed);
            }
            double raw = (2.134453429141 + cur * 1.72431234) % 1.0;
            if (raw < 0) raw += 1.0;
            // The affine transform above is in [2,4), so its fractional part is
            // an exact multiple of 2^-51. Framework F13 first rounds to 15
            // significant digits, which can flip a shuffle near the midpoint.
            const long denominator = 1L << 51;
            long numerator = (long)(raw * denominator);
            decimal units = numerator * 10000000000000m / denominator;
            cur = (double)decimal.Round(units, 0, MidpointRounding.ToEven) / 10000000000000d;
            Map[key] = cur;
            return (cur + HashedSeed) / 2.0;
        }

        public double Pseudorandom(string key)
        {
            rng.RandomSeed(Pseudoseed(key));
            return rng.RandomFloat();
        }

        public double PseudorandomSeed(double numSeed)
        {
            rng.RandomSeed(numSeed);
            return rng.RandomFloat();
        }

        public T PickFromList<T>(IList<T> list, double numSeed)
        {
            rng.RandomSeed(numSeed);
            int idx = rng.RandomInt(list.Count) - 1;
            return list[idx];
        }
    }

    public class SpritePos
    {
        public int X;
        public int Y;
        public SpritePos(int x, int y) { X = x; Y = y; }
    }

    public class CenterDef
    {
        public string Key;
        public string Name;
        public string NameZh;
        public string NameEn;
        public string DescZh;
        public string Set;
        public string Kind;
        public int Order;
        public int Rarity;
        public int Cost;
        public double Weight = 1.0;
        public bool Unlocked = true;
        public bool Discovered;
        public bool Wip;
        public bool Demo;
        public bool SkipPool;
        public bool Omit;
        public bool EternalCompat;
        public bool PerishableCompat;
        public string EnhancementGate;
        public string YesPoolFlag;
        public string NoPoolFlag;
        public List<string> Requires = new List<string>();
        public int MinAnte;
        public SpritePos Pos;
        public SpritePos SoulPos;
        public Dictionary<string, object> Config = new Dictionary<string, object>();
        // Blind fields
        public bool IsBoss;
        public bool IsShowdown;
        public int BossMin = 1;
    }

    public class PlayingCardProto
    {
        public string Key;
        public string Name;
        public string Suit;
        public string Value;
        public SpritePos Pos;
    }

    public class DeckCardState
    {
        public string Suit;
        public string Value;
        public int Id;
        public int SortId;
        public string Center;
        public string Edition;
        public string Seal;
        public bool FaceDown;
        public bool Forced;
        public bool Debuffed;
    }

    public class PredictedCard
    {
        public int SlotIndex;
        public string Key;
        public string Set;
        public string NameZh;
        public string DescZh;
        public int Rarity;
        public int Cost;
        public string Edition;
        public bool Eternal;
        public bool Perishable;
        public bool Rental;
        public string Seal;
        public string Enhancement;
        public PlayingCardProto PlayingCard;
        public CenterDef Center;
        public PredictedCard SoulLegendary;
        public string TagNote;
        public string ForcedTag;
        public string EditionTag;
        public bool ChangedByLiveState;
        public string BaselineNameZh;
    }

    public class PredictedPack
    {
        public int PackIndex;
        public CenterDef PackCenter;
        public int Size;
        public int Choose;
        public DrawQueue OpeningDraw;
        public List<PredictedCard> Cards = new List<PredictedCard>();
    }

    public class SkipTagOutcome
    {
        public string BlindLabel; // "已跳待触发" / "小盲跳过" / "大盲跳过"
        public CenterDef TagDef;
        public string SummaryZh;
        public List<PredictedCard> RewardCards = new List<PredictedCard>();
        public DrawQueue OpeningDraw;
        public CenterDef RewardVoucher;
        public CenterDef RerollBoss;
    }

    public class AnteDecision
    {
        public int Ante;
        public int ShopAnte;
        public bool InShop;
        public bool HasIncomingShop;
        public int ShopSize;
        public List<PredictedCard> OnTableCards = new List<PredictedCard>();
        public List<DrawQueue> DrawQueues = new List<DrawQueue>();
        public DrawQueue ActivePackDraw;
        public OracleReport Oracle;
        public bool IsCurrentAnte;
        public CenterDef Boss;
        public CenterDef DirectorCutRerollBoss;
        public CenterDef Voucher;
        public List<CenterDef> BonusTagVouchers = new List<CenterDef>();
        public SkipTagOutcome SmallTagOutcome;
        public SkipTagOutcome BigTagOutcome;
        public string IdolTargetZh;
        public string MailTargetZh;
        public string AncientTargetZh;
        public string CastleTargetZh;
        public List<PredictedPack> OnTableBoosters = new List<PredictedPack>();
        public List<PredictedCard> ShopQueue = new List<PredictedCard>();
        public List<PredictedPack> Packs = new List<PredictedPack>();
    }

    public class OracleReport
    {
        public int ProbNormal = 1;
        public List<string> WheelSequence = new List<string>();
        public List<string> AuraSequence = new List<string>();
        public List<PredictedCard> Judgements = new List<PredictedCard>();
        public List<string> Emperors = new List<string>();
        public List<string> Priestesses = new List<string>();
        public List<PredictedCard> Wraiths = new List<PredictedCard>();
        public List<PredictedCard> Souls = new List<PredictedCard>();
        public List<string> LuckySequence = new List<string>();
        public List<string> GlassSequence = new List<string>();
        public List<string> MichelSequence = new List<string>();
    }

    public class RadarHit
    {
        public int Ante;
        public string WhereZh;
        public PredictedCard Card;
        public bool IsSoul;
    }

    public class DecisionReport
    {
        public string SourceLabel;
        public string Seed;
        public bool Seeded;
        public CenterDef Deck;
        public CenterDef Stake;
        public int StakeLevel;
        public int CurrentAnte;
        public int CurrentRound;
        public int Dollars;
        public string SceneZh;
        public int ProfileNum;
        public int UnlockedCount;
        public List<string> ActiveEffectsPills = new List<string>();
        public List<SkipTagOutcome> PendingQueuedTags = new List<SkipTagOutcome>();
        public OracleReport Oracle;
        public List<RadarHit> RadarHits = new List<RadarHit>();
        public List<AnteDecision> Antes = new List<AnteDecision>();
        public List<AnteDecision> EarlierAntes = new List<AnteDecision>();
        public List<HistoryEntry> RecentHistory = new List<HistoryEntry>();
    }

    public class HistoryEntry
    {
        public string Timestamp;
        public string Event;
        public bool Seeded;
        public string Seed;
        public string DeckNameZh;
        public string BackKey;
        public string StakeNameZh;
        public int Stake;
    }

    public class RunTelemetry
    {
        public string Source = "save.jkr";
        public bool InRun;
        public int State;
        public string Seed = "";
        public bool Seeded;
        public string BackKey = "b_red";
        public int Stake = 1;
        public int Ante = 1;
        public int WinAnte = 8;
        public int Round;
        public int Dollars = 4;
        public int ProbNormal = 1;
        public bool FirstShopBuffoon;
        public double RateJoker = 20;
        public double RateTarot = 4;
        public double RatePlanet = 4;
        public double RatePlayingCard = 0;
        public double RateSpectral = 0;
        public double RateEdition = 1;
        public int ShopMax = 2;
        public Dictionary<string, double> Pseudorandom = new Dictionary<string, double>();
        public HashSet<string> UsedJokers = new HashSet<string>();
        public List<string> OwnedJokerKeys = new List<string>();
        public List<string> OwnedConsumableKeys = new List<string>();
        public bool HasShowman;
        public HashSet<string> UsedVouchers = new HashSet<string>();
        public HashSet<string> PoolFlags = new HashSet<string>();
        public Dictionary<string, int> BossesUsed = new Dictionary<string, int>();
        public Dictionary<string, int> HandsPlayed = new Dictionary<string, int>();
        public List<string> QueuedTags = new List<string>();
        public List<string> ShopBoosterKeys = new List<string>();
        public List<string> ShopJokerKeys = new List<string>();
        public List<PredictedCard> ShopCards = new List<PredictedCard>();
        public List<string> ShopVoucherKeys = new List<string>();
        public int HandSize = -1;
        public int TempHandSize;
        public bool BlindDisabled;
        public List<int> DrawOrder;
        public List<int> HandOrder;
        public bool InHandPack { get { return State == 9 || State == 15; } }
        public string BlindOn;
        public int BlindAnte;
        public string SmallState;
        public string BigState;
        public string BossState;
        public bool BossBeforeShop
        {
            get
            {
                // Cashing out the Boss already advanced the ante and drew the next voucher.
                if (State == 5 || State == 8 || BossState == "Defeated") return false;
                return BossState == "Select" || BossState == "Current" || BlindOn == "Boss"
                    || BigState == "Skipped";
            }
        }
        public int ShopAnte
        {
            get
            {
                // The ante counter changes a few frames before ROUND_EVAL.
                return BossBeforeShop && (BlindAnte <= 0 || Ante <= BlindAnte) ? Ante + 1 : Ante;
            }
        }

        public int UpcomingPackCount
        {
            get
            {
                // The shop after a Boss opens the next ante. Each other played
                // blind supplies one more pair. In-shop packs are already on the table.
                if (BossBeforeShop || BossState == "Defeated") return 6;
                int visits = State == 8 ? 1 : 0;
                if (SmallState != "Defeated" && SmallState != "Skipped" && SmallState != "Hide" && BlindOn != "Big") visits++;
                if (BigState != "Defeated" && BigState != "Skipped" && BigState != "Hide") visits++;
                return 2 * visits;
            }
        }
        public string CurrentBoss;
        public string CurrentVoucher;
        public string CurrentSmallTag;
        public string CurrentBigTag;
        public string OrbitalSmall;
        public string OrbitalBig;
        public string AncientSuit;
        public string IdolRank;
        public string IdolSuit;
        public string MailRank;
        public string CastleSuit;
        public List<DeckCardState> Deck = new List<DeckCardState>();
    }

    public class GameDatabase
    {
        public string Version = "1.0.1o-FULL";
        public Dictionary<string, CenterDef> Centers = new Dictionary<string, CenterDef>();
        public Dictionary<string, CenterDef> Blinds = new Dictionary<string, CenterDef>();
        public Dictionary<string, CenterDef> Tags = new Dictionary<string, CenterDef>();
        public Dictionary<string, CenterDef> Stakes = new Dictionary<string, CenterDef>();
        public Dictionary<string, CenterDef> Seals = new Dictionary<string, CenterDef>();
        public Dictionary<string, PlayingCardProto> Cards = new Dictionary<string, PlayingCardProto>();
        public Dictionary<string, string> PokerHandsZh = new Dictionary<string, string>();
        public Dictionary<string, string> DeckNameToKey = new Dictionary<string, string>();
        public Dictionary<string, int> StakeNameToNum = new Dictionary<string, int>();

        public List<string> SortedCardKeys = new List<string>();
        public Dictionary<int, List<CenterDef>> JokerRarityPools = new Dictionary<int, List<CenterDef>>();
        public Dictionary<string, List<CenterDef>> SetPools = new Dictionary<string, List<CenterDef>>();

        public static GameDatabase LoadFromJson(string json)
        {
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            var root = ser.Deserialize<Dictionary<string, object>>(json);
            var db = new GameDatabase();
            db.Version = GetStr(root, "version", "1.0.1o-FULL");

            ParseCentersDict(GetDict(root, "centers"), db.Centers, null);
            ParseCentersDict(GetDict(root, "blinds"), db.Blinds, "Blind");
            ParseCentersDict(GetDict(root, "tags"), db.Tags, "Tag");
            ParseCentersDict(GetDict(root, "stakes"), db.Stakes, "Stake");
            ParseCentersDict(GetDict(root, "seals"), db.Seals, "Seal");

            var cardsDict = GetDict(root, "cards");
            if (cardsDict != null)
            {
                foreach (var kv in cardsDict)
                {
                    var d = kv.Value as Dictionary<string, object>;
                    if (d == null) continue;
                    var pc = new PlayingCardProto();
                    pc.Key = kv.Key;
                    pc.Name = GetStr(d, "name", kv.Key);
                    pc.Suit = GetStr(d, "suit", "Spades");
                    pc.Value = GetStr(d, "value", "Ace");
                    pc.Pos = ParsePos(GetDict(d, "pos"));
                    db.Cards[kv.Key] = pc;
                }
            }
            db.SortedCardKeys = db.Cards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

            var ph = GetDict(root, "poker_hands_zh");
            if (ph != null)
            {
                foreach (var kv in ph)
                    if (kv.Value != null) db.PokerHandsZh[kv.Key] = kv.Value.ToString();
            }

            foreach (var c in db.Centers.Values)
            {
                if (c.Set == "Back")
                {
                    if (!string.IsNullOrEmpty(c.NameZh)) db.DeckNameToKey[c.NameZh] = c.Key;
                    if (!string.IsNullOrEmpty(c.NameEn)) db.DeckNameToKey[c.NameEn] = c.Key;
                    if (!string.IsNullOrEmpty(c.Name)) db.DeckNameToKey[c.Name] = c.Key;
                }
            }
            foreach (var s in db.Stakes.Values)
            {
                int lv = s.Order > 0 ? s.Order : 1;
                if (!string.IsNullOrEmpty(s.NameZh)) db.StakeNameToNum[s.NameZh] = lv;
                if (!string.IsNullOrEmpty(s.NameEn)) db.StakeNameToNum[s.NameEn] = lv;
                if (!string.IsNullOrEmpty(s.Name)) db.StakeNameToNum[s.Name] = lv;
            }

            db.BuildPools();
            return db;
        }

        private void BuildPools()
        {
            for (int r = 1; r <= 4; r++) JokerRarityPools[r] = new List<CenterDef>();
            string[] setNames = new[] { "Joker", "Tarot", "Planet", "Spectral", "Voucher", "Booster", "Enhanced", "Back", "Tag" };
            foreach (var sn in setNames) SetPools[sn] = new List<CenterDef>();

            foreach (var c in Centers.Values)
            {
                if (c.Set == "Joker")
                {
                    SetPools["Joker"].Add(c);
                    if (!c.Wip && !c.Demo && JokerRarityPools.ContainsKey(c.Rarity))
                        JokerRarityPools[c.Rarity].Add(c);
                }
                else if (!c.Wip && !c.SkipPool && !c.Omit && c.Set != null && SetPools.ContainsKey(c.Set))
                {
                    SetPools[c.Set].Add(c);
                }
            }
            foreach (var t in Tags.Values)
            {
                if (!t.Wip && !t.Demo) SetPools["Tag"].Add(t);
            }

            foreach (var sn in setNames)
                SetPools[sn] = SetPools[sn].OrderBy(x => x.Order).ToList();
            for (int r = 1; r <= 4; r++)
                JokerRarityPools[r] = JokerRarityPools[r].OrderBy(x => x.Order).ToList();
        }

        private static void ParseCentersDict(Dictionary<string, object> src, Dictionary<string, CenterDef> dst, string defaultSet)
        {
            if (src == null) return;
            foreach (var kv in src)
            {
                var d = kv.Value as Dictionary<string, object>;
                if (d == null) continue;
                var c = new CenterDef();
                c.Key = kv.Key;
                c.Name = GetStr(d, "name", kv.Key);
                c.NameZh = GetStr(d, "name_zh", c.Name);
                c.NameEn = GetStr(d, "name_en", c.Name);
                c.DescZh = GetStr(d, "desc_zh", "");
                c.Set = GetStr(d, "set", defaultSet);
                c.Kind = GetStr(d, "kind", "");
                c.Order = GetInt(d, "order", GetInt(d, "stake_level", 0));
                c.Rarity = GetInt(d, "rarity", 0);
                c.Cost = GetInt(d, "cost", 0);
                c.Weight = GetDouble(d, "weight", 1.0);
                c.Unlocked = GetBool(d, "unlocked", true);
                c.Discovered = GetBool(d, "discovered", false);
                c.Wip = GetBool(d, "wip", false);
                c.Demo = GetBool(d, "demo", false);
                c.SkipPool = GetBool(d, "skip_pool", false);
                c.Omit = GetBool(d, "omit", false);
                c.EternalCompat = GetBool(d, "eternal_compat", false);
                c.PerishableCompat = GetBool(d, "perishable_compat", false);
                c.EnhancementGate = GetStr(d, "enhancement_gate", null);
                c.YesPoolFlag = GetStr(d, "yes_pool_flag", null);
                c.NoPoolFlag = GetStr(d, "no_pool_flag", null);
                c.MinAnte = GetInt(d, "min_ante", 0);
                c.Pos = ParsePos(GetDict(d, "pos"));
                c.SoulPos = ParsePos(GetDict(d, "soul_pos"));

                object reqObj;
                if (d.TryGetValue("requires", out reqObj) && reqObj != null)
                {
                    if (reqObj is string) c.Requires.Add((string)reqObj);
                    else if (reqObj is IEnumerable)
                    {
                        foreach (var item in (IEnumerable)reqObj)
                            if (item != null) c.Requires.Add(item.ToString());
                    }
                }

                var cfg = GetDict(d, "config");
                if (cfg != null) c.Config = cfg;
                if (c.Set == "Voucher" && c.DescZh.Contains("#1#"))
                {
                    double extra = GetDouble(cfg, "extra_disp", GetDouble(cfg, "extra", 1));
                    if (c.Key == "v_seed_money" || c.Key == "v_money_tree") extra /= 5;
                    c.DescZh = c.DescZh.Replace("#1#", extra.ToString(CultureInfo.InvariantCulture));
                }

                var boss = GetDict(d, "boss");
                if (boss != null)
                {
                    c.IsBoss = true;
                    c.IsShowdown = GetBool(boss, "showdown", false);
                    c.BossMin = GetInt(boss, "min", 1);
                }

                dst[kv.Key] = c;
            }
        }

        private static SpritePos ParsePos(Dictionary<string, object> d)
        {
            if (d == null) return null;
            return new SpritePos(GetInt(d, "x", 0), GetInt(d, "y", 0));
        }

        public static Dictionary<string, object> GetDict(Dictionary<string, object> d, string k)
        {
            if (d == null) return null;
            object v;
            return d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }

        public static string GetStr(Dictionary<string, object> d, string k, string defVal)
        {
            if (d == null) return defVal;
            object v;
            return (d.TryGetValue(k, out v) && v != null) ? v.ToString() : defVal;
        }

        public static int GetInt(Dictionary<string, object> d, string k, int defVal)
        {
            if (d == null) return defVal;
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return defVal;
            int res;
            return int.TryParse(v.ToString(), out res) ? res : defVal;
        }

        public static double GetDouble(Dictionary<string, object> d, string k, double defVal)
        {
            if (d == null) return defVal;
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return defVal;
            double res;
            if (v is double) return (double)v;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out res) ? res : defVal;
        }

        public static bool GetBool(Dictionary<string, object> d, string k, bool defVal)
        {
            if (d == null) return defVal;
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return defVal;
            if (v is bool) return (bool)v;
            bool res;
            return bool.TryParse(v.ToString(), out res) ? res : defVal;
        }
    }

    public static class LocalStateReader
    {
        public static Dictionary<string, object> ParseJkrFile(string path)
        {
            if (!File.Exists(path)) return null;
            byte[] raw = File.ReadAllBytes(path);
            string lua;
            if (raw.Length >= 7 && Encoding.ASCII.GetString(raw, 0, 7) == "return ")
                lua = Encoding.UTF8.GetString(raw);
            else try
            {
                using (var ms = new MemoryStream(raw))
                using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (var sr = new StreamReader(ds, Encoding.UTF8))
                {
                    lua = sr.ReadToEnd();
                }
            }
            catch (InvalidDataException)
            {
                return null;
            }
            if (!lua.StartsWith("return ")) return null;
            int idx = 7;
            try { return ParseLuaValue(lua, ref idx) as Dictionary<string, object>; }
            catch (InvalidDataException) { return null; }
        }

        private static void SkipWS(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\n' || s[i] == '\r' || s[i] == '\t')) i++;
        }

        private static object ParseLuaValue(string s, ref int i)
        {
            SkipWS(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseLuaTable(s, ref i);
            if (c == '"' || c == '\'') return ParseLuaStr(s, ref i);
            if (i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
            if (i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return false; }
            if (i + 3 <= s.Length && s.Substring(i, 3) == "nil") { i += 3; return null; }

            int start = i;
            while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']') i++;
            string numStr = s.Substring(start, i - start).Trim();
            double d;
            if (double.TryParse(numStr, NumberStyles.Any, CultureInfo.InvariantCulture, out d))
                return d;
            return numStr;
        }

        private static string ParseLuaStr(string s, ref int i)
        {
            char q = s[i++];
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != q)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char esc = s[i + 1];
                    sb.Append(esc == 'n' ? '\n' : esc == 'r' ? '\r' : esc == 't' ? '\t' : esc);
                    i += 2;
                }
                else sb.Append(s[i++]);
            }
            if (i < s.Length) i++;
            return sb.ToString();
        }

        private static Dictionary<string, object> ParseLuaTable(string s, ref int i)
        {
            i++; // {
            var dict = new Dictionary<string, object>();
            int autoIdx = 1;
            while (i < s.Length)
            {
                SkipWS(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == '}') { i++; return dict; }
                int start = i;
                if (s[i] == '[')
                {
                    i++;
                    object k = ParseLuaValue(s, ref i);
                    SkipWS(s, ref i);
                    if (i < s.Length && s[i] == ']') i++;
                    SkipWS(s, ref i);
                    if (i < s.Length && s[i] == '=') i++;
                    object v = ParseLuaValue(s, ref i);
                    if (k != null) dict[k.ToString()] = v;
                }
                else
                {
                    object v = ParseLuaValue(s, ref i);
                    dict[(autoIdx++).ToString()] = v;
                }
                SkipWS(s, ref i);
                if (i < s.Length && s[i] == ',') i++;
                if (i == start) throw new InvalidDataException("无法解析存档表");
            }
            throw new InvalidDataException("存档表尚未写完");
        }

        private static List<object> AsObjectList(object val)
        {
            var res = new List<object>();
            if (val == null) return res;
            if (val is ArrayList)
            {
                foreach (var x in (ArrayList)val) res.Add(x);
                return res;
            }
            if (val is object[])
            {
                res.AddRange((object[])val);
                return res;
            }
            var dict = val as Dictionary<string, object>;
            if (dict != null && dict.Count > 0)
            {
                var pairs = new List<KeyValuePair<int, object>>();
                foreach (var kv in dict)
                {
                    int kInt;
                    if (int.TryParse(kv.Key, out kInt))
                        pairs.Add(new KeyValuePair<int, object>(kInt, kv.Value));
                }
                foreach (var kv in pairs.OrderBy(p => p.Key))
                    res.Add(kv.Value);
            }
            return res;
        }

        private static List<string> AsStringList(object val)
        {
            var list = new List<string>();
            foreach (var o in AsObjectList(val))
                if (o != null) list.Add(o.ToString());
            return list;
        }

        private static readonly object FileCacheLock = new object();
        private static readonly Dictionary<string, Tuple<string, int>> SettingsCache =
            new Dictionary<string, Tuple<string, int>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Tuple<string, HashSet<string>, HashSet<string>>> MetaCache =
            new Dictionary<string, Tuple<string, HashSet<string>, HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Tuple<string, DateTime, List<HistoryEntry>>> HistoryCache =
            new Dictionary<string, Tuple<string, DateTime, List<HistoryEntry>>>(StringComparer.OrdinalIgnoreCase);

        private static string GetFileStamp(string path, out DateTime mtimeUtc)
        {
            if (!File.Exists(path))
            {
                mtimeUtc = DateTime.MinValue;
                return null;
            }
            var fi = new FileInfo(path);
            mtimeUtc = fi.LastWriteTimeUtc;
            return fi.LastWriteTimeUtc.Ticks.ToString() + ":" + fi.Length.ToString();
        }

        public static void LoadLocalTelemetry(
            string appDataDir,
            GameDatabase db,
            out int profileNum,
            out HashSet<string> unlocked,
            out HashSet<string> discovered,
            out RunTelemetry activeRun,
            out List<HistoryEntry> history)
        {
            profileNum = 1;
            unlocked = new HashSet<string>();
            discovered = new HashSet<string>();
            activeRun = null;
            history = new List<HistoryEntry>();

            string settingsPath = Path.Combine(appDataDir, "settings.jkr");
            DateTime settingsTime;
            string settingsStamp = GetFileStamp(settingsPath, out settingsTime);
            if (settingsStamp != null)
            {
                Tuple<string, int> cachedSet = null;
                lock (FileCacheLock) SettingsCache.TryGetValue(settingsPath, out cachedSet);
                if (cachedSet != null && cachedSet.Item1 == settingsStamp)
                {
                    profileNum = cachedSet.Item2;
                }
                else
                {
                    var settings = ParseJkrFile(settingsPath);
                    if (settings != null)
                        profileNum = GameDatabase.GetInt(settings, "profile", 1);
                    lock (FileCacheLock) SettingsCache[settingsPath] = Tuple.Create(settingsStamp, profileNum);
                }
            }

            string profileDir = Path.Combine(appDataDir, profileNum.ToString());
            string metaPath = Path.Combine(profileDir, "meta.jkr");
            DateTime metaTime;
            string metaStamp = GetFileStamp(metaPath, out metaTime);
            if (metaStamp != null)
            {
                Tuple<string, HashSet<string>, HashSet<string>> cachedMeta = null;
                lock (FileCacheLock) MetaCache.TryGetValue(metaPath, out cachedMeta);
                if (cachedMeta != null && cachedMeta.Item1 == metaStamp)
                {
                    unlocked = new HashSet<string>(cachedMeta.Item2);
                    discovered = new HashSet<string>(cachedMeta.Item3);
                }
                else
                {
                    var meta = ParseJkrFile(metaPath);
                    if (meta != null)
                    {
                        var uDict = GameDatabase.GetDict(meta, "unlocked");
                        if (uDict != null)
                            foreach (var kv in uDict)
                                if (kv.Value is bool && (bool)kv.Value) unlocked.Add(kv.Key);
                        var dDict = GameDatabase.GetDict(meta, "discovered");
                        if (dDict != null)
                            foreach (var kv in dDict)
                                if (kv.Value is bool && (bool)kv.Value) discovered.Add(kv.Key);
                    }
                    lock (FileCacheLock)
                        MetaCache[metaPath] = Tuple.Create(metaStamp, new HashSet<string>(unlocked), new HashSet<string>(discovered));
                }
            }

            string histPath = Path.Combine(appDataDir, "seed_history.txt");
            DateTime histTime;
            string histStamp = GetFileStamp(histPath, out histTime);
            if (histStamp != null)
            {
                Tuple<string, DateTime, List<HistoryEntry>> cachedHist = null;
                lock (FileCacheLock) HistoryCache.TryGetValue(histPath, out cachedHist);
                if (cachedHist != null && cachedHist.Item1 == histStamp)
                {
                    histTime = cachedHist.Item2;
                    history = new List<HistoryEntry>(cachedHist.Item3);
                }
                else
                {
                    foreach (string line in File.ReadAllLines(histPath, Encoding.UTF8))
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        var mSeed = Regex.Match(line, @"种子:\s*([A-Za-z0-9]+)\s*(?:\(([^)]+)\))?");
                        if (!mSeed.Success) continue;
                        var mTs = Regex.Match(line, @"^\[([^\]]+)\]\s*\[([^\]]+)\]");
                        var mDeck = Regex.Match(line, @"牌组:\s*([^|]+)");
                        var mStake = Regex.Match(line, @"赌注:\s*([^|]+)");
                        string dName = mDeck.Success ? mDeck.Groups[1].Value.Trim() : "红色牌组";
                        string sName = mStake.Success ? mStake.Groups[1].Value.Trim() : "白注";
                        string bk;
                        if (!db.DeckNameToKey.TryGetValue(dName, out bk)) bk = "b_red";
                        int sk;
                        if (!db.StakeNameToNum.TryGetValue(sName, out sk)) sk = 1;
                        history.Add(new HistoryEntry
                        {
                            Timestamp = mTs.Success ? mTs.Groups[1].Value : "",
                            Event = mTs.Groups[2].Value.Trim(),
                            Seeded = mSeed.Groups[2].Value.Contains("指定"),
                            Seed = mSeed.Groups[1].Value.ToUpperInvariant(),
                            DeckNameZh = dName,
                            BackKey = bk,
                            StakeNameZh = sName,
                            Stake = sk
                        });
                    }
                    history.Reverse();
                    lock (FileCacheLock)
                        HistoryCache[histPath] = Tuple.Create(histStamp, histTime, new List<HistoryEntry>(history));
                }
            }

            string livePath = Path.Combine(appDataDir, "live_state.json");
            DateTime liveTime = DateTime.MinValue;
            RunTelemetry liveRun = null;
            bool ended = false;
            if (File.Exists(livePath))
            {
                try
                {
                    liveTime = File.GetLastWriteTimeUtc(livePath);
                    var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var d = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(livePath, Encoding.UTF8));
                    if (d != null && d.ContainsKey("in_run") && d["in_run"] is bool)
                        ended = !(bool)d["in_run"] || GameDatabase.GetInt(d, "state", 0) == 4;
                    if (!ended && GameDatabase.GetBool(d, "in_run", false) &&
                        !string.IsNullOrWhiteSpace(GameDatabase.GetStr(d, "seed", null)))
                        liveRun = ParseLiveJsonDict(d, db);
                }
                catch { }
            }

            string savePath = Path.Combine(profileDir, "save.jkr");
            DateTime saveTime = DateTime.MinValue;
            RunTelemetry saveRun = null;
            if (File.Exists(savePath))
            {
                saveTime = File.GetLastWriteTimeUtc(savePath);
                // Fast path: when live_state.json is valid, newer-or-equal, and already contains
                // modern blind telemetry (v1.3+), skip decompressing and parsing save.jkr.
                bool liveIsAuthoritative =
                    (ended && liveTime >= saveTime) ||
                    (liveRun != null && liveTime >= saveTime && (liveRun.BlindOn != null || liveRun.BossState != null));
                if (!liveIsAuthoritative)
                {
                    try
                    {
                        var st = ParseJkrFile(savePath);
                        saveRun = ParseSaveJkrDict(st, db);
                    }
                    catch { }
                }
            }

            // Only valid snapshots compete. A failed write must not hide a working fallback.
            if (liveRun == null && !ended) liveTime = DateTime.MinValue;
            if (saveRun == null) saveTime = DateTime.MinValue;
            if (history.Count > 0 && histTime > liveTime && histTime > saveTime)
            {
                var h = history[0];
                if (h.Event == "失败结算" || h.Event == "无尽结束") return;
                if (h.Event == "开局")
                {
                    activeRun = new RunTelemetry
                    {
                        Source = "seed_history.txt", InRun = true, Seed = h.Seed,
                        Seeded = h.Seeded, BackKey = h.BackKey, Stake = h.Stake
                    };
                    return;
                }
            }
            // Save and JSON are often written milliseconds apart. Never subtract from MinValue.
            if (ended && liveTime >= saveTime) return;
            if (liveRun != null && (saveRun == null || liveTime >= saveTime ||
                (liveRun.Seed == saveRun.Seed && saveTime - liveTime <= TimeSpan.FromSeconds(2))))
            {
                activeRun = liveRun;
                // Older SeedHistory snapshots did not export the blind sequence.
                if (saveRun != null && liveRun.BlindOn == null && liveRun.BossState == null &&
                    liveRun.Seed == saveRun.Seed && liveRun.Ante == saveRun.Ante &&
                    liveRun.Round == saveRun.Round && liveRun.State == saveRun.State &&
                    liveRun.QueuedTags.SequenceEqual(saveRun.QueuedTags))
                {
                    liveRun.BlindOn = saveRun.BlindOn;
                    liveRun.BlindAnte = saveRun.BlindAnte;
                    liveRun.SmallState = saveRun.SmallState;
                    liveRun.BigState = saveRun.BigState;
                    liveRun.BossState = saveRun.BossState;
                    liveRun.TempHandSize = saveRun.TempHandSize;
                    liveRun.BlindDisabled = saveRun.BlindDisabled;
                    if (liveRun.HandSize < 0) liveRun.HandSize = saveRun.HandSize;
                    if (liveRun.DrawOrder == null && liveRun.Deck.Select(c => c.SortId).OrderBy(id => id)
                        .SequenceEqual(saveRun.Deck.Select(c => c.SortId)))
                    {
                        liveRun.DrawOrder = saveRun.DrawOrder;
                        liveRun.HandOrder = saveRun.HandOrder;
                    }
                }
            }
            else
                activeRun = saveRun;
        }

        private static void ReadBlinds(RunTelemetry r, Dictionary<string, object> source, string blindOn)
        {
            var states = GameDatabase.GetDict(source, "blind_states");
            r.BlindOn = blindOn;
            r.BlindAnte = GameDatabase.GetInt(source, "blind_ante", 0);
            r.TempHandSize = GameDatabase.GetInt(source, "temp_handsize", 0);
            r.SmallState = GameDatabase.GetStr(states, "Small", null);
            r.BigState = GameDatabase.GetStr(states, "Big", null);
            r.BossState = GameDatabase.GetStr(states, "Boss", null);
        }

        private static void ReadRoundTargets(RunTelemetry r, Dictionary<string, object> round)
        {
            var voucher = GameDatabase.GetDict(round, "voucher");
            r.CurrentVoucher = voucher == null ? GameDatabase.GetStr(round, "voucher", null)
                : GameDatabase.GetStr(voucher, "1", null);
            var idol = GameDatabase.GetDict(round, "idol_card");
            r.IdolRank = GameDatabase.GetStr(idol, "rank", null);
            r.IdolSuit = GameDatabase.GetStr(idol, "suit", null);
            r.MailRank = GameDatabase.GetStr(GameDatabase.GetDict(round, "mail_card"), "rank", null);
            r.CastleSuit = GameDatabase.GetStr(GameDatabase.GetDict(round, "castle_card"), "suit", null);
            r.AncientSuit = GameDatabase.GetStr(round, "ancient_suit",
                GameDatabase.GetStr(GameDatabase.GetDict(round, "ancient_card"), "suit", null));
        }

        private static RunTelemetry ParseLiveJsonDict(Dictionary<string, object> d, GameDatabase db)
        {
            var r = new RunTelemetry();
            r.Source = "live_state.json";
            r.InRun = true;
            r.State = GameDatabase.GetInt(d, "state", 7);
            r.Seed = GameDatabase.GetStr(d, "seed", "").ToUpperInvariant();
            r.Seeded = GameDatabase.GetBool(d, "seeded", false);
            r.BackKey = GameDatabase.GetStr(d, "back_key", "b_red");
            r.Stake = GameDatabase.GetInt(d, "stake", 1);
            r.Ante = GameDatabase.GetInt(d, "ante", 1);
            r.WinAnte = GameDatabase.GetInt(d, "win_ante", 8);
            r.Round = GameDatabase.GetInt(d, "round", 0);
            r.Dollars = GameDatabase.GetInt(d, "dollars", 4);
            r.ProbNormal = GameDatabase.GetInt(d, "probabilities_normal", 1);
            r.FirstShopBuffoon = GameDatabase.GetBool(d, "first_shop_buffoon", false);
            r.HandSize = GameDatabase.GetInt(d, "hand_size", -1);
            r.BlindDisabled = GameDatabase.GetBool(d, "blind_disabled", false);
            object order;
            if (d.TryGetValue("draw_order", out order)) r.DrawOrder = AsObjectList(order).Select(Convert.ToInt32).ToList();
            if (d.TryGetValue("hand_order", out order)) r.HandOrder = AsObjectList(order).Select(Convert.ToInt32).ToList();

            var rates = GameDatabase.GetDict(d, "rates");
            if (rates != null)
            {
                r.RateJoker = GameDatabase.GetDouble(rates, "joker", 20);
                r.RateTarot = GameDatabase.GetDouble(rates, "tarot", 4);
                r.RatePlanet = GameDatabase.GetDouble(rates, "planet", 4);
                r.RatePlayingCard = GameDatabase.GetDouble(rates, "playing_card", 0);
                r.RateSpectral = GameDatabase.GetDouble(rates, "spectral", 0);
                r.RateEdition = GameDatabase.GetDouble(rates, "edition", 1);
                r.ShopMax = Math.Max(1, GameDatabase.GetInt(rates, "shop_max", 2));
            }

            var pr = GameDatabase.GetDict(d, "pseudorandom");
            if (pr != null)
            {
                foreach (var kv in pr)
                {
                    double val;
                    if (kv.Value != null && double.TryParse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                        r.Pseudorandom[kv.Key] = val;
                }
            }

            object ujObj;
            if (d.TryGetValue("used_jokers", out ujObj))
                foreach (var s in AsStringList(ujObj)) r.UsedJokers.Add(s);

            r.HasShowman = GameDatabase.GetBool(d, "has_showman", false);

            object uvObj;
            if (d.TryGetValue("used_vouchers", out uvObj))
                foreach (var s in AsStringList(uvObj)) r.UsedVouchers.Add(s);

            object pfObj;
            if (d.TryGetValue("pool_flags", out pfObj))
                foreach (var s in AsStringList(pfObj)) r.PoolFlags.Add(s);

            var bu = GameDatabase.GetDict(d, "bosses_used");
            if (bu != null)
                foreach (var kv in bu)
                    r.BossesUsed[kv.Key] = GameDatabase.GetInt(bu, kv.Key, 0);

            var hp = GameDatabase.GetDict(d, "hands_played");
            if (hp != null)
                foreach (var kv in hp)
                    r.HandsPlayed[kv.Key] = GameDatabase.GetInt(hp, kv.Key, 0);

            object qtObj;
            if (d.TryGetValue("queued_tags", out qtObj))
                r.QueuedTags = AsStringList(qtObj);

            var cr = GameDatabase.GetDict(d, "current_round");
            if (cr != null)
            {
                r.CurrentBoss = GameDatabase.GetStr(cr, "boss", null);
                ReadBlinds(r, cr, GameDatabase.GetStr(cr, "blind_on", null));
                r.CurrentSmallTag = GameDatabase.GetStr(cr, "small_tag", null);
                r.CurrentBigTag = GameDatabase.GetStr(cr, "big_tag", null);
                r.OrbitalSmall = GameDatabase.GetStr(cr, "orbital_small", null);
                r.OrbitalBig = GameDatabase.GetStr(cr, "orbital_big", null);
                ReadRoundTargets(r, cr);
            }

            object jokersObj;
            if (d.TryGetValue("jokers", out jokersObj))
                foreach (var o in AsObjectList(jokersObj))
                {
                    var jd = o as Dictionary<string, object>;
                    string k = GameDatabase.GetStr(jd, "key", "");
                    if (!string.IsNullOrEmpty(k)) r.OwnedJokerKeys.Add(k);
                }

            object consObj;
            if (d.TryGetValue("consumables", out consObj))
                foreach (var o in AsObjectList(consObj))
                {
                    var cd = o as Dictionary<string, object>;
                    string k = GameDatabase.GetStr(cd, "key", "");
                    if (!string.IsNullOrEmpty(k)) r.OwnedConsumableKeys.Add(k);
                }

            var shop = GameDatabase.GetDict(d, "shop");
            if (shop != null)
            {
                object vouchers;
                if (shop.TryGetValue("vouchers", out vouchers))
                    foreach (var item in AsObjectList(vouchers))
                    {
                        string key = GameDatabase.GetStr(item as Dictionary<string, object>, "key", null);
                        if (!string.IsNullOrEmpty(key)) r.ShopVoucherKeys.Add(key);
                    }
                object sbObj;
                if (shop.TryGetValue("boosters", out sbObj))
                    foreach (var o in AsObjectList(sbObj))
                    {
                        var bd = o as Dictionary<string, object>;
                        string k = GameDatabase.GetStr(bd, "key", "");
                        if (!string.IsNullOrEmpty(k)) r.ShopBoosterKeys.Add(k);
                    }
                object sjObj;
                if (shop.TryGetValue("jokers", out sjObj))
                    foreach (var o in AsObjectList(sjObj))
                    {
                        var sd = o as Dictionary<string, object>;
                        string k = GameDatabase.GetStr(sd, "key", "");
                        if (!string.IsNullOrEmpty(k)) AddShopOffer(r, db, k, sd, true);
                    }
            }

            object deckObj;
            if (d.TryGetValue("deck", out deckObj))
            {
                foreach (var o in AsObjectList(deckObj))
                {
                    var cd = o as Dictionary<string, object>;
                    if (cd == null) continue;
                    r.Deck.Add(new DeckCardState
                    {
                        Suit = GameDatabase.GetStr(cd, "suit", "Spades"),
                        Value = GameDatabase.GetStr(cd, "value", "Ace"),
                        Id = GameDatabase.GetInt(cd, "id", 14),
                        SortId = GameDatabase.GetInt(cd, "sort_id", 1),
                        Center = GameDatabase.GetStr(cd, "center", "c_base"),
                        Edition = GameDatabase.GetStr(cd, "edition", null),
                        FaceDown = GameDatabase.GetBool(cd, "face_down", false),
                        Forced = GameDatabase.GetBool(cd, "forced", false),
                        Debuffed = GameDatabase.GetBool(cd, "debuff", false),
                        Seal = GameDatabase.GetStr(cd, "seal", null)
                    });
                }
            }
            return r;
        }

        private static RunTelemetry ParseSaveJkrDict(Dictionary<string, object> st, GameDatabase db)
        {
            if (st == null) return null;
            var g = GameDatabase.GetDict(st, "GAME");
            var pr = GameDatabase.GetDict(g, "pseudorandom");
            string seed = GameDatabase.GetStr(pr, "seed", null);
            if (string.IsNullOrEmpty(seed)) return null;

            var r = new RunTelemetry();
            r.Source = "save.jkr";
            r.InRun = true;
            r.State = GameDatabase.GetInt(st, "STATE", 7);
            r.Seed = seed.ToUpperInvariant();
            r.Seeded = GameDatabase.GetBool(g, "seeded", false);

            var back = GameDatabase.GetDict(st, "BACK");
            string backKey = GameDatabase.GetStr(back, "key", null);
            if (string.IsNullOrEmpty(backKey))
            {
                string bName = GameDatabase.GetStr(back, "name", "");
                if (!db.DeckNameToKey.TryGetValue(bName, out backKey)) backKey = "b_red";
            }
            r.BackKey = backKey;
            r.Stake = GameDatabase.GetInt(g, "stake", 1);

            var rr = GameDatabase.GetDict(g, "round_resets");
            r.Ante = GameDatabase.GetInt(rr, "ante", 1);
            r.WinAnte = GameDatabase.GetInt(g, "win_ante", 8);
            r.Round = GameDatabase.GetInt(g, "round", 0);
            r.Dollars = GameDatabase.GetInt(g, "dollars", 4);
            r.ProbNormal = GameDatabase.GetInt(GameDatabase.GetDict(g, "probabilities"), "normal", 1);
            r.FirstShopBuffoon = GameDatabase.GetBool(g, "first_shop_buffoon", false);
            r.BlindDisabled = GameDatabase.GetBool(GameDatabase.GetDict(st, "BLIND"), "disabled", false);

            r.RateJoker = GameDatabase.GetDouble(g, "joker_rate", 20);
            r.RateTarot = GameDatabase.GetDouble(g, "tarot_rate", 4);
            r.RatePlanet = GameDatabase.GetDouble(g, "planet_rate", 4);
            r.RatePlayingCard = GameDatabase.GetDouble(g, "playing_card_rate", 0);
            r.RateSpectral = GameDatabase.GetDouble(g, "spectral_rate", 0);
            r.RateEdition = GameDatabase.GetDouble(g, "edition_rate", 1);
            r.ShopMax = Math.Max(1, GameDatabase.GetInt(GameDatabase.GetDict(g, "shop"), "joker_max", 2));

            foreach (var kv in pr)
            {
                if (kv.Value is double) r.Pseudorandom[kv.Key] = (double)kv.Value;
            }

            var uj = GameDatabase.GetDict(g, "used_jokers");
            if (uj != null)
                foreach (var kv in uj)
                    if (kv.Value is bool && (bool)kv.Value) r.UsedJokers.Add(kv.Key);

            var uv = GameDatabase.GetDict(g, "used_vouchers");
            if (uv != null)
                foreach (var kv in uv)
                    if (kv.Value is bool && (bool)kv.Value) r.UsedVouchers.Add(kv.Key);

            var pf = GameDatabase.GetDict(g, "pool_flags");
            if (pf != null)
                foreach (var kv in pf)
                    if (kv.Value is bool && (bool)kv.Value) r.PoolFlags.Add(kv.Key);

            var bu = GameDatabase.GetDict(g, "bosses_used");
            if (bu != null)
                foreach (var kv in bu)
                    r.BossesUsed[kv.Key] = GameDatabase.GetInt(bu, kv.Key, 0);

            var hands = GameDatabase.GetDict(g, "hands");
            if (hands != null)
                foreach (var kv in hands)
                {
                    var hd = kv.Value as Dictionary<string, object>;
                    int pl = GameDatabase.GetInt(hd, "played", 0);
                    if (pl > 0) r.HandsPlayed[kv.Key] = pl;
                }

            var tags = GameDatabase.GetDict(st, "tags") ?? GameDatabase.GetDict(g, "tags");
            if (tags != null)
                foreach (var o in AsObjectList(tags))
                {
                    var td = o as Dictionary<string, object>;
                    if (GameDatabase.GetBool(td, "triggered", false)) continue;
                    string tk = GameDatabase.GetStr(td, "key", "");
                    if (!string.IsNullOrEmpty(tk)) r.QueuedTags.Add(tk);
                }

            var bc = GameDatabase.GetDict(rr, "blind_choices");
            var bt = GameDatabase.GetDict(rr, "blind_tags");
            var cr = GameDatabase.GetDict(g, "current_round");
            r.CurrentBoss = GameDatabase.GetStr(bc, "Boss", null);
            ReadBlinds(r, rr, GameDatabase.GetStr(g, "blind_on_deck", null));
            r.CurrentSmallTag = GameDatabase.GetStr(bt, "Small", null);
            r.CurrentBigTag = GameDatabase.GetStr(bt, "Big", null);
            ReadRoundTargets(r, cr);

            var ca = GameDatabase.GetDict(st, "cardAreas");
            if (ca != null)
            {
                r.OwnedJokerKeys = ExtractSaveAreaKeys(GameDatabase.GetDict(ca, "jokers"));
                r.OwnedConsumableKeys = ExtractSaveAreaKeys(GameDatabase.GetDict(ca, "consumeables"));
                var store = GameDatabase.GetDict(GameDatabase.GetDict(ca, "shop_jokers"), "cards");
                foreach (var entry in AsObjectList(store))
                {
                    var item = entry as Dictionary<string, object>;
                    string key = GameDatabase.GetStr(GameDatabase.GetDict(item, "save_fields"), "center", "");
                    if (key.Length > 0) AddShopOffer(r, db, key, item, false);
                }
                r.ShopBoosterKeys = ExtractSaveAreaKeys(GameDatabase.GetDict(ca, "shop_booster"));
                r.ShopVoucherKeys = ExtractSaveAreaKeys(GameDatabase.GetDict(ca, "shop_vouchers"));
                r.HasShowman = r.OwnedJokerKeys.Contains("j_ring_master");
                r.HandSize = GameDatabase.GetInt(GameDatabase.GetDict(GameDatabase.GetDict(ca, "hand"), "config"), "card_limit", -1);
                r.DrawOrder = new List<int>();
                r.HandOrder = new List<int>();

                foreach (string aName in new[] { "deck", "hand", "discard", "play" })
                {
                    var area = GameDatabase.GetDict(ca, aName);
                    var cards = GameDatabase.GetDict(area, "cards");
                    if (cards == null) continue;
                    foreach (var obj in AsObjectList(cards))
                    {
                        var cd = obj as Dictionary<string, object>;
                        var baseD = GameDatabase.GetDict(cd, "base");
                        var sf = GameDatabase.GetDict(cd, "save_fields");
                        if (baseD == null) continue;
                        int id = GameDatabase.GetInt(cd, "sort_id", r.Deck.Count + 1);
                        if (aName == "deck") r.DrawOrder.Add(id);
                        if (aName == "hand") r.HandOrder.Add(id);
                        var edition = GameDatabase.GetDict(cd, "edition");
                        r.Deck.Add(new DeckCardState
                        {
                            Suit = GameDatabase.GetStr(baseD, "suit", "Spades"),
                            Value = GameDatabase.GetStr(baseD, "value", "Ace"),
                            Id = GameDatabase.GetInt(baseD, "id", 14),
                            SortId = id,
                            FaceDown = aName == "hand" && GameDatabase.GetStr(cd, "facing", "") == "back",
                            Forced = GameDatabase.GetBool(GameDatabase.GetDict(cd, "ability"), "forced_selection", false),
                            Debuffed = GameDatabase.GetBool(cd, "debuff", false),
                            Edition = new[] { "negative", "polychrome", "holo", "foil" }.FirstOrDefault(k => GameDatabase.GetBool(edition, k, false)),
                            Center = GameDatabase.GetStr(sf, "center", "c_base"),
                            Seal = GameDatabase.GetStr(cd, "seal", null)
                        });
                    }
                }
                r.DrawOrder.Reverse(); // CardArea:remove_card pops the tail of the deck.
                r.Deck = r.Deck.OrderBy(x => x.SortId).ToList();
            }
            return r;
        }

        private static void AddShopOffer(RunTelemetry r, GameDatabase db, string key, Dictionary<string, object> item, bool live)
        {
            r.ShopJokerKeys.Add(key);
            CenterDef def;
            if (!db.Centers.TryGetValue(key, out def)) return;
            var ability = live ? item : GameDatabase.GetDict(item, "ability");
            var edition = GameDatabase.GetDict(item, "edition");
            string cardKey = live ? GameDatabase.GetStr(item, "card_key", "") :
                GameDatabase.GetStr(GameDatabase.GetDict(item, "save_fields"), "card", "");
            PlayingCardProto playingCard;
            db.Cards.TryGetValue(cardKey, out playingCard);
            r.ShopCards.Add(new PredictedCard
            {
                SlotIndex = r.ShopCards.Count + 1, Key = key, Center = def, Set = def.Set, Rarity = def.Rarity,
                PlayingCard = playingCard, DescZh = def.DescZh,
                NameZh = playingCard == null ? def.NameZh :
                    DecisionAnalyzer.SuitZh(playingCard.Suit) + DecisionAnalyzer.RankShort(playingCard.Value),
                Edition = live ? GameDatabase.GetStr(item, "edition", null) :
                    new[] { "negative", "polychrome", "holo", "foil" }.FirstOrDefault(k => GameDatabase.GetBool(edition, k, false)),
                Seal = GameDatabase.GetStr(item, "seal", null),
                Eternal = GameDatabase.GetBool(ability, "eternal", false),
                Perishable = GameDatabase.GetBool(ability, "perishable", false),
                Rental = GameDatabase.GetBool(ability, "rental", false)
            });
        }

        private static List<string> ExtractSaveAreaKeys(Dictionary<string, object> area)
        {
            var list = new List<string>();
            var cards = GameDatabase.GetDict(area, "cards");
            if (cards == null) return list;
            foreach (var o in AsObjectList(cards))
            {
                var cd = o as Dictionary<string, object>;
                var sf = GameDatabase.GetDict(cd, "save_fields");
                string k = GameDatabase.GetStr(sf, "center", "");
                if (!string.IsNullOrEmpty(k)) list.Add(k);
            }
            return list;
        }
    }

    public class SimContext
    {
        public PRState Pr;
        public int Stake = 1;
        public HashSet<string> Unlocked;
        public HashSet<string> Discovered;
        public HashSet<string> UsedJokers = new HashSet<string>();
        public bool HasShowman;
        public HashSet<string> UsedVouchers = new HashSet<string>();
        public HashSet<string> ShopVoucherExclusions = new HashSet<string>();
        public int ShopMax = 2;
        public HashSet<string> ActiveEnhancements = new HashSet<string>();
        public HashSet<string> PoolFlags = new HashSet<string>();
        public Dictionary<string, int> HandsPlayed = new Dictionary<string, int>();
        public double RateJoker = 20;
        public double RateTarot = 4;
        public double RatePlanet = 4;
        public double RatePlayingCard = 0;
        public double RateSpectral = 0;
        public double RateEdition = 1;
        public bool FirstShopBuffoon;

        public SimContext Clone()
        {
            return new SimContext
            {
                Pr = Pr.Clone(),
                Stake = Stake,
                Unlocked = Unlocked,
                Discovered = Discovered,
                UsedJokers = new HashSet<string>(UsedJokers),
                HasShowman = HasShowman,
                UsedVouchers = new HashSet<string>(UsedVouchers),
                ShopVoucherExclusions = new HashSet<string>(ShopVoucherExclusions),
                ShopMax = ShopMax,
                ActiveEnhancements = new HashSet<string>(ActiveEnhancements),
                PoolFlags = new HashSet<string>(PoolFlags),
                HandsPlayed = new Dictionary<string, int>(HandsPlayed),
                RateJoker = RateJoker,
                RateTarot = RateTarot,
                RatePlanet = RatePlanet,
                RatePlayingCard = RatePlayingCard,
                RateSpectral = RateSpectral,
                RateEdition = RateEdition,
                FirstShopBuffoon = FirstShopBuffoon
            };
        }
    }

    public class DecisionAnalyzer
    {
        public const int ForecastLastAnte = 50;
        private readonly GameDatabase db;
        private readonly object cacheLock = new object();
        private CachedBaseline cachedBaseline;
        private CachedFuture cachedFuture;

        private class CachedBaseline
        {
            public string Key;
            public Dictionary<string, string> Map;
            public List<AnteDecision> StaticAntes;
            public List<SimContext> PostAnteContexts;
            public List<DeckCardState> DeckCards;
            public int StartingHand;
            public bool[] EarlierPopulated;
        }

        private class CachedFuture
        {
            public string Key;
            public List<AnteDecision> FutureAntes;
            public PRState PrAfterFirstFuture;
            public List<RadarHit> FirstRadarHits;
            public List<RadarHit> RestRadarHits;
        }

        private static string HashSetSignature(HashSet<string> set)
        {
            if (set == null || set.Count == 0) return "0";
            long h = set.Count;
            foreach (string s in set)
            {
                unchecked
                {
                    int sh = 17;
                    for (int i = 0; i < s.Length; i++) sh = sh * 31 + s[i];
                    h += sh;
                }
            }
            return set.Count.ToString() + ":" + h.ToString();
        }

        private static bool IsCurrentOrPastAntePrKey(string key, int curAnte)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key == "shuffle" || key == "hashed_seed") return true;
            // Match known per-ante prefixes followed by an ante integer (optionally followed by suffix/resample).
            // Never exclude global keys like boss, Voucher_fromtag, Joker4, ouija, omen_globe, illusion, orbital,
            // wheel_of_fortune, aura, lucky_mult, lucky_money, glass, gros_michel.
            string[] prefixes = new[]
            {
                "nr", "cashout", "cdt", "shop_pack", "etperpoll", "packetper", "ssjr", "packssjr",
                "rarity", "idol", "mail", "cas", "anc", "Tag", "Voucher",
                "Joker1", "Joker2", "Joker3", "Tarot", "Planet", "Spectral",
                "ar1", "ar2", "pl1", "spe", "buf", "sta", "stdset", "stdsealtype", "stdseal",
                "standard_edition", "edi", "front", "soul_"
            };
            foreach (string p in prefixes)
            {
                if (!key.StartsWith(p, StringComparison.Ordinal)) continue;
                if (p == "Voucher" && key.StartsWith("Voucher_fromtag", StringComparison.Ordinal)) return false;
                // Extract the first digit run after prefix (e.g. Joker1sho3 -> 3, rarity2sho -> 2, nr1 -> 1)
                int i = p.Length;
                while (i < key.Length && !char.IsDigit(key[i])) i++;
                if (i >= key.Length) return false;
                int start = i;
                while (i < key.Length && char.IsDigit(key[i])) i++;
                int anteNum;
                if (int.TryParse(key.Substring(start, i - start), out anteNum))
                    return anteNum <= curAnte;
            }
            return false;
        }

        private static string BuildFutureCacheKey(
            RunTelemetry run,
            string deckKey,
            SimContext baseCtx,
            List<DeckCardState> deckCards,
            int curAnte,
            int maxAnte,
            int startingHand,
            HashSet<string> unlocked,
            HashSet<string> discovered)
        {
            var sb = new StringBuilder(512);
            sb.Append(run.Seed).Append('|').Append(deckKey).Append('|').Append(run.Stake)
              .Append('|').Append(curAnte).Append('|').Append(maxAnte).Append('|').Append(startingHand)
              .Append('|').Append(run.ProbNormal).Append('|').Append(baseCtx.HasShowman)
              .Append('|').Append(run.AncientSuit).Append('|').Append(run.HandSize)
              .Append('|').Append(run.TempHandSize).Append('|').Append(run.BossState == "Current")
              .Append('|').Append(run.CurrentBoss).Append('|').Append(run.BlindDisabled)
              .Append('|').Append(baseCtx.RateJoker).Append(',').Append(baseCtx.RateTarot)
              .Append(',').Append(baseCtx.RatePlanet).Append(',').Append(baseCtx.RatePlayingCard)
              .Append(',').Append(baseCtx.RateSpectral).Append(',').Append(baseCtx.RateEdition)
              .Append(',').Append(baseCtx.ShopMax)
              .Append('|').Append(HashSetSignature(unlocked)).Append('|').Append(HashSetSignature(discovered));

            sb.Append("|OJ:");
            foreach (var k in run.OwnedJokerKeys.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(k).Append(',');
            sb.Append("|OC:");
            foreach (var k in run.OwnedConsumableKeys.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(k).Append(',');
            sb.Append("|UV:");
            foreach (var k in baseCtx.UsedVouchers.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(k).Append(',');
            sb.Append("|PF:");
            foreach (var k in baseCtx.PoolFlags.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(k).Append(',');
            sb.Append("|BU:");
            foreach (var kv in run.BossesUsed.OrderBy(x => x.Key, StringComparer.Ordinal))
                if (kv.Value > 0) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(',');
            sb.Append("|HP:");
            foreach (var kv in run.HandsPlayed.OrderBy(x => x.Key, StringComparer.Ordinal))
                if (kv.Value > 0) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(',');

            sb.Append("|PR:");
            foreach (var kv in run.Pseudorandom.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (IsCurrentOrPastAntePrKey(kv.Key, curAnte)) continue;
                sb.Append(kv.Key).Append('=').Append(kv.Value.ToString("R", CultureInfo.InvariantCulture)).Append(',');
            }

            sb.Append("|DK:").Append(deckCards.Count).Append(':');
            foreach (var c in deckCards)
            {
                sb.Append(c.SortId).Append('/').Append(c.Suit).Append('/').Append(c.Value)
                  .Append('/').Append(c.Center).Append('/').Append(c.Edition).Append('/').Append(c.Seal).Append(';');
            }
            return sb.ToString();
        }

        private static AnteDecision CloneWithIncomingShop(AnteDecision src, AnteDecision curAd)
        {
            return new AnteDecision
            {
                Ante = src.Ante,
                ShopAnte = curAd.ShopAnte,
                IsCurrentAnte = false,
                HasIncomingShop = true,
                InShop = false,
                ShopSize = curAd.ShopSize,
                Boss = src.Boss,
                DirectorCutRerollBoss = src.DirectorCutRerollBoss,
                Voucher = curAd.Voucher,
                BonusTagVouchers = new List<CenterDef>(curAd.BonusTagVouchers),
                SmallTagOutcome = src.SmallTagOutcome,
                BigTagOutcome = src.BigTagOutcome,
                IdolTargetZh = src.IdolTargetZh,
                MailTargetZh = src.MailTargetZh,
                AncientTargetZh = src.AncientTargetZh,
                CastleTargetZh = src.CastleTargetZh,
                ShopQueue = curAd.ShopQueue,
                Packs = curAd.Packs,
                Oracle = src.Oracle
            };
        }
        private static readonly HashSet<string> RadarKeys = new HashSet<string>
        {
            "c_soul", "c_black_hole",
            "j_perkeo", "j_triboulet", "j_yorick", "j_chicot", "j_caino",
            "j_blueprint", "j_brainstorm", "j_baron", "j_mime",
            "j_invisible", "j_dna", "j_ring_master", "j_oops", "j_cavendish"
        };

        private static readonly string[] HandOrder = new[]
        {
            "Flush Five", "Flush House", "Five of a Kind", "Straight Flush",
            "Four of a Kind", "Full House", "Flush", "Straight",
            "Three of a Kind", "Two Pair", "Pair", "High Card"
        };

        private static readonly string[] VisibleBaseHands = new[]
        {
            "Straight Flush", "Four of a Kind", "Full House", "Flush",
            "Straight", "Three of a Kind", "Two Pair", "Pair", "High Card"
        };

        private static readonly string[] Ranks = {
            "2", "3", "4", "5", "6", "7", "8", "9", "10", "Jack", "Queen", "King", "Ace"
        };

        public DecisionAnalyzer(GameDatabase database)
        {
            db = database;
        }

        public DecisionReport BuildReport(
            RunTelemetry run,
            int profileNum,
            HashSet<string> unlocked,
            HashSet<string> discovered,
            List<HistoryEntry> history,
            int maxAnte)
        {
            var rep = new DecisionReport();
            rep.ProfileNum = profileNum;
            rep.UnlockedCount = unlocked != null ? unlocked.Count : 0;
            rep.RecentHistory = history ?? new List<HistoryEntry>();

            if (run == null || string.IsNullOrEmpty(run.Seed))
            {
                rep.SourceLabel = "等待新对局";
                return rep;
            }

            rep.Seed = run.Seed.ToUpperInvariant();
            rep.Seeded = run.Seeded;
            rep.SourceLabel = run.Source == "live_state.json"
                ? "🟢 已读取游戏快照"
                : (run.Source == "save.jkr" ? "💾 本地存档已同步" : "📜 种子预览");

            CenterDef deckDef;
            if (!db.Centers.TryGetValue(run.BackKey, out deckDef)) deckDef = db.Centers["b_red"];
            rep.Deck = deckDef;

            rep.StakeLevel = run.Stake;
            rep.Stake = db.Stakes.Values.FirstOrDefault(s => s.Order == run.Stake) ?? db.Stakes.Values.First();
            rep.CurrentAnte = Math.Max(1, run.Ante);
            rep.CurrentRound = run.Round;
            rep.Dollars = run.Dollars;
            rep.SceneZh = MapStateZh(run.State);
            int startingHand = 8 + GameDatabase.GetInt(deckDef.Config, "hand_size", 0);
            maxAnte = Math.Max(maxAnte, Math.Max(rep.CurrentAnte, run.ShopAnte));

            // Build baseline static run (for diff comparison)
            var baselineMap = RunStaticBaseline(rep, run.Stake, unlocked, discovered, maxAnte, startingHand);

            // Prepare live context
            bool hasLivePr = run.InHandPack || (run.Pseudorandom != null && run.Pseudorandom.Count > 0) ||
                run.BlindOn != null || run.BossState != null || run.DrawOrder != null;
            var deckCards = (run.Deck != null && run.Deck.Count > 0)
                ? run.Deck
                : BuildInitialDeck(rep.Seed, deckDef.Key, null);

            var activeEnh = new HashSet<string>();
            foreach (var c in deckCards)
                if (!string.IsNullOrEmpty(c.Center) && c.Center.StartsWith("m_"))
                    activeEnh.Add(c.Center);

            var baseCtx = new SimContext
            {
                Pr = new PRState(rep.Seed, hasLivePr ? run.Pseudorandom : null),
                Stake = run.Stake,
                Unlocked = unlocked,
                Discovered = discovered,
                UsedJokers = new HashSet<string>(run.UsedJokers),
                HasShowman = run.HasShowman || run.OwnedJokerKeys.Contains("j_ring_master"),
                UsedVouchers = new HashSet<string>(run.UsedVouchers),
                ActiveEnhancements = activeEnh,
                PoolFlags = new HashSet<string>(run.PoolFlags),
                HandsPlayed = new Dictionary<string, int>(run.HandsPlayed),
                RateJoker = run.RateJoker,
                RateTarot = run.RateTarot,
                RatePlanet = run.RatePlanet,
                RatePlayingCard = run.RatePlayingCard,
                RateSpectral = run.RateSpectral > 0 ? run.RateSpectral : GetConfigDouble(deckDef.Config, "spectral_rate", 0),
                RateEdition = run.RateEdition,
                ShopMax = run.ShopMax,
                FirstShopBuffoon = run.FirstShopBuffoon
            };

            if (!hasLivePr) ApplyDeckStartingVouchers(deckDef, baseCtx);

            // Populate auto-detected active effects pills (read-only telemetry)
            var ownedHoldings = new List<string>();
            foreach (var k in run.OwnedJokerKeys.Concat(run.OwnedConsumableKeys))
            {
                CenterDef cd;
                if (db.Centers.TryGetValue(k, out cd)) ownedHoldings.Add(cd.NameZh);
            }
            if (ownedHoldings.Count == 0 && run.UsedJokers.Count > 0)
            {
                foreach (var k in run.UsedJokers)
                {
                    CenterDef cd;
                    if (db.Centers.TryGetValue(k, out cd)) ownedHoldings.Add(cd.NameZh);
                }
            }
            if (ownedHoldings.Count > 0)
                rep.ActiveEffectsPills.Add("🃏 持有占池: " + string.Join("、", ownedHoldings.Take(6)));

            if (baseCtx.UsedVouchers.Count > 0)
            {
                var vNames = baseCtx.UsedVouchers
                    .Select(k => db.Centers.ContainsKey(k) ? db.Centers[k].NameZh : k)
                    .ToList();
                rep.ActiveEffectsPills.Add("🎟️ 已生效优惠券: " + string.Join("、", vNames));
            }

            rep.ActiveEffectsPills.Add(string.Format("♠️ 实时牌组: {0} 张", deckCards.Count));

            if (activeEnh.Count > 0)
            {
                var gateNames = new List<string>();
                if (activeEnh.Contains("m_glass")) gateNames.Add("玻璃小丑");
                if (activeEnh.Contains("m_steel")) gateNames.Add("钢铁小丑");
                if (activeEnh.Contains("m_stone")) gateNames.Add("石头小丑");
                if (activeEnh.Contains("m_gold")) gateNames.Add("黄金门票");
                if (activeEnh.Contains("m_lucky")) gateNames.Add("招财猫");
                if (gateNames.Count > 0)
                    rep.ActiveEffectsPills.Add("🔓 已自动解锁门控: " + string.Join("/", gateNames));
            }
            if (baseCtx.HasShowman) rep.ActiveEffectsPills.Add("🎪 马戏团演员生效 (允许重复)");
            if (run.ProbNormal > 1) rep.ActiveEffectsPills.Add("🎲 六六大顺生效 (概率 ×" + run.ProbNormal + ")");
            if (baseCtx.PoolFlags.Contains("gros_michel_extinct")) rep.ActiveEffectsPills.Add("🍌 卡文迪什已进池");

            // If we did NOT have live_state/save.jkr PR map (e.g., manual seed lookup), fast-forward cleanly from Ante 1
            if (!hasLivePr)
            {
                var bossesUsedSim = new Dictionary<string, int>();
                string prevAnc = null;
                for (int a = 1; a <= maxAnte; a++)
                {
                    var ad = SimulateFreshAnte(a, baseCtx, deckCards, bossesUsedSim, ref prevAnc, baselineMap);
                    ad.IsCurrentAnte = (a == 1);
                    DrawPredictor.Populate(ad, deckCards, baseCtx.Pr, null, startingHand);
                    ad.Oracle = BuildOracle(a, run.ProbNormal, baseCtx);
                    rep.Antes.Add(ad);
                    CollectRadarHits(ad, rep.RadarHits);
                }
                rep.Oracle = rep.Antes[0].Oracle;
                return rep;
            }

            // LIVE CONTINUATION FOR CURRENT ANTE + FUTURE ANTES!
            int curAnte = rep.CurrentAnte;
            var curAd = new AnteDecision { Ante = curAnte, IsCurrentAnte = true };

            string curBossKey = !string.IsNullOrEmpty(run.CurrentBoss)
                ? run.CurrentBoss
                : GetNewBoss(curAnte, 8, new Dictionary<string, int>(run.BossesUsed), baseCtx.Pr.Clone());
            if (run.BossState != "Defeated") db.Blinds.TryGetValue(curBossKey, out curAd.Boss);

            // Director's Cut preview if owned
            if (baseCtx.UsedVouchers.Contains("v_directors_cut") || baseCtx.UsedVouchers.Contains("v_retcon"))
            {
                var rerollBu = new Dictionary<string, int>(run.BossesUsed);
                string nextB = GetNewBoss(curAnte, 8, rerollBu, baseCtx.Pr.Clone());
                db.Blinds.TryGetValue(nextB, out curAd.DirectorCutRerollBoss);
            }

            // Only a shop forecast moves forward to the next ante. Immediate tags and
            // consumables still belong to the blind the player is looking at.
            int shopAnte = run.ShopAnte;
            curAd.ShopAnte = shopAnte;
            curAd.InShop = run.State == 5 || (run.InHandPack &&
                (run.ShopJokerKeys.Count + run.ShopVoucherKeys.Count + run.ShopBoosterKeys.Count > 0));
            curAd.ShopSize = run.ShopMax;
            curAd.OnTableCards = run.ShopCards;
            var shopCtx = baseCtx.Clone();
            foreach (string sj in run.ShopJokerKeys)
                if (!run.OwnedJokerKeys.Contains(sj) && !run.OwnedConsumableKeys.Contains(sj))
                    shopCtx.UsedJokers.Remove(sj);
            foreach (string key in run.ShopVoucherKeys) shopCtx.UsedJokers.Remove(key);

            // A missing current voucher can mean it has already been redeemed.
            string voucherKey = run.BossBeforeShop
                ? GetNextVoucher(shopAnte, shopCtx.Clone(), false) : run.CurrentVoucher;
            if (!string.IsNullOrEmpty(voucherKey) && !run.UsedVouchers.Contains(voucherKey))
                db.Centers.TryGetValue(voucherKey, out curAd.Voucher);
            foreach (var key in run.ShopVoucherKeys)
            {
                CenterDef offered;
                if (key != voucherKey && db.Centers.TryGetValue(key, out offered))
                    curAd.BonusTagVouchers.Add(offered);
            }

            var forecast = ForecastShop(shopAnte, shopCtx, voucherKey, run.QueuedTags, run.ShopMax, run.ShopVoucherKeys);
            curAd.ShopQueue = forecast.Cards;
            foreach (var card in curAd.ShopQueue)
                AnnotateBaselineDiff(card, baselineMap, shopAnte, "shop", card.SlotIndex, 0);
            foreach (var qt in run.QueuedTags)
            {
                var outcome = ResolveSingleSkipTag("⏳ 已跳待触发", qt, curAnte, baseCtx, forecast,
                    run.BossesUsed, run.OrbitalSmall ?? run.OrbitalBig, run.Dollars);
                if (outcome == null) continue;
                rep.PendingQueuedTags.Add(outcome);
                if (outcome.RewardVoucher != null) curAd.BonusTagVouchers.Add(outcome.RewardVoucher);
            }

            // Skipping Small still permits a shop after Big. Skipping Big never does.
            if (!run.BossBeforeShop && run.BossState != "Defeated")
            {
                if (CanSkip(run.SmallState) && run.BlindOn != "Big")
                    curAd.SmallTagOutcome = PreviewSkip(false, run.CurrentSmallTag, curAnte, shopCtx,
                        run.CurrentVoucher, run.QueuedTags, run.ShopMax, run.BossesUsed, run.OrbitalSmall, run.Dollars);
                if (CanSkip(run.BigState))
                    curAd.BigTagOutcome = PreviewSkip(true, run.CurrentBigTag, curAnte, shopCtx,
                        run.CurrentVoucher, run.QueuedTags, run.ShopMax, run.BossesUsed, run.OrbitalBig, run.Dollars);
            }

            // Deck targets for current ante
            // These are the current round's targets. Sampling again would predict the next roll.
            curAd.IdolTargetZh = run.IdolSuit != null && run.IdolRank != null
                ? SuitZh(run.IdolSuit) + RankShort(run.IdolRank) : "-";
            curAd.MailTargetZh = RankShort(run.MailRank) ?? "-";
            curAd.AncientTargetZh = SuitZh(run.AncientSuit) ?? "-";
            curAd.CastleTargetZh = SuitZh(run.CastleSuit) ?? "-";

            // Unopened Booster Packs currently sitting on the shop table
            var packLiveCtx = baseCtx.Clone();
            foreach (string pbKey in run.ShopBoosterKeys)
            {
                CenterDef pDef;
                if (db.Centers.TryGetValue(pbKey, out pDef))
                {
                    var opened = OpenBoosterPack(pDef, curAnte, packLiveCtx);
                    opened.PackIndex = curAd.OnTableBoosters.Count + 1;
                    curAd.OnTableBoosters.Add(opened);
                }
            }

            // The first shop after two skips can still have the guaranteed Buffoon pack.
            for (int p = 0; p < run.UpcomingPackCount; p++)
            {
                var packCenter = GetPack(shopAnte, packLiveCtx);
                var opened = OpenBoosterPack(packCenter, shopAnte, packLiveCtx);
                opened.PackIndex = p + 1;
                for (int ci = 0; ci < opened.Cards.Count; ci++)
                    AnnotateBaselineDiff(opened.Cards[ci], baselineMap, shopAnte, "pack", opened.PackIndex, ci);
                curAd.Packs.Add(opened);
            }

            DrawPredictor.Populate(curAd, deckCards, baseCtx.Pr, run, startingHand);
            rep.Antes.Add(curAd);
            CollectRadarHits(curAd, rep.RadarHits);

            // Instant Consumable & Probability Oracle from live PR
            rep.Oracle = curAd.Oracle = BuildOracle(curAnte, run.ProbNormal, baseCtx);

            // Future Antes (curAnte + 1 .. maxAnte) inheriting live owned jokers/consumables, vouchers, deck, bosses_used!
            if (curAnte < maxAnte)
            {
                string futureKey = BuildFutureCacheKey(
                    run, deckDef.Key, baseCtx, deckCards, curAnte, maxAnte, startingHand, unlocked, discovered);
                CachedFuture hitFuture = null;
                lock (cacheLock)
                {
                    if (cachedFuture != null && cachedFuture.Key == futureKey)
                        hitFuture = cachedFuture;
                }

                if (hitFuture == null)
                {
                    var futureCtx = baseCtx.Clone();
                    futureCtx.UsedJokers = new HashSet<string>(run.OwnedJokerKeys.Concat(run.OwnedConsumableKeys));
                    futureCtx.FirstShopBuffoon = true; // past Ante 1 shop 1
                    var futureBossesUsed = new Dictionary<string, int>(run.BossesUsed);
                    string anc = run.AncientSuit;

                    var computedAntes = new List<AnteDecision>(maxAnte - curAnte);
                    var firstRadar = new List<RadarHit>();
                    var restRadar = new List<RadarHit>();
                    PRState prAfterFirst = null;

                    for (int a = curAnte + 1; a <= maxAnte; a++)
                    {
                        var ad = SimulateFreshAnte(a, futureCtx, deckCards, futureBossesUsed, ref anc, baselineMap);
                        if (a == curAnte + 1) prAfterFirst = futureCtx.Pr.Clone();
                        DrawPredictor.Populate(ad, deckCards, futureCtx.Pr, run, startingHand);
                        ad.Oracle = BuildOracle(a, run.ProbNormal, futureCtx);
                        computedAntes.Add(ad);
                        if (a == curAnte + 1) CollectRadarHits(ad, firstRadar);
                        else CollectRadarHits(ad, restRadar);
                    }

                    hitFuture = new CachedFuture
                    {
                        Key = futureKey,
                        FutureAntes = computedAntes,
                        PrAfterFirstFuture = prAfterFirst,
                        FirstRadarHits = firstRadar,
                        RestRadarHits = restRadar
                    };
                    lock (cacheLock) cachedFuture = hitFuture;
                }

                if (hitFuture.FutureAntes.Count > 0)
                {
                    var first = hitFuture.FutureAntes[0];
                    if (first.Ante == shopAnte)
                    {
                        var incoming = CloneWithIncomingShop(first, curAd);
                        DrawPredictor.Populate(incoming, deckCards, hitFuture.PrAfterFirstFuture, run, startingHand);
                        rep.Antes.Add(incoming);
                    }
                    else
                    {
                        rep.Antes.Add(first);
                        rep.RadarHits.AddRange(hitFuture.FirstRadarHits);
                    }

                    for (int i = 1; i < hitFuture.FutureAntes.Count; i++)
                        rep.Antes.Add(hitFuture.FutureAntes[i]);
                    rep.RadarHits.AddRange(hitFuture.RestRadarHits);
                }
            }

            return rep;
        }

        private AnteDecision SimulateFreshAnte(
            int ante,
            SimContext sharedCtx,
            List<DeckCardState> deckCards,
            Dictionary<string, int> bossesUsed,
            ref string prevAncSuit,
            Dictionary<string, string> baselineMap)
        {
            var ad = new AnteDecision { Ante = ante };
            string bKey = GetNewBoss(ante, 8, bossesUsed, sharedCtx.Pr);
            db.Blinds.TryGetValue(bKey, out ad.Boss);

            if (sharedCtx.UsedVouchers.Contains("v_directors_cut") || sharedCtx.UsedVouchers.Contains("v_retcon"))
            {
                var buClone = new Dictionary<string, int>(bossesUsed);
                string rb = GetNewBoss(ante, 8, buClone, sharedCtx.Pr.Clone());
                db.Blinds.TryGetValue(rb, out ad.DirectorCutRerollBoss);
            }

            string vKey = GetNextVoucher(ante, sharedCtx, false);
            db.Centers.TryGetValue(vKey, out ad.Voucher);

            string stKey = GetNextTag(ante, sharedCtx);
            string btKey = GetNextTag(ante, sharedCtx);

            ComputeFreshDeckTargets(ad, ante, deckCards, ref prevAncSuit, sharedCtx.Pr);

            ad.ShopAnte = ante;
            ad.ShopSize = sharedCtx.ShopMax;
            var noTags = new List<string>();
            ad.SmallTagOutcome = PreviewSkip(false, stKey, ante, sharedCtx, vKey, noTags, sharedCtx.ShopMax, bossesUsed, null, 20);
            ad.BigTagOutcome = PreviewSkip(true, btKey, ante, sharedCtx, vKey, noTags, sharedCtx.ShopMax, bossesUsed, null, 20);
            ad.ShopQueue = ForecastShop(ante, sharedCtx, vKey, noTags, sharedCtx.ShopMax, null).Cards;
            foreach (var card in ad.ShopQueue)
                AnnotateBaselineDiff(card, baselineMap, ante, "shop", card.SlotIndex, 0);

            var packCtx = sharedCtx.Clone();
            for (int p = 0; p < (ante == 1 ? 4 : 6); p++)
            {
                var pCenter = GetPack(ante, packCtx);
                var opened = OpenBoosterPack(pCenter, ante, packCtx);
                opened.PackIndex = p + 1;
                for (int ci = 0; ci < opened.Cards.Count; ci++)
                    AnnotateBaselineDiff(opened.Cards[ci], baselineMap, ante, "pack", opened.PackIndex, ci);
                ad.Packs.Add(opened);
            }
            sharedCtx.FirstShopBuffoon = packCtx.FirstShopBuffoon;
            return ad;
        }

        private static bool CanSkip(string state)
        {
            return state == null || state == "Select" || state == "Upcoming";
        }

        private class ShopForecast
        {
            public int Ante;
            public List<PredictedCard> Cards = new List<PredictedCard>();
            public Queue<CenterDef> Vouchers = new Queue<CenterDef>();
            private readonly Dictionary<string, Queue<PredictedCard>> tagged = new Dictionary<string, Queue<PredictedCard>>();

            public void Track(string tag, PredictedCard card)
            {
                if (tag == null) return;
                if (!tagged.ContainsKey(tag)) tagged[tag] = new Queue<PredictedCard>();
                tagged[tag].Enqueue(card);
            }

            public PredictedCard TakeTaggedCard(string key)
            {
                Queue<PredictedCard> q;
                return tagged.TryGetValue(key, out q) && q.Count > 0 ? q.Dequeue() : null;
            }
        }

        // The tag banners and the queue consume one forecast, including repeated tags.
        private ShopForecast ForecastShop(int ante, SimContext source, string voucherKey,
            List<string> tags, int shopMax, List<string> onSale)
        {
            var result = new ShopForecast { Ante = ante };
            var ctx = source.Clone();
            var pending = new List<string>(tags);
            for (int s = 0; s < 14; s++)
            {
                if (s > 0 && s % Math.Max(shopMax, 1) == 0) ctx.UsedJokers = new HashSet<string>(source.UsedJokers);
                var card = RollShopCard(ante, ctx, pending);
                if (card.PlayingCard == null) ctx.UsedJokers.Add(card.Key);
                card.SlotIndex = s + 1;
                result.Cards.Add(card);
                result.Track(card.ForcedTag, card);
                result.Track(card.EditionTag, card);
            }

            if (!string.IsNullOrEmpty(voucherKey)) ctx.ShopVoucherExclusions.Add(voucherKey);
            if (onSale != null) ctx.ShopVoucherExclusions.UnionWith(onSale);
            foreach (var key in tags)
            {
                if (key != "tag_voucher") continue;
                string extra = GetNextVoucher(ante, ctx, true);
                CenterDef voucher;
                if (db.Centers.TryGetValue(extra, out voucher) && ctx.ShopVoucherExclusions.Add(extra))
                    result.Vouchers.Enqueue(voucher);
            }
            return result;
        }

        private SkipTagOutcome PreviewSkip(bool big, string key, int ante, SimContext ctx, string currentVoucher,
            List<string> queued, int shopMax, Dictionary<string, int> bossesUsed, string orbital, int dollars)
        {
            if (string.IsNullOrEmpty(key)) return null;
            int shopAnte = big ? ante + 1 : ante;
            var forecast = new ShopForecast { Ante = shopAnte };
            CenterDef tag;
            if (!db.Tags.TryGetValue(key, out tag)) return null;
            string type = GameDatabase.GetStr(tag.Config, "type", "");
            if (type == "store_joker_create" || type == "store_joker_modify" || key == "tag_voucher")
            {
                var tags = new List<string>(queued) { key };
                string voucher = big ? GetNextVoucher(shopAnte, ctx.Clone(), false) : currentVoucher;
                forecast = ForecastShop(shopAnte, ctx, voucher, tags, shopMax, null);
                foreach (string existing in queued)
                {
                    if (existing == "tag_voucher" && forecast.Vouchers.Count > 0) forecast.Vouchers.Dequeue();
                    forecast.TakeTaggedCard(existing);
                }
            }
            var outcome = ResolveSingleSkipTag(big ? "若跳大盲" : "若跳小盲、打大盲", key, ante, ctx,
                forecast, bossesUsed, orbital, dollars);
            if (outcome != null && queued.Contains("tag_double") && key != "tag_double")
                outcome.SummaryZh += "（双倍标签还会复制该标签）";
            return outcome;
        }

        private SkipTagOutcome ResolveSingleSkipTag(
            string label,
            string tagKey,
            int ante,
            SimContext baseCtx,
            ShopForecast shop,
            Dictionary<string, int> bossesUsed,
            string knownOrbitalHand,
            int currentDollars)
        {
            CenterDef tagDef;
            if (string.IsNullOrEmpty(tagKey) || !db.Tags.TryGetValue(tagKey, out tagDef)) return null;

            var res = new SkipTagOutcome { BlindLabel = label, TagDef = tagDef };
            var clone = baseCtx.Clone();

            switch (tagKey)
            {
                case "tag_voucher":
                {
                    if (shop.Vouchers.Count == 0) return null;
                    var vDef = shop.Vouchers.Dequeue();
                    res.RewardVoucher = vDef;
                    res.SummaryZh = string.Format("底注 {0} 商店额外上架【{1}】（{2}）", shop.Ante, vDef.NameZh, ShortDesc(vDef.DescZh));
                    break;
                }
                case "tag_rare":
                case "tag_uncommon":
                {
                    var card = shop.TakeTaggedCard(tagKey);
                    string rarity = tagKey == "tag_rare" ? "稀有" : "罕见";
                    res.SummaryZh = string.Format("底注 {0} 商店免费{1}小丑", shop.Ante, rarity);
                    if (card != null)
                    {
                        res.RewardCards.Add(card);
                        res.SummaryZh += "【" + FormatCardInline(card) + "】";
                    }
                    break;
                }
                case "tag_top_up":
                {
                    var c1 = CreateCard("Joker", "jokers", false, 0.0, false, null, "top", ante, clone);
                    clone.UsedJokers.Add(c1.Key);
                    var c2 = CreateCard("Joker", "jokers", false, 0.0, false, null, "top", ante, clone);
                    res.RewardCards.Add(c1);
                    res.RewardCards.Add(c2);
                    res.SummaryZh = string.Format("立即获得 2 张普通小丑：【{0}】+【{1}】", FormatCardInline(c1), FormatCardInline(c2));
                    break;
                }
                case "tag_charm":
                {
                    var pack = OpenBoosterPack(db.Centers["p_arcana_mega_1"], ante, clone);
                    res.RewardCards.AddRange(pack.Cards);
                    res.SummaryZh = "免费超级秘术包(5选2)：" + string.Join(" / ", pack.Cards.Select(FormatCardInline));
                    break;
                }
                case "tag_meteor":
                {
                    var pack = OpenBoosterPack(db.Centers["p_celestial_mega_1"], ante, clone);
                    res.RewardCards.AddRange(pack.Cards);
                    res.SummaryZh = "免费超级天体包(5选2)：" + string.Join(" / ", pack.Cards.Select(FormatCardInline));
                    break;
                }
                case "tag_ethereal":
                {
                    var pack = OpenBoosterPack(db.Centers["p_spectral_normal_1"], ante, clone);
                    res.RewardCards.AddRange(pack.Cards);
                    res.SummaryZh = "免费幻灵包(2选1)：" + string.Join(" / ", pack.Cards.Select(FormatCardInline));
                    break;
                }
                case "tag_buffoon":
                {
                    var pack = OpenBoosterPack(db.Centers["p_buffoon_mega_1"], ante, clone);
                    res.RewardCards.AddRange(pack.Cards);
                    res.SummaryZh = "免费超级小丑包(4选2)：" + string.Join(" / ", pack.Cards.Select(FormatCardInline));
                    break;
                }
                case "tag_standard":
                {
                    var pack = OpenBoosterPack(db.Centers["p_standard_mega_1"], ante, clone);
                    res.RewardCards.AddRange(pack.Cards);
                    res.SummaryZh = "免费超级标准包(5选2)：" + string.Join(" / ", pack.Cards.Select(FormatCardInline));
                    break;
                }
                case "tag_negative":
                case "tag_polychrome":
                case "tag_holo":
                case "tag_foil":
                {
                    string edName = tagKey == "tag_negative" ? "负片" : tagKey == "tag_polychrome" ? "多彩" : tagKey == "tag_holo" ? "全息" : "闪箔";
                    var hit = shop.TakeTaggedCard(tagKey);
                    res.SummaryZh = string.Format("底注 {0} 商店下张无版本小丑免费附加【{1}】", shop.Ante, edName);
                    if (hit != null) res.SummaryZh += " → " + hit.NameZh;
                    if (hit != null) res.RewardCards.Add(hit);
                    break;
                }
                case "tag_boss":
                {
                    var bu = new Dictionary<string, int>(bossesUsed);
                    string nb = GetNewBoss(ante, 8, bu, clone.Pr);
                    CenterDef bDef;
                    if (db.Blinds.TryGetValue(nb, out bDef))
                    {
                        res.RerollBoss = bDef;
                        res.SummaryZh = string.Format("重掷本底注 Boss 为：【{0}】({1})", bDef.NameZh, ShortDesc(bDef.DescZh));
                    }
                    break;
                }
                case "tag_orbital":
                {
                    string hKey = knownOrbitalHand;
                    if (string.IsNullOrEmpty(hKey))
                        hKey = clone.Pr.PickFromList(VisibleBaseHands, clone.Pr.Pseudoseed("orbital"));
                    string hZh;
                    if (!db.PokerHandsZh.TryGetValue(hKey, out hZh)) hZh = hKey;
                    res.SummaryZh = string.Format("牌型【{0}】直接连升 3 级", hZh);
                    break;
                }
                case "tag_economy":
                {
                    int gain = Math.Min(40, Math.Max(0, currentDollars));
                    res.SummaryZh = string.Format("资金翻倍（当前可 +${0}，上限 $40）", gain);
                    break;
                }
                case "tag_investment":
                    res.SummaryZh = "击败本底注 Boss 盲注后立得 +$25";
                    break;
                case "tag_coupon":
                    res.SummaryZh = "底注 " + shop.Ante + " 商店初始卡牌与补充包全部免费";
                    break;
                case "tag_d_six":
                    res.SummaryZh = "底注 " + shop.Ante + " 商店重掷起价变为 $0";
                    break;
                case "tag_double":
                    res.SummaryZh = "复制下一个获得的跳过标签（触发双份收益）";
                    break;
                default:
                    res.SummaryZh = ShortDesc(tagDef.DescZh);
                    break;
            }
            return res;
        }

        private OracleReport BuildOracle(int ante, int probNormal, SimContext baseCtx)
        {
            var o = new OracleReport { ProbNormal = Math.Max(1, probNormal) };

            var wCtx = baseCtx.Clone();
            for (int i = 1; i <= 6; i++)
            {
                bool hit = wCtx.Pr.Pseudorandom("wheel_of_fortune") < (o.ProbNormal / 4.0);
                if (hit)
                {
                    string ed = PollEdition("wheel_of_fortune", 1, true, true, wCtx);
                    o.WheelSequence.Add(string.Format("#{0} ✅{1}", i, EditionZh(ed)));
                }
                else o.WheelSequence.Add(string.Format("#{0} ❌落空", i));
            }

            var aCtx = baseCtx.Clone();
            for (int i = 1; i <= 4; i++)
                o.AuraSequence.Add(string.Format("#{0} {1}", i, EditionZh(PollEdition("aura", 1, true, true, aCtx))));

            var jCtx = baseCtx.Clone();
            for (int i = 0; i < 3; i++)
                o.Judgements.Add(CreateCard("Joker", "jokers", false, null, false, null, "jud", ante, jCtx));

            var eCtx = baseCtx.Clone();
            for (int i = 1; i <= 2; i++)
            {
                var c1 = CreateCard("Tarot", "consumeables", false, null, false, null, "emp", ante, eCtx);
                eCtx.UsedJokers.Add(c1.Key);
                var c2 = CreateCard("Tarot", "consumeables", false, null, false, null, "emp", ante, eCtx);
                eCtx.UsedJokers.Remove(c1.Key);
                o.Emperors.Add(string.Format("#{0}: {1} + {2}", i, c1.NameZh, c2.NameZh));
            }

            var pCtx = baseCtx.Clone();
            for (int i = 1; i <= 2; i++)
            {
                var c1 = CreateCard("Planet", "consumeables", false, null, false, null, "pri", ante, pCtx);
                pCtx.UsedJokers.Add(c1.Key);
                var c2 = CreateCard("Planet", "consumeables", false, null, false, null, "pri", ante, pCtx);
                pCtx.UsedJokers.Remove(c1.Key);
                o.Priestesses.Add(string.Format("#{0}: {1} + {2}", i, c1.NameZh, c2.NameZh));
            }

            var wrCtx = baseCtx.Clone();
            for (int i = 0; i < 2; i++)
                o.Wraiths.Add(CreateCard("Joker", "jokers", false, 0.99, false, null, "wra", ante, wrCtx));

            var sCtx = baseCtx.Clone();
            for (int i = 0; i < 2; i++)
                o.Souls.Add(CreateCard("Joker", "jokers", true, null, false, null, "sou", ante, sCtx));

            var lCtx = baseCtx.Clone();
            for (int i = 1; i <= 8; i++)
            {
                bool mHit = lCtx.Pr.Pseudorandom("lucky_mult") < (o.ProbNormal / 5.0);
                bool dHit = lCtx.Pr.Pseudorandom("lucky_money") < (o.ProbNormal / 15.0);
                string tag = (mHit && dHit) ? "✅+20倍率&$20" : mHit ? "✅+20倍率" : dHit ? "💰+$20" : "·";
                o.LuckySequence.Add(string.Format("#{0}{1}", i, tag));
            }

            for (int i = 1; i <= 6; i++)
            {
                bool sh = lCtx.Pr.Pseudorandom("glass") < (o.ProbNormal / 4.0);
                o.GlassSequence.Add(string.Format("#{0}{1}", i, sh ? "💥碎" : "稳"));
            }

            for (int i = 1; i <= 5; i++)
            {
                bool ex = lCtx.Pr.Pseudorandom("gros_michel") < (o.ProbNormal / 6.0);
                o.MichelSequence.Add(string.Format("#{0}{1}", i, ex ? "🍌灭绝" : "存活"));
            }

            return o;
        }

        private Dictionary<string, string> RunStaticBaseline(
            DecisionReport report,
            int stake,
            HashSet<string> unlocked,
            HashSet<string> discovered,
            int maxAnte,
            int startingHand)
        {
            string seed = report.Seed;
            string deckKey = report.Deck.Key;
            string baseKey = string.Join("|", seed, deckKey, stake.ToString(), maxAnte.ToString(),
                startingHand.ToString(), HashSetSignature(unlocked), HashSetSignature(discovered));

            CachedBaseline hit = null;
            lock (cacheLock)
            {
                if (cachedBaseline != null && cachedBaseline.Key == baseKey)
                    hit = cachedBaseline;
            }

            if (hit == null)
            {
                var map = new Dictionary<string, string>();
                CenterDef deckDef;
                if (!db.Centers.TryGetValue(deckKey, out deckDef)) deckDef = db.Centers["b_red"];

                var ctx = new SimContext
                {
                    Pr = new PRState(seed, null),
                    Stake = stake,
                    Unlocked = unlocked,
                    Discovered = discovered,
                    RateSpectral = GetConfigDouble(deckDef.Config, "spectral_rate", 0)
                };
                ApplyDeckStartingVouchers(deckDef, ctx);
                var deckCards = BuildInitialDeck(seed, deckKey, ctx.Pr);
                var bu = new Dictionary<string, int>();
                string anc = null;

                var staticAntes = new List<AnteDecision>(maxAnte);
                var postContexts = new List<SimContext>(maxAnte);

                for (int a = 1; a <= maxAnte; a++)
                {
                    var ad = SimulateFreshAnte(a, ctx, deckCards, bu, ref anc, null);
                    staticAntes.Add(ad);
                    postContexts.Add(ctx.Clone());
                    foreach (var sc in ad.ShopQueue)
                        map[string.Format("{0}:shop:{1}:0", a, sc.SlotIndex)] = sc.NameZh;
                    foreach (var op in ad.Packs)
                    {
                        for (int ci = 0; ci < op.Cards.Count; ci++)
                            map[string.Format("{0}:pack:{1}:{2}", a, op.PackIndex, ci)] = op.Cards[ci].NameZh;
                    }
                }

                hit = new CachedBaseline
                {
                    Key = baseKey,
                    Map = map,
                    StaticAntes = staticAntes,
                    PostAnteContexts = postContexts,
                    DeckCards = deckCards,
                    StartingHand = startingHand,
                    EarlierPopulated = new bool[maxAnte]
                };
                lock (cacheLock) cachedBaseline = hit;
            }

            int earlierCount = Math.Min(hit.StaticAntes.Count, Math.Max(0, report.CurrentAnte - 1));
            for (int i = 0; i < earlierCount; i++)
            {
                var ad = hit.StaticAntes[i];
                lock (cacheLock)
                {
                    if (!hit.EarlierPopulated[i])
                    {
                        var postCtx = hit.PostAnteContexts[i];
                        DrawPredictor.Populate(ad, hit.DeckCards, postCtx.Pr, null, hit.StartingHand);
                        ad.Oracle = BuildOracle(ad.Ante, 1, postCtx);
                        hit.EarlierPopulated[i] = true;
                    }
                }
                report.EarlierAntes.Add(ad);
            }
            return hit.Map;
        }

        private static void AnnotateBaselineDiff(PredictedCard card, Dictionary<string, string> baselineMap, int ante, string src, int idx, int cIdx)
        {
            if (baselineMap == null) return;
            string key = string.Format("{0}:{1}:{2}:{3}", ante, src, idx, cIdx);
            string baseName;
            if (baselineMap.TryGetValue(key, out baseName) && baseName != card.NameZh)
            {
                card.ChangedByLiveState = true;
                card.BaselineNameZh = baseName;
            }
        }

        private void CollectRadarHits(AnteDecision ad, List<RadarHit> hits)
        {
            foreach (var c in ad.ShopQueue)
            {
                if (RadarKeys.Contains(c.Key) || c.Edition == "negative" || c.Rarity == 4)
                    hits.Add(new RadarHit { Ante = ad.ShopAnte, WhereZh = "商店#" + c.SlotIndex, Card = c });
            }
            foreach (var p in ad.OnTableBoosters.Concat(ad.Packs))
            {
                string pLabel = ad.OnTableBoosters.Contains(p) ? "当前桌面包" : ("包#" + p.PackIndex);
                foreach (var c in p.Cards)
                {
                    if (RadarKeys.Contains(c.Key) || c.Edition == "negative" || c.Rarity == 4)
                        hits.Add(new RadarHit { Ante = ad.OnTableBoosters.Contains(p) ? ad.Ante : ad.ShopAnte, WhereZh = pLabel, Card = c.SoulLegendary ?? c, IsSoul = c.Key == "c_soul" });
                }
            }
        }

        private void ApplyDeckStartingVouchers(CenterDef deckDef, SimContext ctx)
        {
            string singleV = GameDatabase.GetStr(deckDef.Config, "voucher", null);
            if (!string.IsNullOrEmpty(singleV)) ApplyVoucherEffect(singleV, ctx);
            object listObj;
            if (deckDef.Config.TryGetValue("vouchers", out listObj) && listObj is IEnumerable && !(listObj is string))
            {
                foreach (var item in (IEnumerable)listObj)
                    if (item != null) ApplyVoucherEffect(item.ToString(), ctx);
            }
        }

        private void ApplyVoucherEffect(string vKey, SimContext ctx)
        {
            if (!ctx.UsedVouchers.Add(vKey)) return;
            CenterDef v;
            if (!db.Centers.TryGetValue(vKey, out v)) return;
            double ex = GetConfigDouble(v.Config, "extra", 2.4);
            if (v.Name == "Tarot Merchant" || v.Name == "Tarot Tycoon") ctx.RateTarot = 4.0 * ex;
            else if (v.Name == "Planet Merchant" || v.Name == "Planet Tycoon") ctx.RatePlanet = 4.0 * ex;
            else if (v.Name == "Hone" || v.Name == "Glow Up") ctx.RateEdition = ex;
            else if (v.Name == "Magic Trick" || v.Name == "Illusion") ctx.RatePlayingCard = ex;
            else if (v.Name == "Overstock" || v.Name == "Overstock Plus") ctx.ShopMax++;
        }

        public List<DeckCardState> BuildInitialDeck(string seed, string deckKey, PRState existingPr)
        {
            var pr = existingPr ?? new PRState(seed, null);
            CenterDef back;
            if (!db.Centers.TryGetValue(deckKey, out back)) back = db.Centers["b_red"];
            bool isErratic = GameDatabase.GetBool(back.Config, "randomize_rank_suit", false);
            bool noFaces = GameDatabase.GetBool(back.Config, "remove_faces", false);
            bool isCheckered = deckKey == "b_checkered";

            var protos = new List<string>();
            foreach (string orig in db.SortedCardKeys)
            {
                string k = isErratic ? pr.PickFromList(db.SortedCardKeys, pr.Pseudoseed("erratic")) : orig;
                char rChar = k[2];
                if (noFaces && (rChar == 'K' || rChar == 'Q' || rChar == 'J')) continue;
                protos.Add(k);
            }
            protos.Sort((a, b) => string.CompareOrdinal(a[0].ToString() + a[2].ToString(), b[0].ToString() + b[2].ToString()));

            var list = new List<DeckCardState>();
            for (int i = 0; i < protos.Count; i++)
            {
                var pc = db.Cards[protos[i]];
                string suit = pc.Suit;
                if (isCheckered)
                {
                    if (suit == "Clubs") suit = "Spades";
                    else if (suit == "Diamonds") suit = "Hearts";
                }
                list.Add(new DeckCardState
                {
                    Suit = suit,
                    Value = pc.Value,
                    Id = Array.IndexOf(Ranks, pc.Value) + 2,
                    SortId = i + 1,
                    Center = "c_base"
                });
            }
            return list;
        }

        private void ComputeFreshDeckTargets(AnteDecision ad, int ante, List<DeckCardState> deck, ref string prevAnc, PRState pr)
        {
            var valid = deck.Where(c => c.Center != "m_stone").OrderBy(c => c.SortId).ToList();
            if (valid.Count > 0)
            {
                var idol = pr.PickFromList(valid, pr.Pseudoseed("idol" + ante));
                var mail = pr.PickFromList(valid, pr.Pseudoseed("mail" + ante));
                ad.IdolTargetZh = SuitZh(idol.Suit) + RankShort(idol.Value);
                ad.MailTargetZh = RankShort(mail.Value);
            }
            else
            {
                ad.IdolTargetZh = "-";
                ad.MailTargetZh = "-";
            }
            string prev = prevAnc;
            var suits = new[] { "Spades", "Hearts", "Clubs", "Diamonds" }.Where(s => s != prev).ToList();
            string anc = pr.PickFromList(suits, pr.Pseudoseed("anc" + ante));
            prevAnc = anc;
            ad.AncientTargetZh = SuitZh(anc);

            if (valid.Count > 0)
            {
                var cas = pr.PickFromList(valid, pr.Pseudoseed("cas" + ante));
                ad.CastleTargetZh = SuitZh(cas.Suit);
            }
            else ad.CastleTargetZh = "-";
        }

        private List<string> GetCurrentPool(string type, double? rarity, bool legendary, string append, int ante, SimContext ctx, out string fullPoolKey)
        {
            List<CenterDef> startingPool;
            string poolKey;

            if (type == "Joker")
            {
                double r = rarity.HasValue ? rarity.Value : ctx.Pr.Pseudorandom("rarity" + ante + (append ?? ""));
                int tier = legendary ? 4 : (r > 0.95 ? 3 : (r > 0.7 ? 2 : 1));
                startingPool = db.JokerRarityPools[tier];
                poolKey = "Joker" + tier + (!legendary && !string.IsNullOrEmpty(append) ? append : "");
            }
            else
            {
                startingPool = db.SetPools.ContainsKey(type) ? db.SetPools[type] : new List<CenterDef>();
                poolKey = type + (append ?? "");
            }

            var pool = new List<string>();
            int poolSize = 0;

            foreach (var v in startingPool)
            {
                bool add = false;
                if (type == "Enhanced") add = true;
                else if (type == "Tag")
                {
                    bool reqOk = v.Requires.Count == 0 || IsDiscovered(v.Requires[0], ctx);
                    bool anteOk = v.MinAnte <= 0 || v.MinAnte <= ante;
                    if (reqOk && anteOk) add = true;
                }
                else
                {
                    bool blocked = ctx.UsedJokers.Contains(v.Key) && !ctx.HasShowman;
                    bool unl = IsUnlocked(v, ctx);
                    if (!blocked && unl)
                    {
                        if (v.Set == "Voucher")
                        {
                            if (!ctx.UsedVouchers.Contains(v.Key) && !ctx.ShopVoucherExclusions.Contains(v.Key))
                            {
                                bool inc = true;
                                foreach (var req in v.Requires)
                                    if (!ctx.UsedVouchers.Contains(req)) inc = false;
                                if (inc) add = true;
                            }
                        }
                        else if (v.Set == "Planet")
                        {
                            bool softlock = GameDatabase.GetBool(v.Config, "softlock", false);
                            string ht = GameDatabase.GetStr(v.Config, "hand_type", "");
                            int played;
                            ctx.HandsPlayed.TryGetValue(ht, out played);
                            if (!softlock || played > 0) add = true;
                        }
                        else if (!string.IsNullOrEmpty(v.EnhancementGate))
                        {
                            if (ctx.ActiveEnhancements.Contains(v.EnhancementGate)) add = true;
                        }
                        else add = true;

                        if (v.Name == "Black Hole" || v.Name == "The Soul") add = false;
                    }
                }

                if (!string.IsNullOrEmpty(v.NoPoolFlag) && ctx.PoolFlags.Contains(v.NoPoolFlag)) add = false;
                if (!string.IsNullOrEmpty(v.YesPoolFlag) && !ctx.PoolFlags.Contains(v.YesPoolFlag)) add = false;

                if (add) { pool.Add(v.Key); poolSize++; }
                else pool.Add("UNAVAILABLE");
            }

            if (poolSize == 0)
            {
                pool.Clear();
                if (type == "Tarot") pool.Add("c_strength");
                else if (type == "Planet") pool.Add("c_pluto");
                else if (type == "Spectral") pool.Add("c_incantation");
                else if (type == "Voucher") pool.Add("v_blank");
                else if (type == "Tag") pool.Add("tag_handy");
                else pool.Add("j_joker");
            }

            fullPoolKey = poolKey + (!legendary ? ante.ToString() : "");
            return pool;
        }

        private bool IsUnlocked(CenterDef c, SimContext ctx)
        {
            if (c.Rarity == 4 || c.Unlocked) return true;
            if (ctx.Unlocked == null || ctx.Unlocked.Count == 0) return true;
            return ctx.Unlocked.Contains(c.Key);
        }

        private bool IsDiscovered(string key, SimContext ctx)
        {
            CenterDef c;
            if (db.Centers.TryGetValue(key, out c) && c.Discovered) return true;
            if (ctx.Discovered == null || ctx.Discovered.Count == 0) return true;
            return ctx.Discovered.Contains(key);
        }

        private string PollEdition(string key, double mod, bool noNeg, bool guaranteed, SimContext ctx)
        {
            double poll = ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed(key ?? "edition_generic"));
            if (guaranteed)
            {
                if (poll > 1.0 - 0.003 * 25 && !noNeg) return "negative";
                if (poll > 1.0 - 0.006 * 25) return "polychrome";
                if (poll > 1.0 - 0.02 * 25) return "holo";
                if (poll > 1.0 - 0.04 * 25) return "foil";
            }
            else
            {
                if (poll > 1.0 - 0.003 * mod && !noNeg) return "negative";
                if (poll > 1.0 - 0.006 * ctx.RateEdition * mod) return "polychrome";
                if (poll > 1.0 - 0.02 * ctx.RateEdition * mod) return "holo";
                if (poll > 1.0 - 0.04 * ctx.RateEdition * mod) return "foil";
            }
            return null;
        }

        private PredictedCard CreateCard(string type, string areaKind, bool legendary, double? rarity, bool soulable, string forcedKey, string keyAppend, int ante, SimContext ctx)
        {
            string actualType = type;
            string fKey = forcedKey;

            if (string.IsNullOrEmpty(fKey) && soulable)
            {
                if ((actualType == "Tarot" || actualType == "Spectral") && !(ctx.UsedJokers.Contains("c_soul") && !ctx.HasShowman))
                {
                    if (ctx.Pr.Pseudorandom("soul_" + actualType + ante) > 0.997) fKey = "c_soul";
                }
                if ((actualType == "Planet" || actualType == "Spectral") && !(ctx.UsedJokers.Contains("c_black_hole") && !ctx.HasShowman))
                {
                    if (ctx.Pr.Pseudorandom("soul_" + actualType + ante) > 0.997) fKey = "c_black_hole";
                }
            }

            if (actualType == "Base") fKey = "c_base";

            CenterDef center;
            if (!string.IsNullOrEmpty(fKey) && db.Centers.TryGetValue(fKey, out center))
            {
                if (center.Set != "Default") actualType = center.Set;
            }
            else
            {
                string fullKey;
                var pool = GetCurrentPool(actualType, rarity, legendary, keyAppend, ante, ctx, out fullKey);
                string picked = ctx.Pr.PickFromList(pool, ctx.Pr.Pseudoseed(fullKey));
                int it = 1;
                while (picked == "UNAVAILABLE" && it < 200)
                {
                    it++;
                    picked = ctx.Pr.PickFromList(pool, ctx.Pr.Pseudoseed(fullKey + "_resample" + it));
                }
                if (!db.Centers.TryGetValue(picked, out center)) center = db.Centers["j_joker"];
            }

            PlayingCardProto pc = null;
            if (actualType == "Base" || actualType == "Enhanced")
            {
                string ck = ctx.Pr.PickFromList(db.SortedCardKeys, ctx.Pr.Pseudoseed("front" + (keyAppend ?? "") + ante));
                pc = db.Cards[ck];
            }

            var res = new PredictedCard
            {
                Key = center.Key,
                Set = actualType,
                Center = center,
                PlayingCard = pc,
                Enhancement = actualType == "Enhanced" ? center.Key : null,
                Rarity = center.Rarity,
                Cost = center.Cost,
                DescZh = center.DescZh,
                NameZh = pc != null
                    ? (SuitZh(pc.Suit) + RankShort(pc.Value) + (center.Key != "c_base" ? "·" + center.NameZh : ""))
                    : center.NameZh
            };

            if (actualType == "Joker")
            {
                if (areaKind == "shop" || areaKind == "pack")
                {
                    double ep = ctx.Pr.Pseudorandom((areaKind == "pack" ? "packetper" : "etperpoll") + ante);
                    if (ctx.Stake >= 4 && ep > 0.7 && center.EternalCompat) res.Eternal = true;
                    else if (ctx.Stake >= 7 && ep > 0.4 && ep <= 0.7 && center.PerishableCompat) res.Perishable = true;

                    if (ctx.Stake >= 8 && ctx.Pr.Pseudorandom((areaKind == "pack" ? "packssjr" : "ssjr") + ante) > 0.7)
                        res.Rental = true;
                }
                res.Edition = PollEdition("edi" + (keyAppend ?? "") + ante, 1, false, false, ctx);
            }

            if (center.Key == "c_soul")
            {
                var soulClone = ctx.Clone();
                res.SoulLegendary = CreateCard("Joker", "jokers", true, null, false, null, "sou", ante, soulClone);
                res.NameZh = "灵魂 → " + res.SoulLegendary.NameZh;
            }
            else if (center.Key == "c_ouija" && areaKind == "pack")
            {
                // Only using Ouija advances this run-wide stream. Seeing the card doesn't.
                var preview = ctx.Pr.Clone();
                string rank = RankShort(preview.PickFromList(Ranks, preview.Pseudoseed("ouija")));
                res.NameZh += " → " + rank;
                res.DescZh = "下次使用时，所有手牌变成 " + rank + "，手牌上限减 1。";
            }

            return res;
        }

        private PredictedCard RollShopCard(int ante, SimContext ctx, List<string> tagQueue)
        {
            if (tagQueue != null && tagQueue.Count > 0)
            {
                int idx = tagQueue.FindIndex(t => t == "tag_rare" || t == "tag_uncommon");
                if (idx != -1)
                {
                    string tk = tagQueue[idx];
                    tagQueue.RemoveAt(idx);
                    var c = tk == "tag_rare"
                        ? CreateCard("Joker", "shop", false, 1.0, false, null, "rta", ante, ctx)
                        : CreateCard("Joker", "shop", false, 0.9, false, null, "uta", ante, ctx);
                    c.TagNote = "标签免费";
                    c.ForcedTag = tk;
                    c.Cost = 0;
                    ApplyStoreModifyTag(c, tagQueue);
                    return c;
                }
            }

            double total = ctx.RateJoker + ctx.RateTarot + ctx.RatePlanet + ctx.RatePlayingCard + ctx.RateSpectral;
            double polled = ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("cdt" + ante)) * total;

            string pcType = (ctx.UsedVouchers.Contains("v_illusion") && ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("illusion")) > 0.6)
                ? "Enhanced" : "Base";

            var buckets = new[]
            {
                new KeyValuePair<string, double>("Joker", ctx.RateJoker),
                new KeyValuePair<string, double>("Tarot", ctx.RateTarot),
                new KeyValuePair<string, double>("Planet", ctx.RatePlanet),
                new KeyValuePair<string, double>(pcType, ctx.RatePlayingCard),
                new KeyValuePair<string, double>("Spectral", ctx.RateSpectral)
            };

            double check = 0;
            foreach (var b in buckets)
            {
                if (polled > check && polled <= check + b.Value)
                {
                    var card = CreateCard(b.Key, "shop", false, null, false, null, "sho", ante, ctx);
                    if ((b.Key == "Base" || b.Key == "Enhanced") && ctx.UsedVouchers.Contains("v_illusion") &&
                        ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("illusion")) > 0.8)
                    {
                        double ep = ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("illusion"));
                        card.Edition = ep > 0.85 ? "polychrome" : (ep > 0.5 ? "holo" : "foil");
                    }
                    ApplyStoreModifyTag(card, tagQueue);
                    return card;
                }
                check += b.Value;
            }
            return CreateCard("Joker", "shop", false, null, false, null, "sho", ante, ctx);
        }

        private static void ApplyStoreModifyTag(PredictedCard card, List<string> tagQueue)
        {
            if (tagQueue == null || tagQueue.Count == 0 || card.Set != "Joker" || !string.IsNullOrEmpty(card.Edition)) return;
            for (int i = 0; i < tagQueue.Count; i++)
            {
                string t = tagQueue[i];
                string ed = t == "tag_negative" ? "negative" : t == "tag_polychrome" ? "polychrome" : t == "tag_holo" ? "holo" : t == "tag_foil" ? "foil" : null;
                if (ed != null)
                {
                    card.Edition = ed;
                    card.EditionTag = t;
                    card.Cost = 0;
                    card.TagNote = "标签赋版";
                    tagQueue.RemoveAt(i);
                    return;
                }
            }
        }

        private CenterDef GetPack(int ante, SimContext ctx)
        {
            if (!ctx.FirstShopBuffoon)
            {
                ctx.FirstShopBuffoon = true;
                return db.Centers["p_buffoon_normal_1"];
            }
            var boosters = db.SetPools["Booster"];
            double cume = 0;
            foreach (var b in boosters) cume += b.Weight;
            double poll = ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("shop_pack" + ante)) * cume;
            double it = 0;
            foreach (var b in boosters)
            {
                it += b.Weight;
                if (it >= poll && it - b.Weight <= poll) return b;
            }
            return boosters[0];
        }

        private PredictedPack OpenBoosterPack(CenterDef packCenter, int ante, SimContext ctx)
        {
            int size = GameDatabase.GetInt(packCenter.Config, "extra", 3);
            int choose = GameDatabase.GetInt(packCenter.Config, "choose", 1);
            var pack = new PredictedPack { PackCenter = packCenter, Size = size, Choose = choose };
            var tempAdded = new List<string>();

            string topPlanet = null;
            if (ctx.UsedVouchers.Contains("v_telescope"))
            {
                string bestH = null;
                int bestCnt = 0;
                foreach (string h in HandOrder)
                {
                    int cnt;
                    if (ctx.HandsPlayed.TryGetValue(h, out cnt) && cnt > bestCnt) { bestCnt = cnt; bestH = h; }
                }
                if (bestH != null)
                {
                    var pl = db.SetPools["Planet"].FirstOrDefault(x => GameDatabase.GetStr(x.Config, "hand_type", "") == bestH);
                    if (pl != null) topPlanet = pl.Key;
                }
            }

            string nm = packCenter.Name ?? "";
            for (int i = 0; i < size; i++)
            {
                PredictedCard card;
                if (nm.Contains("Arcana"))
                {
                    if (ctx.UsedVouchers.Contains("v_omen_globe") && ctx.Pr.Pseudorandom("omen_globe") > 0.8)
                        card = CreateCard("Spectral", "pack", false, null, true, null, "ar2", ante, ctx);
                    else
                        card = CreateCard("Tarot", "pack", false, null, true, null, "ar1", ante, ctx);
                }
                else if (nm.Contains("Celestial"))
                {
                    if (i == 0 && topPlanet != null)
                        card = CreateCard("Planet", "pack", false, null, true, topPlanet, "pl1", ante, ctx);
                    else
                        card = CreateCard("Planet", "pack", false, null, true, null, "pl1", ante, ctx);
                }
                else if (nm.Contains("Spectral"))
                {
                    card = CreateCard("Spectral", "pack", false, null, true, null, "spe", ante, ctx);
                }
                else if (nm.Contains("Standard"))
                {
                    bool enh = ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("stdset" + ante)) > 0.6;
                    card = CreateCard(enh ? "Enhanced" : "Base", "pack", false, null, true, null, "sta", ante, ctx);
                    card.Edition = PollEdition("standard_edition" + ante, 2, true, false, ctx);
                    if (ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("stdseal" + ante)) > 0.8)
                    {
                        double sp = ctx.Pr.PseudorandomSeed(ctx.Pr.Pseudoseed("stdsealtype" + ante));
                        card.Seal = sp > 0.75 ? "Red" : (sp > 0.5 ? "Blue" : (sp > 0.25 ? "Gold" : "Purple"));
                    }
                }
                else
                {
                    card = CreateCard("Joker", "pack", false, null, true, null, "buf", ante, ctx);
                }

                if (card.Key != "c_base" && !ctx.UsedJokers.Contains(card.Key))
                {
                    ctx.UsedJokers.Add(card.Key);
                    tempAdded.Add(card.Key);
                }
                pack.Cards.Add(card);
            }

            foreach (string k in tempAdded) ctx.UsedJokers.Remove(k);
            return pack;
        }

        private string GetNewBoss(int ante, int winAnte, Dictionary<string, int> bossesUsed, PRState pr)
        {
            int eff = Math.Max(1, ante);
            bool showdown = ante >= 2 && (ante % winAnte == 0);
            var eligible = new Dictionary<string, int>();

            foreach (var kv in db.Blinds)
            {
                var b = kv.Value;
                if (!b.IsBoss) continue;
                if (!b.IsShowdown && !showdown && b.BossMin <= eff)
                {
                    int u;
                    bossesUsed.TryGetValue(kv.Key, out u);
                    eligible[kv.Key] = u;
                }
                else if (b.IsShowdown && showdown)
                {
                    int u;
                    bossesUsed.TryGetValue(kv.Key, out u);
                    eligible[kv.Key] = u;
                }
            }

            int minUse = 100;
            foreach (int u in eligible.Values)
                if (u <= minUse) minUse = u;

            var keys = eligible.Where(kv => kv.Value <= minUse).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            string picked = pr.PickFromList(keys, pr.Pseudoseed("boss"));
            int cur;
            bossesUsed.TryGetValue(picked, out cur);
            bossesUsed[picked] = cur + 1;
            return picked;
        }

        private string GetNextVoucher(int ante, SimContext ctx, bool fromTag)
        {
            string fullKey;
            var pool = GetCurrentPool("Voucher", null, false, null, ante, ctx, out fullKey);
            string keyToUse = fromTag ? "Voucher_fromtag" : fullKey;
            string picked = ctx.Pr.PickFromList(pool, ctx.Pr.Pseudoseed(keyToUse));
            int it = 1;
            while (picked == "UNAVAILABLE" && it < 200)
            {
                it++;
                picked = ctx.Pr.PickFromList(pool, ctx.Pr.Pseudoseed(keyToUse + "_resample" + it));
            }
            return picked;
        }

        private string GetNextTag(int ante, SimContext ctx)
        {
            string fullKey;
            var pool = GetCurrentPool("Tag", null, false, null, ante, ctx, out fullKey);
            string picked = ctx.Pr.PickFromList(pool, ctx.Pr.Pseudoseed(fullKey));
            int it = 1;
            while (picked == "UNAVAILABLE" && it < 200)
            {
                it++;
                picked = ctx.Pr.PickFromList(pool, ctx.Pr.Pseudoseed(fullKey + "_resample" + it));
            }
            return picked;
        }

        public static string EditionZh(string ed)
        {
            if (ed == "negative") return "负片";
            if (ed == "polychrome") return "多彩";
            if (ed == "holo") return "镭射";
            if (ed == "foil") return "闪箔";
            return "";
        }

        public static string SealZh(string seal)
        {
            if (seal == "Red") return "红封";
            if (seal == "Blue") return "蓝封";
            if (seal == "Gold") return "金封";
            if (seal == "Purple") return "紫封";
            return "";
        }

        public static string SuitZh(string suit)
        {
            if (suit == "Spades") return "♠黑桃";
            if (suit == "Hearts") return "♥红桃";
            if (suit == "Clubs") return "♣梅花";
            if (suit == "Diamonds") return "♦方片";
            return suit;
        }

        public static string RankShort(string val)
        {
            if (val == "Ace") return "A";
            if (val == "King") return "K";
            if (val == "Queen") return "Q";
            if (val == "Jack") return "J";
            return val;
        }

        private static string FormatCardInline(PredictedCard c)
        {
            var sb = new StringBuilder(c.NameZh);
            var tags = new List<string>();
            if (!string.IsNullOrEmpty(c.Edition)) tags.Add(EditionZh(c.Edition));
            if (c.Eternal) tags.Add("永恒");
            if (c.Perishable) tags.Add("易腐");
            if (c.Rental) tags.Add("租用");
            if (!string.IsNullOrEmpty(c.Seal)) tags.Add(SealZh(c.Seal));
            if (tags.Count > 0) sb.Append("[" + string.Join("·", tags) + "]");
            return sb.ToString();
        }

        private static string ShortDesc(string desc)
        {
            if (string.IsNullOrEmpty(desc)) return "";
            return desc.Length > 34 ? desc.Substring(0, 34) + "..." : desc;
        }

        private static double GetConfigDouble(Dictionary<string, object> cfg, string k, double defVal)
        {
            return GameDatabase.GetDouble(cfg, k, defVal);
        }

        private static string MapStateZh(int state)
        {
            switch (state)
            {
                case 1: return "出牌选牌中";
                case 5: return "商店购物中";
                case 7: return "盲注选择中";
                case 8: return "回合结算中";
                case 9: return "塔罗包选牌中";
                case 15: return "幻灵包选牌中";
                case 10:
                case 17:
                case 18: return "开包选牌中";
                default: return "对局进行中";
            }
        }
    }
}
