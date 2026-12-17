using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BalatroAssistant;

internal static class DesktopTests
{
    private static GameDatabase db;
    private static string root;
    private static int checks;
    private static readonly DateTime Epoch = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        checks++;
    }

    private static void Write(string file, string content, int seconds)
    {
        string path = Path.Combine(root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content, new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path, Epoch.AddSeconds(seconds));
    }

    private static RunTelemetry Read(int profile = 1)
    {
        int actual;
        HashSet<string> unlocked, discovered;
        RunTelemetry run;
        List<HistoryEntry> history;
        LocalStateReader.LoadLocalTelemetry(root, db, out actual, out unlocked, out discovered, out run, out history);
        Check(actual == profile, "Wrong profile");
        return run;
    }

    private static DecisionReport Analyze(RunTelemetry run)
    {
        return new DecisionAnalyzer(db).BuildReport(run, 1, null, null, null, 2);
    }

    private static void Sources()
    {
        const string live = "live_state.json", save = "1/save.jkr", log = "seed_history.txt";
        const string snapshot = @"{""in_run"":true,""seed"":""TEST"",""state"":7,""round"":3,
            ""pseudorandom"":{""hashed_seed"":0.25},""queued_tags"":{},""deck"":{},
            ""current_round"":{""idol_card"":{""rank"":""9"",""suit"":""Diamonds""},
            ""mail_card"":{""rank"":""4""},""castle_card"":{""suit"":""Clubs""},""ancient_suit"":""Hearts""}}";
        const string saved = @"return {[""STATE""]=7,[""GAME""]={[""pseudorandom""]={[""seed""]=""TEST"",[""hashed_seed""]=0.25},
            [""round""]=3,[""blind_on_deck""]=""Boss"",[""round_resets""]={[""ante""]=1,
            [""blind_states""]={[""Big""]=""Skipped"",[""Boss""]=""Select""}}}}";
        const string start = "[2026-12-13 16:00:00] [开局] | 种子: TEST (指定种子) | 牌组: 幽灵牌组 | 赌注: 黑注";
        Check(Analyze(Read()).Antes.Count == 0, "Empty directory showed a sample run");
        Write(live, snapshot, 1);
        var run = Read();
        Check(run.Source == live && run.Round == 3, "First live snapshot without save");
        var ad = Analyze(run).Antes.First();
        Check(ad.IdolTargetZh == "♦方片9" && ad.MailTargetZh == "4" &&
              ad.AncientTargetZh == "♥红桃" && ad.CastleTargetZh == "♣梅花", "Current round targets were rerolled");
        Write(save, saved, 3);
        run = Read();
        Check(run.Source == live && run.BlindOn == "Boss" && run.ShopAnte == 2, "Legacy live snapshot and matching save");
        Write(save, saved, 4);
        Check(Read().Source == "save.jkr", "Newer save outside tolerance");
        Write(save, saved.Replace("TEST", "OTHER"), 2);
        Check(Read().Seed == "OTHER", "Tolerance applied across seeds");
        Write(live, "{", 4);
        Check(Read().Seed == "OTHER", "Partial JSON hid valid save");
        Write(live, snapshot, 5);
        Write(save, saved.Substring(0, saved.Length - 1), 8);
        Check(Read().Source == live, "Partial save hid valid JSON");
        Write(save, saved, 9);
        Write(log, start, 10);
        run = Read();
        Check(run.Source == log && run.Round == 0 && run.Seeded && run.BackKey == "b_ghost" && run.Stake == 4,
              "Same-seed restart did not reset progress");
        Write(live, snapshot, 11);
        Write(log, start.Replace("开局", "通关"), 12);
        Check(Read().Round == 3, "Win should allow endless continuation");
        Write(live, @"{""in_run"":false}", 13);
        Check(Read() == null, "Menu resurrected save");
        Write(live, @"{""in_run"":true,""state"":4,""seed"":""TEST""}", 14);
        Check(Read() == null, "Game over resurrected save");
        Write(live, snapshot, 15);
        foreach (string end in new[] { "失败结算", "无尽结束" })
        {
            Write(log, start.Replace("开局", end), 16);
            Check(Read() == null, "Ended history resurrected run: " + end);
        }
        Write("settings.jkr", @"return {[""profile""]=3}", 17);
        Write("3/save.jkr", saved.Replace("TEST", "THIRD"), 18);
        Check(Read(3).Seed == "THIRD", "Profile 3 save");
    }

    private static string Card(PredictedCard c)
    {
        return string.Join("/", c.Key, c.Edition, c.Eternal, c.Perishable, c.Rental, c.Cost, c.Seal, c.ForcedTag,
                           c.PlayingCard == null ? "" : c.PlayingCard.Key);
    }

    private static void Shops()
    {
        var run = new RunTelemetry {
            Seed = "VL9HS5G1", InRun = true, State = 7, Ante = 1, BlindAnte = 1, Stake = 8,
            CurrentVoucher = "v_blank", CurrentSmallTag = "tag_rare", CurrentBigTag = "tag_rare",
            BlindOn = "Small", SmallState = "Select", BigState = "Upcoming", BossState = "Upcoming"
        };
        run.Pseudorandom["hashed_seed"] = PRState.Pseudohash(run.Seed);
        run.Pseudorandom["Voucher_fromtag"] = 0.25;
        var initial = Analyze(run).Antes[0];
        run.SmallState = "Skipped";
        run.BlindOn = "Big";
        run.BigState = "Select";
        run.QueuedTags.Add("tag_rare");
        var small = Analyze(run).Antes[0];
        Check(small.ShopAnte == 1 && small.Voucher.Key == "v_blank" && small.SmallTagOutcome == null,
              "Skipping only Small should keep ante 1");
        Check(Card(initial.SmallTagOutcome.RewardCards.Single()) == Card(small.ShopQueue[0]), "Small preview");

        run.BigState = "Skipped";
        run.BlindOn = "Boss";
        run.BossState = "Select";
        run.QueuedTags.AddRange(new[] { "tag_rare", "tag_voucher", "tag_voucher" });
        var predicted = Analyze(run);
        var shop = predicted.Antes[0];
        var next = predicted.Antes[1];
        Check(shop.ShopAnte == 2 && next.HasIncomingShop && shop.Voucher.Key == next.Voucher.Key,
              "Boss shop must offer the next natural voucher");
        Check(shop.BigTagOutcome == null && shop.SmallTagOutcome == null, "Skipped blinds still offered");
        Check(Card(small.BigTagOutcome.RewardCards.Single()) == Card(shop.ShopQueue[1]), "Second rare preview");
        Check(shop.ShopQueue[0].Key != shop.ShopQueue[1].Key, "Duplicate rare in same shop");
        Check(shop.BonusTagVouchers.Select(v => v.Key).Concat(new[] { shop.Voucher.Key }).Distinct().Count() == 3,
              "Repeated voucher tags must exclude the natural and previous vouchers");
        for (int i = 0; i < 2; i++)
        {
            var rare = shop.ShopQueue[i];
            Check(rare.Rarity == 3 && rare.Cost == 0 &&
                  Card(predicted.PendingQueuedTags[i].RewardCards.Single()) == Card(rare), "Rare queue " + i);
            Check(predicted.PendingQueuedTags[2 + i].RewardVoucher.Key == shop.BonusTagVouchers[i].Key, "Voucher queue " + i);
        }

        run.State = 1;
        run.BossState = "Current";
        Check(run.ShopAnte == 2, "Fighting Boss");
        run.Ante = 2;
        Check(run.ShopAnte == 2, "Ante advanced before round evaluation");
        run.State = 8;
        run.BossState = "Defeated";
        run.CurrentVoucher = next.Voucher.Key;
        var actual = Analyze(run).Antes[0];
        Check(actual.ShopAnte == 2 && actual.Voucher.Key == run.CurrentVoucher, "Double advance at cash out");
        Check(shop.ShopQueue.Select(Card).SequenceEqual(actual.ShopQueue.Select(Card)), "Next-ante shop mismatch");
        Check(shop.BonusTagVouchers.Select(v => v.Key).SequenceEqual(actual.BonusTagVouchers.Select(v => v.Key)),
              "Next-ante voucher mismatch");
        Check(shop.Packs.Select(p => p.PackCenter.Key).SequenceEqual(actual.Packs.Select(p => p.PackCenter.Key)) &&
              shop.Packs.SelectMany(p => p.Cards).Select(Card).SequenceEqual(actual.Packs.SelectMany(p => p.Cards).Select(Card)),
              "Next-ante pack mismatch");
        run.State = 5;
        run.BlindAnte = 2;
        run.QueuedTags.Clear();
        run.ShopVoucherKeys.Add(run.CurrentVoucher);
        run.ShopVoucherKeys.Add(shop.BonusTagVouchers[0].Key);
        var opened = Analyze(run).Antes[0];
        Check(opened.InShop && opened.ShopAnte == 2 && opened.BonusTagVouchers.Single().Key == shop.BonusTagVouchers[0].Key,
              "Already-open shop");
        run.UsedVouchers.Add(run.CurrentVoucher);
        run.CurrentVoucher = null;
        run.ShopVoucherKeys.Clear();
        Check(Analyze(run).Antes[0].Voucher == null, "Redeemed voucher was regenerated");
    }

    private static void Draws()
    {
        // Independent vectors captured with the game's LuaJIT math.randomseed / math.random.
        var deck = new DecisionAnalyzer(db).BuildInitialDeck("TEST", "b_red", null);
        deck.Reverse();
        var pr = new PRState("TEST", null);
        var nearHalf = new PRState("TEST111", null);
        nearHalf.Pseudoseed("nr1");
        Check(nearHalf.Map["nr1"] == 0.3343870149144, "The 13th decimal was rounded twice");
        var answers = new[] {
            "36,43,23,1,26,15,6,33,3,13", "51,40,8,42,15,49,9,34,30,27",
            "44,5,3,19,13,22,43,40,14,28", "42,34,12,28,20,35,45,52,26,9"
        };
        for (int i = 0; i < answers.Length; ++i)
        {
            var draws = DrawPredictor.Shuffle(deck, pr, i == 3 ? 2 : 1);
            string actual = string.Join(",", draws.Take(10).Select(c => c.SortId));
            Check(actual == answers[i], "Shuffle " + i + ": " + actual);
            Check(draws.Distinct().Count() == 52, "Shuffle lost cards");
        }
        foreach (var pair in new[] { "537B22BY 33,25,2,36,31,24,51,41,29,21", "VL9HS5G1 35,18,34,45,22,11,5,4,20,16" })
        {
            var input = pair.Split(' ');
            var draws = DrawPredictor.Shuffle(deck, new PRState(input[0], null), 1);
            Check(string.Join(",", draws.Take(10).Select(c => c.SortId)) == input[1], input[0]);
        }
        var run = new RunTelemetry {
            Seed = "TEST", Ante = 1, State = 7, BlindOn = "Boss", SmallState = "Skipped", BigState = "Skipped",
            BossState = "Select", CurrentBoss = "bl_manacle", HandSize = 8, Deck = deck
        };
        run.QueuedTags.Add("tag_juggle");
        var report = Analyze(run);
        var queues = report.Antes[0].DrawQueues;
        Check(queues[0].Hand.Count == 0 && queues[1].Hand.Count == 0, "Skipped blind drew cards");
        Check(queues[2].Hand.Count == 10 && queues[2].Hand[0].SortId == 36, "Boss did not use first shuffle / hand limit");
        Check(report.Antes[1].DrawQueues[0].Hand[0].SortId == 42, "Wrong ante stream");
        run.State = 1;
        run.BlindOn = "Big";
        run.BigState = "Current";
        run.BossState = "Upcoming";
        run.QueuedTags.Clear();
        run.Pseudorandom["nr1"] = 0.3704991951069;
        run.HandOrder = new List<int> { 21, 8 };
        run.DrawOrder = new List<int> { 9, 5, 33 };
        queues = Analyze(run).Antes[0].DrawQueues;
        Check(queues[1].Live && queues[1].Hand.First().SortId == 21 &&
            queues[1].Remaining.Select(c => c.SortId).SequenceEqual(run.DrawOrder), "Live pile order");
        Check(queues[2].Hand.First().SortId == 51, "Current blind consumed another shuffle");
        Check(run.Pseudorandom["nr1"] == 0.3704991951069 && deck.First().SortId == 52, "Input mutated");
    }

    private static void LiveOrder()
    {
        Write("live_state.json", @"{""in_run"":true,""seed"":""PLAY"",""ante"":2,""state"":1,
            ""current_round"":{""blind_on"":""Big"",""blind_states"":{""Small"":""Skipped"",""Big"":""Current"",""Boss"":""Upcoming""}},
            ""deck"":[{""sort_id"":22,""center"":""m_glass"",""seal"":""Gold"",""edition"":""foil""},
              {""sort_id"":33,""face_down"":true,""center"":""m_steel"",""seal"":""Red"",""edition"":""holo""},
              {""sort_id"":11}],
            ""draw_order"":[22,11],""hand_order"":[33],""hand_size"":10}", 25);
        var run = Read(3);
        var report = Analyze(run);
        var row = report.Antes[0].DrawQueues[1];
        Check(run.HandSize == 10 && row.Live && row.Hand.Single().FaceDown, "Hand flags from JSON");
        var held = row.Hand.Single();
        Check(held.Center == "m_steel" && held.Seal == "Red" && held.Edition == "holo", "Combined hand effects");
        var next = row.Remaining.First();
        Check(next.Center == "m_glass" && next.Seal == "Gold" && next.Edition == "foil", "Combined upcoming effects");
        var boss = report.Antes[0].DrawQueues[2];
        var shuffled = boss.Hand.Concat(boss.Remaining).Single(c => c.SortId == 33);
        Check(shuffled.Center == held.Center && shuffled.Seal == held.Seal && shuffled.Edition == held.Edition,
            "Identical ranks lost their modifiers on shuffle");
        Check(row.Remaining.Select(c => c.SortId).SequenceEqual(new[] { 22, 11 }), "JSON deck reversed");
        Check(report.EarlierAntes.Single().Ante == 1 && report.Antes[0].IsCurrentAnte, "Ante timeline");
        Write("3/save.jkr", @"return {[""STATE""]=1,[""GAME""]={[""pseudorandom""]={[""seed""]=""PLAY""},
            [""blind_on_deck""]=""Small"",[""round_resets""]={[""blind_states""]={[""Small""]=""Current""}}},
            [""cardAreas""]={[""hand""]={[""config""]={[""card_limit""]=8},[""cards""]={
                [1]={[""base""]={},[""sort_id""]=33,[""facing""]=""back"",[""seal""]=""Red"",
                [""save_fields""]={[""center""]=""m_steel""},[""edition""]={[""holo""]=true}}}},
                [""deck""]={[""cards""]={[2]={[""base""]={},[""sort_id""]=22},[1]={[""base""]={},[""sort_id""]=11}}}}}", 30);
        var saved = Read(3);
        Check(saved.Source == "save.jkr" && saved.HandSize == 8, "Save hand size");
        var savedRow = Analyze(saved).Antes[0].DrawQueues[0];
        var savedCard = savedRow.Hand.Single();
        Check(savedCard.Center == held.Center && savedCard.Seal == held.Seal && savedCard.Edition == held.Edition,
            "Save and live snapshots disagree on combined effects");
        Check(savedRow.Hand.Single().SortId == 33 && savedRow.Remaining.Select(c => c.SortId).SequenceEqual(new[] { 22, 11 }),
            "Save should pop the highest numerical deck position first");
    }

    private static void PackDraws()
    {
        const string arcana = "p_arcana_mega_1", spectral = "p_spectral_normal_1";
        var run = new RunTelemetry {
            Seed = "TEST", InRun = true, State = 5, FirstShopBuffoon = true, HandSize = 3,
            Deck = new DecisionAnalyzer(db).BuildInitialDeck("TEST", "b_red", null),
            HandOrder = new List<int>(), DrawOrder = Enumerable.Range(1, 52).Reverse().ToList(),
            ShopBoosterKeys = new List<string> { arcana, spectral }
        };
        var effect = run.Deck.Single(c => c.SortId == 51);
        effect.Center = "m_steel";
        effect.Seal = "Red";
        effect.Edition = "holo";
        run.Pseudorandom["shop_pack2"] = 0.078;
        run.Pseudorandom["cashout2"] = 0.125;
        var report = Analyze(run);
        var shop = report.Antes[0];
        var first = shop.OnTableBoosters[0].OpeningDraw;
        var second = shop.OnTableBoosters[1].OpeningDraw;
        Check(shop.ActivePackDraw == null && first.Hand.Select(c => c.SortId).SequenceEqual(new[] { 52, 51, 50 }),
              "Arcana should draw the hand limit from the shop pile, once per pack");
        Check(first.Hand[1].Center == "m_steel" && first.Hand[1].Seal == "Red" && first.Hand[1].Edition == "holo",
              "Pack hand lost combined effects");
        Check(second.Hand.Select(c => c.SortId).SequenceEqual(new[] { 49, 48, 47 }), "Consecutive pack reused first hand");

        // Three future shops. The middle shop has no hand packs but still advances cashout2.
        var future = report.Antes[1];
        var packs = future.Packs;
        Check(packs.Count == 6 && packs.Select(p => p.OpeningDraw != null)
            .SequenceEqual(new[] { true, true, false, false, false, true }), "Unexpected hand pack slots");
        Check(packs[0].OpeningDraw.Hand.Select(c => c.SortId).SequenceEqual(new[] { 6, 51, 14 }) &&
              packs[1].OpeningDraw.Hand.Select(c => c.SortId).SequenceEqual(new[] { 7, 22, 13 }) &&
              packs[5].OpeningDraw.Hand.Select(c => c.SortId).SequenceEqual(new[] { 5, 8, 46 }),
              "Future shops should shuffle once per pair using cashout2");
        Check(future.DrawQueues[0].Hand.First().SortId == 42 && run.Pseudorandom.Count == 2 &&
              run.Pseudorandom["cashout2"] == 0.125 && run.Pseudorandom["shop_pack2"] == 0.078 &&
              run.DrawOrder.First() == 52 && run.DrawOrder.Count == 52, "Pack previews changed the blind stream or live state");

        run.ShopBoosterKeys[0] = "p_standard_normal_1";
        var mixed = Analyze(run).Antes[0].OnTableBoosters;
        Check(mixed[0].OpeningDraw == null && mixed[1].OpeningDraw.Hand.First().SortId == 52,
              "Standard pack consumed a hand");
        run.ShopBoosterKeys.RemoveAt(0);
        run.HandOrder = new List<int> { 51, 52, 50 };
        run.DrawOrder = new List<int> { 49, 48 };
        run.Deck = run.Deck.Where(c => c.SortId >= 48).ToList();
        foreach (int state in new[] { 9, 15 })
        {
            run.State = state;
            report = Analyze(run);
            var live = report.Antes[0].ActivePackDraw;
            Check(live != null && live.Live && live.Hand.Select(c => c.SortId).SequenceEqual(run.HandOrder) &&
                  live.Remaining.Select(c => c.SortId).SequenceEqual(run.DrawOrder) && report.Antes[1].ActivePackDraw == null,
                  "Active pack did not preserve live order in state " + state);
            var upcoming = report.Antes[0].OnTableBoosters.Single().OpeningDraw;
            Check(upcoming.Hand.Select(c => c.SortId).SequenceEqual(new[] { 49, 48, 51 }),
                  "Short pile must draw the returned hand from left to right");
        }
        run.State = 10;
        Check(Analyze(run).Antes[0].ActivePackDraw == null, "Celestial pack should have no live hand");
    }

    private static void SkipPack()
    {
        // F3U8I6MW after Small on ante 4. Another pack has already rotated the pile.
        var run = new RunTelemetry {
            InRun = true, Seed = "F3U8I6MW", BackKey = "b_ghost", Stake = 4, Ante = 4, BlindAnte = 4,
            State = 5, BlindOn = "Small", SmallState = "Defeated", BigState = "Upcoming",
            BossState = "Upcoming", CurrentBigTag = "tag_ethereal", HandSize = 8,
            HandOrder = new List<int>(), DrawOrder = new List<int>()
        };
        run.Pseudorandom["cashout4"] = 0.9311048725691;
        run.Deck = new DecisionAnalyzer(db).BuildInitialDeck(run.Seed, run.BackKey, null);
        foreach (string key in "C_A H_3 S_A S_K S_7 H_J C_7 D_2 D_5 S_Q H_2".Split(' '))
        {
            var pc = db.Cards[key];
            var card = run.Deck.Single(c => c.Suit == pc.Suit && c.Value == pc.Value);
            if (key == "H_J") card.Center = "m_steel";
            run.DrawOrder.Add(card.SortId);
        }
        var tag = Analyze(run).Antes[0].BigTagOutcome;
        Check(tag.RewardCards.Select(c => c.Key).SequenceEqual(new[] { "c_cryptid", "c_ouija" }) &&
              tag.RewardCards[1].NameZh == "占卜 → K" && !run.Pseudorandom.ContainsKey("ouija"),
              "Ethereal Tag / next Ouija did not match the game");
        Check(tag.OpeningDraw.Hand.Select(c => c.SortId).SequenceEqual(run.DrawOrder.Take(8)) &&
              tag.OpeningDraw.Hand[5].Center == "m_steel" && tag.OpeningDraw.Remaining.First().Id == 5,
              "Skipping Big should use the current pile after the previous pack");
        run.State = 7;
        run.BlindOn = "Big";
        run.BigState = "Select";
        Check(Analyze(run).Antes[0].BigTagOutcome.OpeningDraw.Hand.SequenceEqual(tag.OpeningDraw.Hand),
              "Leaving the shop changed the tag hand");
        run.State = 15;
        run.BigState = "Skipped";
        run.BlindOn = "Boss";
        run.BossState = "Select";
        run.HandOrder = run.DrawOrder.Take(8).Reverse().ToList();
        run.DrawOrder = run.DrawOrder.Skip(8).ToList();
        var current = Analyze(run).Antes[0];
        Check(current.ShopAnte == 5 && current.ActivePackDraw.Hand.Select(c => c.SortId).SequenceEqual(run.HandOrder)
              && current.ActivePackDraw.Remaining.SequenceEqual(tag.OpeningDraw.Remaining),
              "Active skip reward moved into the post-Boss shop");
        run.State = 7;
        run.SmallState = "Select";
        run.BigState = run.BossState = "Upcoming";
        run.BlindOn = "Small";
        run.CurrentSmallTag = "tag_charm";
        run.DrawOrder.InsertRange(0, run.HandOrder);
        run.HandOrder.Clear();
        current = Analyze(run).Antes[0];
        Check(current.SmallTagOutcome.OpeningDraw.Hand.Select(c => c.SortId).SequenceEqual(run.DrawOrder.Take(8))
              && current.BigTagOutcome.OpeningDraw.Hand.Count == 8, "Charm / future Ethereal tag preview");
    }

    private static void FullRange()
    {
        Check(DecisionAnalyzer.ForecastLastAnte == 50, "Desktop forecast limit");
        var analyzer = new DecisionAnalyzer(db);
        var run = new RunTelemetry { Seed = "TEST", WinAnte = 8 };
        var preview = analyzer.BuildReport(run, 1, null, null, null, 50);
        var range = Enumerable.Range(1, 50);
        Check(preview.Antes.Select(a => a.Ante).SequenceEqual(range) &&
              preview.Antes.Single(a => a.IsCurrentAnte).Ante == 1, "Static ante range or current marker");
        Check(preview.Antes.All(a => a.Boss != null && a.Boss.IsShowdown == (a.Ante % 8 == 0)),
              "Long forecasts must preserve the eight-ante showdown cycle");

        run.InRun = true;
        run.Ante = run.BlindAnte = 49;
        run.State = 7;
        run.SmallState = "Defeated";
        run.BigState = "Skipped";
        run.BlindOn = "Boss";
        run.BossState = "Select";
        run.FirstShopBuffoon = true;
        run.QueuedTags.Add("tag_rare");
        var live = analyzer.BuildReport(run, 1, null, null, null, 50);
        var timeline = live.EarlierAntes.Concat(live.Antes);
        Check(timeline.Select(a => a.Ante).SequenceEqual(range) && live.EarlierAntes.Count == 48 &&
              timeline.Single(a => a.IsCurrentAnte).Ante == 49, "Live ante sequence or current marker");
        var boss = live.Antes.First();
        var next = live.Antes.Last();
        Check(boss.ShopAnte == 50 && next.HasIncomingShop && next.ShopAnte == 50 &&
              next.ShopQueue.First().ForcedTag == "tag_rare" && next.Packs.Count == 6 &&
              boss.ShopQueue.Select(Card).SequenceEqual(next.ShopQueue.Select(Card)),
              "Skipping Big at ante 49 lost the ante 50 shop");
    }

    private static void ModPatch()
    {
        string patchText = ModPatchInstaller.LoadEmbeddedPatchText();
        Check(!string.IsNullOrEmpty(patchText) && patchText.Contains("[manifest]"), "Embedded lovely.toml missing");
        string ver = ModPatchInstaller.ParseVersion(patchText);
        Check(!string.IsNullOrEmpty(ver), "Embedded lovely.toml version missing");

        string appDir = Path.Combine(root, "patch-appdata");
        string gameDir = Path.Combine(root, "patch-game");
        string fakeExe = Path.Combine(gameDir, "Balatro.exe");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(gameDir);
        File.WriteAllText(fakeExe, "exe");

        var st = ModPatchInstaller.Inspect(appDir, fakeExe);
        Check(st.State == PatchInstallState.Missing && st.GameDirFound && !st.LovelyDllDetected,
              "Expected missing patch and missing Lovely DLL");

        string err;
        Check(ModPatchInstaller.Install(appDir, out err) && err == null, "Patch install failed: " + err);
        string target = ModPatchInstaller.GetTargetPath(appDir);
        Check(File.Exists(target), "Installed lovely.toml not created");
        byte[] raw = File.ReadAllBytes(target);
        Check(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
              "Installed lovely.toml must not contain UTF-8 BOM");

        st = ModPatchInstaller.Inspect(appDir, fakeExe);
        Check(st.State == PatchInstallState.UpToDate && st.InstalledVersion == ver,
              "Expected up-to-date patch after install");

        File.WriteAllText(target, "[manifest]\nversion = \"0.1.0\"\n", new UTF8Encoding(false));
        st = ModPatchInstaller.Inspect(appDir, fakeExe);
        Check(st.State == PatchInstallState.Outdated && st.InstalledVersion == "0.1.0",
              "Expected outdated patch when content differs");

        Check(ModPatchInstaller.Install(appDir, out err) && err == null, "Patch update failed: " + err);
        Check(ModPatchInstaller.HasEmbeddedLovely(), "Embedded lovely-win.zip missing");

        Check(ModPatchInstaller.InstallLovely(gameDir, out err) && err == null, "Lovely install failed: " + err);
        string winmmPath = Path.Combine(gameDir, ModPatchInstaller.LovelyDllName);
        Check(File.Exists(winmmPath) && !File.Exists(winmmPath + ".tmp"), "winmm.dll missing or tmp left behind");
        byte[] dllHeader = File.ReadAllBytes(winmmPath);
        Check(dllHeader.Length > 1000000 && dllHeader[0] == 0x4D && dllHeader[1] == 0x5A,
              "Extracted winmm.dll is not a valid PE binary");

        st = ModPatchInstaller.Inspect(appDir, fakeExe);
        Check(st.State == PatchInstallState.UpToDate && st.LovelyDllDetected && st.HasEmbeddedLovely,
              "Expected winmm.dll detection and up-to-date patch");

        // Legacy version.dll must be respected without creating a conflicting winmm.dll
        File.Delete(winmmPath);
        File.WriteAllText(Path.Combine(gameDir, "version.dll"), "dll");
        st = ModPatchInstaller.Inspect(appDir, fakeExe);
        Check(st.LovelyDllDetected, "Expected legacy version.dll detection");
        Check(ModPatchInstaller.InstallLovely(gameDir, out err) && !File.Exists(winmmPath),
              "InstallLovely must not write winmm.dll when legacy version.dll already exists");

        var libs = ModPatchInstaller.ParseSteamLibraryPaths(
            "\"libraryfolders\"\n{\n\"0\"\n{\n\"path\" \"C:\\\\Program Files (x86)\\\\Steam\"\n}\n\"1\"\n{\n\"path\" \"F:\\\\steam\"\n}\n}");
        Check(libs.Count == 2 && libs[0] == @"C:\Program Files (x86)\Steam" && libs[1] == @"F:\steam",
              "Steam libraryfolders.vdf parsing failed");

        st = ModPatchInstaller.Inspect(appDir, Path.Combine(root, "nonexistent", "Balatro.exe"));
        Check(!st.GameDirFound && !st.LovelyDllDetected, "Missing game exe should set GameDirFound=false");

        using (var iconStream = typeof(GameDatabase).Assembly.GetManifestResourceStream("app.ico"))
        {
            Check(iconStream != null, "Embedded app.ico missing");
            byte[] hdr = new byte[4];
            Check(iconStream.Read(hdr, 0, 4) == 4 && hdr[0] == 0 && hdr[1] == 0 && hdr[2] == 1 && hdr[3] == 0,
                  "Embedded app.ico header invalid");
        }
    }

    private static void WindowDock()
    {
        var mon = new PixelRect(0, 0, 2560, 1440);
        var work = new PixelRect(0, 0, 2560, 1400);
        var virt = mon;

        // 1. Windowed right docking matches game top & height exactly
        var game = new PixelRect(200, 120, 1480, 840); // 1280x720
        var rRight = WindowDockMath.ComputeLayout(DockMode.Right, game, mon, work, virt, 640, 380, 240, false, true);
        Check(rRight.ShouldDock && !rRight.IsFullscreenOverlay &&
              rRight.TargetVisibleRect.Left == 1480 && rRight.TargetVisibleRect.Top == 120 &&
              rRight.TargetVisibleRect.Width == 640 && rRight.TargetVisibleRect.Height == 720,
              "Windowed right docking bounds mismatch");

        // 2. Windowed left docking matches game top & height exactly
        var gameMid = new PixelRect(700, 150, 1980, 950); // 1280x800
        var rLeft = WindowDockMath.ComputeLayout(DockMode.Left, gameMid, mon, work, virt, 600, 380, 240, false, true);
        Check(rLeft.ShouldDock && !rLeft.IsFullscreenOverlay &&
              rLeft.TargetVisibleRect.Right == 700 && rLeft.TargetVisibleRect.Top == 150 &&
              rLeft.TargetVisibleRect.Width == 600 && rLeft.TargetVisibleRect.Height == 800,
              "Windowed left docking bounds mismatch");

        // 3. Game window vertical resize scales assistant height to exact match
        var gameResized = new PixelRect(200, 80, 1200, 1180); // height 1100
        var rTall = WindowDockMath.ComputeLayout(DockMode.Right, gameResized, mon, work, virt, 640, 380, 240, false, true);
        Check(rTall.TargetVisibleRect.Top == 80 && rTall.TargetVisibleRect.Height == 1100,
              "Resized game window did not scale assistant to equal height");

        // 4. Multi-monitor right docking extends onto second monitor smoothly
        var dualVirt = new PixelRect(0, 0, 4480, 1440);
        var gameNearEdge = new PixelRect(1400, 100, 2500, 900);
        var rDual = WindowDockMath.ComputeLayout(DockMode.Right, gameNearEdge, mon, work, dualVirt, 640, 380, 240, false, true);
        Check(rDual.TargetVisibleRect.Left == 2500 && rDual.TargetVisibleRect.Right == 3140,
              "Multi-monitor docking clamped prematurely");

        // 5. Single-monitor edge clamping keeps window on screen
        var rClamp = WindowDockMath.ComputeLayout(DockMode.Right, gameNearEdge, mon, work, mon, 640, 380, 240, false, true);
        Check(rClamp.TargetVisibleRect.Right == 2560 && rClamp.TargetVisibleRect.Width == 640,
              "Single-monitor edge clamping failed");

        // 6. Borderless/exclusive fullscreen switches to overlay mode along inner right/left edge
        var fsRight = WindowDockMath.ComputeLayout(DockMode.Right, mon, mon, work, mon, 640, 380, 240, false, false);
        Check(fsRight.ShouldDock && fsRight.IsFullscreenOverlay &&
              fsRight.TargetVisibleRect.Right == 2560 && fsRight.TargetVisibleRect.Top == 0 &&
              fsRight.TargetVisibleRect.Height == 1440 && fsRight.TargetVisibleRect.Width == 640,
              "Fullscreen right overlay bounds mismatch");

        var fsLeft = WindowDockMath.ComputeLayout(DockMode.Left, mon, mon, work, mon, 640, 380, 240, false, false);
        Check(fsLeft.ShouldDock && fsLeft.IsFullscreenOverlay &&
              fsLeft.TargetVisibleRect.Left == 0 && fsLeft.TargetVisibleRect.Top == 0 &&
              fsLeft.TargetVisibleRect.Height == 1440 && fsLeft.TargetVisibleRect.Width == 640,
              "Fullscreen left overlay bounds mismatch");

        // 6b. Captionless fullscreen at non-native / DPI-scaled size must still detect overlay mode and dock to monitor
        var scaledMon = new PixelRect(0, 0, 3584, 2016);
        var scaledWork = new PixelRect(0, 0, 3584, 1950);
        var scaledGame = new PixelRect(0, 0, 2560, 1440);
        var fsScaled = WindowDockMath.ComputeLayout(DockMode.Right, scaledGame, scaledMon, scaledWork, scaledMon, 1120, 665, 420, false, false);
        Check(fsScaled.ShouldDock && fsScaled.IsFullscreenOverlay &&
              fsScaled.TargetVisibleRect.Right == 3584 && fsScaled.TargetVisibleRect.Height == 2016,
              "Captionless fullscreen with DPI mismatch failed to enter overlay mode");

        // 6c. SanitizeVisibleRect rejects mismatched DWM coordinate space and falls back to raw rect
        var rawMismatch = new PixelRect(0, 0, 3584, 2016);
        var extMismatch = new PixelRect(0, 0, 2560, 1440);
        Check(WindowDockMath.SanitizeVisibleRect(rawMismatch, extMismatch).EqualsRect(rawMismatch),
              "SanitizeVisibleRect did not reject mixed-DPI DWM rect");
        var normalRaw = new PixelRect(100, 100, 740, 820);
        var normalExt = new PixelRect(107, 100, 733, 813);
        Check(WindowDockMath.SanitizeVisibleRect(normalRaw, normalExt).EqualsRect(normalExt),
              "SanitizeVisibleRect rejected normal DWM shadow inset");

        // 7. Maximized window also activates overlay mode
        var maxMode = WindowDockMath.ComputeLayout(DockMode.Right, work, mon, work, mon, 640, 380, 240, true, true);
        Check(maxMode.ShouldDock && maxMode.IsFullscreenOverlay, "Maximized window should use overlay mode");

        // 8. Free mode disables docking
        var freeRes = WindowDockMath.ComputeLayout(DockMode.Free, game, mon, work, mon, 640, 380, 240, false, true);
        Check(!freeRes.ShouldDock && !freeRes.IsFullscreenOverlay, "Free mode should not dock");

        // 9. Q hotkey guards & NVIDIA OpenGL +1px DWM composition nudge
        Check(WindowDockMath.NeedsDwmCompositionNudge(mon, mon, false),
              "Exact monitor-sized borderless OpenGL window must request +1px DWM nudge");
        Check(!WindowDockMath.NeedsDwmCompositionNudge(new PixelRect(0, 0, 2560, 1441), mon, false),
              "Already-nudged window must not re-nudge");
        Check(!WindowDockMath.NeedsDwmCompositionNudge(game, mon, true),
              "Captioned windowed game must not be nudged");

        IntPtr hGame = new IntPtr(100), hSelf = new IntPtr(200), hOther = new IntPtr(300);
        Check(WindowDockMath.ShouldToggleOverlayOnKey(DockMode.Right, WindowDockMath.VkQ, false, false, hGame, hGame, hSelf, false),
              "Q should toggle when Balatro is foreground in docked mode");
        Check(WindowDockMath.ShouldToggleOverlayOnKey(DockMode.Left, WindowDockMath.VkQ, false, false, hSelf, hGame, hSelf, false),
              "Q should toggle when assistant is foreground without search focus");
        Check(!WindowDockMath.ShouldToggleOverlayOnKey(DockMode.Right, WindowDockMath.VkQ, false, false, hSelf, hGame, hSelf, true),
              "Q must not toggle while typing in search box");
        Check(!WindowDockMath.ShouldToggleOverlayOnKey(DockMode.Right, WindowDockMath.VkQ, false, false, hOther, hGame, hSelf, false),
              "Q must not toggle when another app is foreground");
        Check(!WindowDockMath.ShouldToggleOverlayOnKey(DockMode.Free, WindowDockMath.VkQ, false, false, hGame, hGame, hSelf, false),
              "Q must not toggle in Free mode");
        Check(!WindowDockMath.ShouldToggleOverlayOnKey(DockMode.Right, WindowDockMath.VkQ, true, false, hGame, hGame, hSelf, false),
              "Q key repeat must be ignored");
        Check(!WindowDockMath.ShouldToggleOverlayOnKey(DockMode.Right, WindowDockMath.VkQ, false, true, hGame, hGame, hSelf, false),
              "Q with Ctrl/Alt/Win modifiers must be ignored");
    }

    public static int Main()
    {
        root = Path.Combine(Path.GetTempPath(), "balatro-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            using (var reader = new StreamReader(typeof(GameDatabase).Assembly.GetManifestResourceStream("gamedata.json")))
                db = GameDatabase.LoadFromJson(reader.ReadToEnd());
            Sources();
            Shops();
            Draws();
            LiveOrder();
            PackDraws();
            SkipPack();
            FullRange();
            ModPatch();
            WindowDock();
            Console.WriteLine("Desktop tests passed ({0} checks)", checks);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
