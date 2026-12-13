using System;
using System.Collections.Generic;
using System.Linq;

namespace BalatroAssistant
{
    public class DrawQueue
    {
        public string Blind;
        public string Status;
        public bool Live;
        public List<DeckCardState> Hand = new List<DeckCardState>();
        public List<DeckCardState> Remaining = new List<DeckCardState>();
    }

    public static class DrawPredictor
    {
        // Each played blind advances nr{ante} once. The game sorts the whole deck
        // by sort_id before shuffling, then draws from the end of the array.
        public static List<DeckCardState> Shuffle(IEnumerable<DeckCardState> cards, PRState stream, int ante)
        {
            return Shuffle(cards, stream, "nr" + ante);
        }

        private static List<DeckCardState> Shuffle(IEnumerable<DeckCardState> cards, PRState stream, string key)
        {
            var ordered = cards.OrderBy(c => c.SortId).ToList();
            var rng = new LuaJitRng(stream.Pseudoseed(key));
            for (int i = ordered.Count - 1; i > 0; --i)
            {
                int j = rng.RandomInt(i + 1) - 1;
                var temp = ordered[i];
                ordered[i] = ordered[j];
                ordered[j] = temp;
            }
            ordered.Reverse();
            return ordered;
        }

        private static int NormalLimit(RunTelemetry run, int startingSize)
        {
            if (run == null || run.HandSize < 0) return startingSize;
            int limit = run.HandSize - run.TempHandSize;
            if (run.BossState == "Current" && run.CurrentBoss == "bl_manacle" && !run.BlindDisabled)
                limit++;
            return Math.Max(0, limit);
        }

        private static DrawQueue LiveQueue(List<DeckCardState> deck, RunTelemetry run, bool requireHand = true)
        {
            if (run.DrawOrder == null || (requireHand && run.HandOrder == null)) return null;
            var q = new DrawQueue { Live = true, Status = run.InHandPack ? "开包中" : "对局中" };
            var byId = deck.GroupBy(c => c.SortId).ToDictionary(g => g.Key, g => g.First());
            if (run.HandOrder != null)
                q.Hand = run.HandOrder.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            q.Remaining = run.DrawOrder.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            return q;
        }

        private static DrawQueue Deal(List<DeckCardState> pile, int size)
        {
            if (pile == null) return new DrawQueue { Status = "等待实时牌堆" };
            return new DrawQueue
            {
                Status = pile.Count == 0 ? "牌堆为空" : "预计",
                Hand = pile.Take(size).ToList(),
                Remaining = pile.Skip(size).ToList()
            };
        }

        private static bool DealsHand(SkipTagOutcome tag)
        {
            return tag != null && (tag.TagDef.Key == "tag_charm" || tag.TagDef.Key == "tag_ethereal");
        }

        private static int SuitOrder(DeckCardState card)
        {
            return card.Suit == "Spades" ? 4 : card.Suit == "Hearts" ? 3 : card.Suit == "Clubs" ? 2 : 1;
        }

        private static List<DeckCardState> PreviewPack(PredictedPack pack, List<DeckCardState> pile, int limit)
        {
            if (pack.PackCenter.Kind != "Arcana" && pack.PackCenter.Kind != "Spectral") return pile;
            var draw = pack.OpeningDraw = Deal(pile, limit);
            if (pile == null) return null;
            // Closing a pack puts the displayed hand at the bottom of the deck.
            // Assume default rank sorting until a real hand order becomes available.
            var returned = draw.Hand.OrderByDescending(c => c.Center == "m_stone" ? -SuitOrder(c) : c.Id)
                .ThenByDescending(c => c.Id).ThenByDescending(SuitOrder).ThenBy(c => c.SortId);
            return draw.Remaining.Concat(returned).ToList();
        }

