#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hakaton.Computer;
using Hakaton.Expeditions;
using Hakaton.Trading.Unity;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// The whole loop in the real scene: shop → departure → a thrown card → defeat → back in the shop.
    /// The save goes to a temporary folder of the test (GameSaveFolder): the player's own files are never touched.
    /// </summary>
    public sealed class GameLoopSmokeTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";

        [UnitySetUp]
        public IEnumerator LoadTheGameWithAFreshSave()
        {
            // The save lives in a temporary folder of this test: the player's own files are never read or touched.
            GameSaveFolder.UseTemporaryForTests(nameof(GameLoopSmokeTests));
            // The game itself, without the main menu lying over it.
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            // Unload the game first so nothing writes a save after the files are restored.
            SceneManager.SetActiveScene(SceneManager.CreateScene("Smoke test teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        [UnityTest]
        public IEnumerator CollectionAndMoneyCheatsUseTheSharedEconomyAndPersist()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var menu = Object.FindAnyObjectByType<CheatMenu>();
            Assert.That(menu, Is.Not.Null);
            Assert.That(menu.game, Is.SameAs(game));
            Assert.That(menu.UnlockCollection(), Is.False, "The cave is still an outing.");
            int initialCoins = game.wallet.Wallet.Balance;
            Assert.That(menu.AddThousandCoins(), Is.True, "Money can be granted during the cave too.");
            game.SkipTutorial();
            var model = game.workshop.Model;
            var selected = model.Selected().Select(c => c.Id).ToArray();
            long revenue = game.trade.Session.GrossRevenue;
            Assert.That(menu.UnlockCollection(), Is.True);
            // The goblin's dummy is in the catalogue (saves must load it) but is never unlocked.
            Assert.That(model.Owned.Select(c => c.Spec.Id).Distinct(), Is.EquivalentTo(model.Catalog.Where(c => !c.Dummy).Select(c => c.Id)));
            Assert.That(model.HandSize, Is.EqualTo(model.Rules.MaxHand));
            Assert.That(model.DeckAtMaximum, Is.True);
            Assert.That(game.trade.Session.ShiftAtMaximum, Is.True, "The cheat also maxes the shift length.");
            Assert.That(game.trade.Session.BulkBuyerAtMaximum, Is.True, "The cheat also maxes the bulk buyer's chance.");
            Assert.That(game.player.stamina.Upgrade.Maxed, Is.True, "And «Выносливость».");
            Assert.That(game.player.stamina.Value, Is.EqualTo(game.player.stamina.Upgrade.Capacity), "Bought stamina comes full.");
            Assert.That(model.Owned.Count, Is.LessThanOrEqualTo(model.CollectionLimit));
            Assert.That(model.Selected().Select(c => c.Id), Is.EqualTo(selected));
            int count = model.Owned.Count;
            Assert.That(menu.UnlockCollection(), Is.True);
            Assert.That(model.Owned.Count, Is.EqualTo(count));
            Assert.That(menu.AddThousandCoins(), Is.True);
            Assert.That(game.wallet.Wallet.Balance, Is.EqualTo(initialCoins + 2000));
            Assert.That(model.Coins, Is.EqualTo(initialCoins + 2000));
            Assert.That(game.trade.Session.GrossRevenue, Is.EqualTo(revenue), "Cheat money is not sales revenue.");

            Assert.That(GameSaveStore.Load(game.SavePath, game.ValidateSave, out var save, out var warning), Is.True, warning);
            Assert.That(save.coins, Is.EqualTo(initialCoins + 2000));
            Assert.That(game.Restore(save), Is.True);
            Assert.That((model.Owned.Count, model.HandSize, model.DeckAtMaximum), Is.EqualTo((count, model.Rules.MaxHand, true)));
            Assert.That(game.trade.Session.ShiftLevel, Is.EqualTo(game.trade.Session.ShiftSteps), "The bought shift survives the save.");
            Assert.That(game.trade.Session.BulkBuyerLevel, Is.EqualTo(game.trade.Session.BulkBuyerSteps), "So does the bulk buyer's chance.");
            Assert.That(save.StaminaLevel, Is.EqualTo(game.player.stamina.Upgrade.Steps), "And the bought stamina.");
            Assert.That(game.player.stamina.Capacity, Is.EqualTo(game.player.stamina.Upgrade.Capacity));

            menu.SetOpen(true);
            Assert.That(game.player.control.HasModalOwner, Is.True);
            yield return null; // Exercise the expanded, scrollable menu in the real Game View.
            menu.SetOpen(false);
            Assert.That(game.player.control.HasModalOwner, Is.False);

            game.wallet.Wallet.TryRestoreBalance(int.MaxValue - 500);
            Assert.That(menu.AddThousandCoins(), Is.False);
            Assert.That(game.wallet.Wallet.Balance, Is.EqualTo(int.MaxValue - 500), "Overflow leaves the balance intact.");
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator ActiveGoalCheatUnlocksOutingChoiceAndPersistsWithoutAwardingCoins()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var menu = Object.FindAnyObjectByType<CheatMenu>();
            Assert.That(menu, Is.Not.Null);
            Assert.That(game.CanCompleteActiveGoal, Is.False, "The cave tutorial has its own skip action.");
            Assert.That(menu.CompleteActiveGoal(), Is.False);
            game.SkipTutorial();
            Assert.That(game.CanCompleteActiveGoal, Is.True);
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.GoblinCard), "After the tutorial the chain starts with the goblin.");
            Assert.That(game.PlaceChoiceUnlocked, Is.False);
            int coins = game.wallet.Wallet.Balance;
            int sales = game.trade.Session.SalesCount;
            var stock = game.trade.Session.Inventory.Select(item => item.Id).ToArray();
            var beforeGoal = game.Capture();

            menu.SetOpen(true);
            yield return null;
            Assert.That(game.goalsBlock.activeSelf, Is.True, "The first goal is listed.");
            Assert.That(game.objectiveLabel.text, Is.EqualTo(GoalChain.GoblinCardLine));
            Assert.That(game.sideGoalLabel.text, Does.StartWith(GoalChain.SideHeading).And.Contain(GoalChain.TrophyCardLine),
                "The side goals' own list, from goal 1 on.");
            Assert.That(menu.CompleteActiveGoal(), Is.True);
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.BringLoot));
            Assert.That(game.CurrentSideGoals, Does.Contain(SideGoal.TrophyCard), "The side goals do not follow the main one.");
            Assert.That(menu.CompleteActiveGoal(), Is.True);
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.FirstRevenue));
            Assert.That(game.objectiveLabel.text, Is.EqualTo("Выручка: " + game.trade.Session.GrossRevenue + "/" + game.revenueGoal));
            Assert.That(game.GoalReached, Is.False);
            Assert.That(menu.CompleteActiveGoal(), Is.True);
            Assert.That(game.GoalReached, Is.True);
            Assert.That(game.PlaceChoiceUnlocked, Is.True);
            Assert.That(game.EndlessWorldUnlocked, Is.False, "The endless world waits for the god.");
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.MeetGod), "The next goal follows the revenue goal.");
            Assert.That(game.goalsBlock.activeSelf, Is.True);
            Assert.That(game.objectiveLabel.text, Is.EqualTo(GoalChain.MeetGodLine));
            Assert.That(game.wallet.Wallet.Balance, Is.EqualTo(coins));
            Assert.That(game.trade.Session.SalesCount, Is.EqualTo(sales));
            Assert.That(game.trade.Session.Inventory.Select(item => item.Id), Is.EqualTo(stock));
            yield return null; // The normal game loop celebrates and saves the reached goal.
            Assert.That(game.Capture().goalCelebrated, Is.True);
            Assert.That(GameSaveStore.Load(game.SavePath, game.ValidateSave, out var save, out var warning), Is.True, warning);
            Assert.That(save.shop.grossRevenue, Is.EqualTo(game.revenueGoal));
            Assert.That(save.goalCelebrated, Is.True);
            Assert.That((save.goals.goblinCardBought, save.goals.lootBroughtHome), Is.EqualTo((true, true)));
            Assert.That(game.Restore(save), Is.True);
            Assert.That(game.PlaceChoiceUnlocked, Is.True);
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.MeetGod));
            // A save from before the goals were done lists the first goal again.
            Assert.That(game.Restore(beforeGoal), Is.True);
            Assert.That(game.GoalReached, Is.False);
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.GoblinCard));
            Assert.That(game.goalsBlock.activeSelf, Is.True);
            menu.SetOpen(false);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator GoalsShowOnAnOutingButNotInTheCaveNorAtTheCounter()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            yield return null;
            Assert.That(game.InCave, Is.True, "A new game opens in the cave.");
            Assert.That(game.progressCanvas.enabled, Is.False, "No goals in the cave prologue.");
            game.SkipTutorial();
            yield return null;
            Assert.That(game.progressCanvas.enabled, Is.True, "In the shop between shifts the goals are on screen.");
            Assert.That(game.goalsBlock.activeSelf, Is.True);
            var home = game.objectiveLabel.rectTransform.anchoredPosition;
            var world = game.expedition;
            world.viewCamera.enabled = false;
            Assert.That(game.TryDepart(), Is.True);
            yield return WaitFor(() => world.Running, 3);
            yield return null;
            Assert.That(game.progressCanvas.enabled, Is.True, "On an outing the goals are on screen.");
            Assert.That(game.goalsBlock.activeSelf, Is.True);
            Assert.That(game.objectiveLabel.text, Is.EqualTo(GoalChain.GoblinCardLine));
            Assert.That(game.objectiveLabel.rectTransform.anchoredPosition, Is.EqualTo(home + game.outingGoalsShift),
                "On an outing the list sits lower, clear of the hearts and badges.");
            Assert.That(game.resultLabel.text, Is.Empty, "The shop's notices stay in the shop.");
            // The bag: no line while it is empty; a find adds «В сумке: 1 шт · ≈ price» (its base price).
            Assert.That(game.bagLabel.text, Is.Empty);
            var find = world.lootCatalog.items.First(item => item && item.price > 0);
            world.Collect(find);
            yield return null;
            Assert.That(game.bagLabel.text, Is.EqualTo("В сумке: 1 шт · ≈ " + find.price));
            world.Collect(find);
            yield return null;
            Assert.That(game.bagLabel.text, Is.EqualTo("В сумке: 2 шт · ≈ " + find.price * 2));
            Assert.That(game.bagLabel.rectTransform.anchoredPosition.y, Is.LessThan(game.objectiveLabel.rectTransform.anchoredPosition.y),
                "Under the goals.");
            // The goals list keeps clear of the hearts, the wallet and the effect badges (all top left).
            var hud = world.hud;
            float goalsTop = TopOnScreen(game.goalsTitle);
            foreach (var rect in new[] { hud.hearts, hud.statusRow, hud.wallet.rectTransform })
                Assert.That(goalsTop, Is.LessThan(BottomOnScreen(rect)), rect.name + " is above the goals.");
        }

        static float TopOnScreen(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return Mathf.Max(corners[1].y, corners[2].y);
        }

        static float BottomOnScreen(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return Mathf.Min(corners[0].y, corners[3].y);
        }

        [UnityTest]
        public IEnumerator CheatCardsOverflowTheHandAndRemainVisibleSelectableAndThrowable()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var menu = Object.FindAnyObjectByType<CheatMenu>();
            game.SkipTutorial();
            var world = game.expedition;
            // This checks hand bindings and gameplay, without rendering the full expedition world.
            world.viewCamera.enabled = false;
            Assert.That(game.TryDepart(), Is.True);
            yield return WaitFor(() => world.Running, 3);
            var model = world.workshop.Model;
            var trip = model.Current;
            var original = trip.Deck.Hand.Select(card => card.Id).ToArray();
            int stock = trip.Deck.StockCount;
            int capacity = trip.Deck.Capacity;
            int owned = model.Owned.Count;
            var definition = world.workshop.config.cards.First(card => card && card.id == "fire");

            menu.SetOpen(true);
            for (int i = 0; i < 100; i++)
                Assert.That(menu.GrantCard(definition, 1), Is.Not.Null, "No slot limit for cheat cards.");
            Assert.That(trip.Deck.Hand.Count, Is.EqualTo(original.Length + 100));
            Assert.That(trip.Deck.Hand.Select(card => card.Id).Distinct().Count(), Is.EqualTo(trip.Deck.Hand.Count));
            Assert.That(original, Is.SubsetOf(trip.Deck.Hand.Select(card => card.Id)));
            Assert.That(trip.Deck.StockCount, Is.EqualTo(stock));
            Assert.That(trip.Deck.Capacity, Is.EqualTo(capacity), "Normal draw capacity stays unchanged.");
            Assert.That(model.Owned.Count, Is.EqualTo(owned), "Cheat copies stay temporary.");

            foreach (int index in new[] { trip.Deck.Hand.Count - 1, 0, world.hand.slots.Length, trip.Deck.Hand.Count / 2 })
            {
                world.thrower.Select(index);
                var selected = trip.Deck.Hand[index];
                yield return null;
                yield return null; // Let the hand's LateUpdate follow the selection.
                Assert.That(world.thrower.Selected, Is.SameAs(selected));
                Assert.That(world.hand.slots.Count(view => view.Visible), Is.EqualTo(world.hand.slots.Length));
                Assert.That(world.hand.Take(selected.Id, out _, out var view), Is.True,
                    "Every selected copy must have a physical hand view, including overflow cards.");
                Assert.That(view.Front, Is.SameAs(world.Artwork(selected)));
                world.hand.Deal(); // Restore the view consumed by the pose check.
            }

            menu.SetOpen(false);
            var thrown = world.thrower.Selected;
            world.thrower.Preparation.Begin();
            Assert.That(world.thrower.Release(), Is.Not.Null);
            Assert.That(trip.Deck.Hand.Any(card => card.Id == thrown.Id), Is.False);
            Assert.That(trip.Deck.Hand.Count, Is.EqualTo(original.Length + 99));
            yield return null;
            world.thrower.Discard();
            yield return null;
            Assert.That(trip.Deck.Hand.Count, Is.LessThanOrEqualTo(capacity), "Discard returns to normal dealing.");
            Assert.That(world.hand.slots.Count(view => view.Visible), Is.EqualTo(trip.Deck.Hand.Count));
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DepartThrowACardAndComeBackHomeAfterDefeat()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            Assert.That(game.Ready, Is.True, "The authored scene wires every system the loop needs.");
            Assert.That(game.cave && game.cave.Active, Is.True, "A fresh game opens in the cave prologue.");
            Assert.That(game.Phase, Is.EqualTo(GamePhase.Expedition));
            game.SkipTutorial();
            Assert.That(game.Phase, Is.EqualTo(GamePhase.Shop));
            Assert.That(game.tutorial.Active, Is.False);

            Assert.That(game.TryDepart(), Is.True, "A fresh game can leave on an outing.");
            var world = Object.FindAnyObjectByType<ExpeditionWorld>();
            yield return WaitFor(() => world.Running, 3);
            Assert.That(game.Phase, Is.EqualTo(GamePhase.Expedition));

            var thrower = world.thrower;
            thrower.Select(0);
            Assert.That(thrower.Selected, Is.Not.Null, "The hand is dealt on departure.");
            thrower.Preparation.Begin();
            thrower.Preparation.Tick(world.settings.chargeSeconds * .6f, world.settings.chargeSeconds);
            Assert.That(thrower.Release(), Is.Not.Null, "Releasing a prepared throw launches a card.");
            yield return new WaitForSeconds(1);

            world.vitals.Hurt(world.vitals.HalfHearts, Vector3.zero, null);
            yield return WaitFor(() => game.Phase == GamePhase.Shop && !world.Returning, 10);
            Assert.That(game.Phase, Is.EqualTo(GamePhase.Shop), "Defeat brings the player back to the shop.");
            Assert.That(world.workshop.Model.IsAway, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator PcMusicStartsAfterTheBootAndFadesOutWhenSwitchedOff()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            game.SkipTutorial();
            var pc = Object.FindAnyObjectByType<PcComputer>();
            Assert.That(pc, Is.Not.Null);
            var music = pc.music;
            Assert.That(music && music.clip, Is.True, "The PC prefab wires its music source and clip.");
            Assert.That((music.loop, music.playOnAwake, music.spatialBlend), Is.EqualTo((true, false, 0f)));
            Assert.That(pc.musicVolume, Is.InRange(.01f, .3f), "The PC music is meant to be very quiet.");

            Assert.That(pc.Open(), Is.True);
            bool playedDuringBoot = false;
            float end = Time.realtimeSinceStartup + 8;
            while (!pc.Running && Time.realtimeSinceStartup < end)
            {
                playedDuringBoot |= music.isPlaying && music.volume > 0;
                yield return null;
            }
            Assert.That(pc.Running, Is.True, "The PC boots up.");
            Assert.That(playedDuringBoot, Is.False, "No music while the PC is still booting.");
            yield return null;
            Assert.That(music.isPlaying, Is.True, "The music starts once the desktop is up.");
            Assert.That(music.volume, Is.LessThan(pc.musicVolume), "…and fades in rather than jumping to full volume.");
            yield return new WaitForSecondsRealtime(pc.musicFadeInSeconds + .3f);
            Assert.That(music.volume, Is.EqualTo(pc.musicVolume).Within(.001f));

            pc.Close();
            yield return WaitFor(() => !pc.IsOpen, 5);
            Assert.That(pc.IsOpen, Is.False);
            Assert.That((music.isPlaying, music.volume), Is.EqualTo((false, 0f)), "Switching off fades the music out and pauses it.");
            float pausedAt = music.time;
            Assert.That(pausedAt, Is.GreaterThan(0));

            Assert.That(pc.Open(), Is.True, "A short wake this time.");
            yield return WaitFor(() => pc.Running, 5);
            yield return null;
            Assert.That(music.isPlaying, Is.True);
            Assert.That(music.time, Is.GreaterThanOrEqualTo(pausedAt), "After a short wake the music carries on where it stopped.");
            pc.CloseImmediately();
            Assert.That(music.isPlaying, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator EveryShiftEndsWithTheShopkeeperBehindTheCounter()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            game.SkipTutorial();
            Assert.That(game.Phase, Is.EqualTo(GamePhase.Shop));
            var trade = Object.FindAnyObjectByType<TradingPrototype>();
            Assert.That(trade, Is.Not.Null);
            var world = trade.World;
            var session = trade.Session;
            Assert.That(world.returnToCounterOnClose, Is.True, "Shifts end behind the counter unless the scene says otherwise.");
            Assert.That(world.ShopView, Is.Not.Null, "The game scene trades from camera A.");
            session.StockEmptySlotsRandomly();
            Assert.That(session.DisplayCount, Is.GreaterThan(0));
            Assert.That(session.RemainingSeconds, Is.GreaterThan(0));
            // The customer side, left of the counter: the shift is started somewhere else.
            Vector3 elsewhere = world.CounterPosition + new Vector3(-1.1f, 0, 1.5f);
            yield return null;
            var shelfColliders = world.SoldItemsRoot.GetComponentsInChildren<Collider>();
            Assert.That(shelfColliders.Length, Is.GreaterThan(0), "Goods on the display can be aimed at.");
            foreach (var collider in shelfColliders)
                Assert.That(collider.isTrigger, Is.True, "Goods turn to the camera; only a trigger may turn with them: " + collider.name);

            // Closed by hand: E, the clock's cross and the tutorial all close through the same path.
            world.Movement.Teleport(elsewhere, Quaternion.Euler(0, 180, 0));
            yield return null;
            Assert.That(session.Open(), Is.True);
            yield return WaitForCounterView(trade);
            AssertBehindCounter(world, "Opening the shop puts the shopkeeper behind the counter.");
            world.Movement.TeleportKeepingVelocity(elsewhere);
            trade.CloseShopNow();
            yield return WaitForCounterView(trade);
            Assert.That(session.IsOpen, Is.False);
            Assert.That(world.ShopView.modal.Active, Is.False, "The player's own view is back after the blink.");
            AssertBehindCounter(world, "Closing the shop leaves the shopkeeper behind the counter.");

            // The clock runs out: the shift ends with the visitor at the counter.
            world.Movement.Teleport(elsewhere, Quaternion.Euler(0, 180, 0));
            yield return null;
            Assert.That(session.Open(), Is.True);
            yield return WaitForCounterView(trade);
            world.Movement.TeleportKeepingVelocity(elsewhere);
            Assert.That(session.CurrentCustomer, Is.Not.Null);
            session.Tick(session.RemainingSeconds + 1);
            Assert.That(session.Refuse(session.CurrentCustomer.Id), Is.True);
            Assert.That(session.IsOpen, Is.False, "With no time left the shift ends with this visitor.");
            yield return WaitForCounterView(trade);
            Assert.That(world.ShopView.modal.Active, Is.False);
            AssertBehindCounter(world, "However the shift ends, the shopkeeper is behind the counter.");
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator ShopMusicIsQuietAndPlaysOnlyAfterTheTutorial()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var shop = Object.FindAnyObjectByType<ShopMusic>();
            Assert.That(shop && shop.game == game && shop.music && shop.music.clip, Is.True, "The game scene wires the shop music.");
            var music = shop.music;
            Assert.That((music.loop, music.playOnAwake, music.spatialBlend), Is.EqualTo((true, false, 0f)));
            Assert.That(music.outputAudioMixerGroup && music.outputAudioMixerGroup.name == "Music", Is.True, "Routed to the Music group.");
            Assert.That(shop.volume, Is.InRange(.01f, .15f), "The shop music is meant to be very quiet.");

            Assert.That(game.InCave || game.tutorial.Active, Is.True, "A new game starts with the tutorial.");
            float end = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < end)
            {
                Assert.That(music.isPlaying && music.volume > 0, Is.False, "No music during the tutorial.");
                yield return null;
            }

            game.SkipTutorial();
            yield return WaitFor(() => shop.ShouldPlay, 5);
            Assert.That(shop.ShouldPlay, Is.True, "After the tutorial the shop music belongs in the shop.");
            yield return null;
            Assert.That(music.isPlaying, Is.True);
            Assert.That(music.volume, Is.LessThan(shop.volume), "It fades in rather than starting at full volume.");
            yield return new WaitForSecondsRealtime(shop.fadeInSeconds + .3f);
            Assert.That(music.volume, Is.EqualTo(shop.volume).Within(.001f));

            var pc = Object.FindAnyObjectByType<PcComputer>();
            Assert.That(pc.Open(), Is.True);
            yield return WaitFor(() => !music.isPlaying, shop.fadeOutSeconds + 2);
            Assert.That((music.isPlaying, music.volume), Is.EqualTo((false, 0f)), "The shop music steps aside for the PC's own.");
            pc.CloseImmediately();
            yield return WaitFor(() => music.isPlaying, 2);
            Assert.That(music.isPlaying, Is.True, "…and comes back when the PC is off.");
        }

        static IEnumerator WaitForCounterView(TradingPrototype trade)
        {
            yield return null; // the shop notices the change in its next update
            yield return WaitFor(() => !trade.ViewTransitioning, 3);
        }

        static void AssertBehindCounter(TradingSceneBindings world, string message)
        {
            Vector3 offset = world.Movement.transform.position - world.CounterPosition;
            offset.y = 0;
            Assert.That(offset.magnitude, Is.LessThan(.05f), message);
            float yaw = Mathf.DeltaAngle(world.Movement.transform.eulerAngles.y, world.CounterRotation.eulerAngles.y);
            Assert.That(Mathf.Abs(yaw), Is.LessThan(1f), message);
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
        }
    }
}
#endif