        private static void PopulatePacks(AnteDecision ad, List<DeckCardState> deck, PRState stream,
            RunTelemetry current, int limit)
        {
            bool atBig = current != null && (current.SmallState == "Skipped" || current.SmallState == "Defeated"
                || current.SmallState == "Hide" || current.BigState == "Select" || current.BlindOn == "Big");
            List<DeckCardState> smallPile = null, bigPile = null;
            if (current != null && (current.InHandPack || ad.OnTableBoosters.Count > 0 ||
                DealsHand(atBig ? ad.BigTagOutcome : ad.SmallTagOutcome)))
            {
                var live = LiveQueue(deck, current, current.InHandPack);
                if (current.InHandPack)
                    ad.ActivePackDraw = live ?? new DrawQueue { Live = true, Status = "等待实时牌堆" };
                var pile = live == null ? null : live.Remaining.Concat(live.Hand).ToList();
                // Leaving the shop and immediately skipping does not shuffle or buy any packs.
                if (atBig) bigPile = pile;
                else smallPile = pile;
                foreach (var pack in ad.OnTableBoosters)
                    pile = PreviewPack(pack, pile, limit);
            }

            // Only the receiving ante owns the post-Boss shop. In a fresh forecast
            // that shop precedes Small, except at the very start of a run.
            if (ad.ShopAnte != ad.Ante) return;
            bool firstShopBeforeSmall = current == null && ad.Ante > 1;
            if (current == null && ad.Ante == 1 && DealsHand(ad.SmallTagOutcome))
                smallPile = Shuffle(deck, stream, "shuffle");
            // Big assumes Small was played unless its skip is already in the snapshot.
            bool cashOutBeforeBig = current == null || !atBig || current.State == 8;
            for (int i = 0; i < ad.Packs.Count; i += 2)
            {
                // Both packs share this shuffle, even when neither deals a hand.
                var pile = Shuffle(deck, stream, "cashout" + ad.ShopAnte);
                if (firstShopBeforeSmall && i == 0) smallPile = pile;
                if (cashOutBeforeBig && i == (firstShopBeforeSmall ? 2 : 0)) bigPile = pile;
                pile = PreviewPack(ad.Packs[i], pile, limit);
                if (i + 1 < ad.Packs.Count) PreviewPack(ad.Packs[i + 1], pile, limit);
            }
            if (DealsHand(ad.SmallTagOutcome)) ad.SmallTagOutcome.OpeningDraw = Deal(smallPile, limit);
            if (DealsHand(ad.BigTagOutcome)) ad.BigTagOutcome.OpeningDraw = Deal(bigPile, limit);
        }

        public static void Populate(AnteDecision ad, List<DeckCardState> deck, PRState pr,
            RunTelemetry run, int startingSize)
        {
            bool current = run != null && ad.Ante == run.Ante;
            // ROUND_EVAL after a Boss contains the new ante and the old blind flags.
            bool oldBlinds = current && run.BossState == "Defeated";
            int limit = NormalLimit(run, startingSize);
            int juggle = current ? run.QueuedTags.Count(k => k == "tag_juggle") * 3 : 0;
            var stream = pr.Clone();
            PopulatePacks(ad, deck, stream, current ? run : null, limit);
            foreach (string blind in new[] { "Small", "Big", "Boss" })
            {
                string state = !current || oldBlinds ? null :
                    blind == "Small" ? run.SmallState : blind == "Big" ? run.BigState : run.BossState;
                if (state == "Skipped" || state == "Defeated" || state == "Hide")
                {
                    ad.DrawQueues.Add(new DrawQueue { Blind = blind,
                        Status = state == "Skipped" ? "已跳过" : state == "Hide" ? "未开放" : "已完成" });
                    continue;
                }
                bool playing = current && !oldBlinds && (run.State == 1 || run.State == 2 || run.State == 3);
                if (playing && (state == "Current" || (state == null && run.BlindOn == blind)))
                {
                    // nr has already advanced. Do not consume a second shuffle.
                    var live = LiveQueue(deck, run) ?? new DrawQueue { Live = true, Status = "等待实时牌堆" };
                    live.Blind = blind;
                    ad.DrawQueues.Add(live);
                    continue;
                }
                if (current && !oldBlinds && state == null &&
                    ((blind == "Small" && run.BlindOn == "Big") || (blind != "Boss" && run.BossBeforeShop)))
                {
                    ad.DrawQueues.Add(new DrawQueue { Blind = blind, Status = "已过" });
                    continue;
                }
                var draws = Shuffle(deck, stream, ad.Ante);
                int size = limit + juggle;
                juggle = 0;
                if (blind == "Boss" && ad.Boss != null && ad.Boss.Key == "bl_manacle"
                    && (run == null || !run.OwnedJokerKeys.Contains("j_chicot"))) size--;
                var q = Deal(draws, Math.Max(0, size));
                q.Blind = blind;
                ad.DrawQueues.Add(q);
            }
        }
    }
}
