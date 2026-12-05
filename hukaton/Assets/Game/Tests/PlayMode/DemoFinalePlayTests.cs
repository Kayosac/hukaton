#if UNITY_EDITOR
using System.Collections;
using Hakaton.Trading;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// The end of the demo: the stranger comes first as the last visitor of the shift that closes with 808 revenue (the
    /// goblin has his word, хаPAY opens), then once more once the previous owner's apron has come home from the anthill —
    /// however that shift closes; the goblin has his word, a knock on the door, and «Конец демо» comes up once and stays
    /// until a key; the game goes on.
    /// </summary>
    public sealed class DemoFinalePlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        public enum Closing { Player, TimeUp, BulkBuyer }

        [UnitySetUp]
        public IEnumerator LoadTheGameWithAFreshSave()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(DemoFinalePlayTests));
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Finale test teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        static GameLoop Game() => Object.FindAnyObjectByType<GameLoop>();

        static IEnumerator OpenShift(GameLoop game, long revenue, bool bulkBuyerFirst = false)
        {
            var session = game.trade.Session;
            session.CompleteRevenueGoal(revenue);
            Assert.That(session.GrossRevenue, Is.EqualTo(revenue));
            session.StockEmptySlotsRandomly();
            Assert.That(session.DisplayCount, Is.GreaterThan(0));
            session.ForceBulkBuyerNext = bulkBuyerFirst;
            Assert.That(session.Open(), Is.True);
            yield return null;
            yield return WaitFor(() => !game.trade.ViewTransitioning, 3);
        }

        static IEnumerator CloseShift(GameLoop game, Closing how)
        {
            var session = game.trade.Session;
            switch (how)
            {
                case Closing.Player:
                    session.RequestClose(); // E at the counter, the clock's cross
                    break;
                case Closing.TimeUp:
                    yield return WaitFor(() => session.CurrentCustomer != null, 10);
                    session.Tick(session.RemainingSeconds + 1);
                    if (session.CurrentCustomer != null && !session.CurrentCustomer.IsTalker) session.Refuse(session.CurrentCustomer.Id);
                    break;
                case Closing.BulkBuyer:
                    yield return WaitFor(() => session.CurrentCustomer != null, 10);
                    Assert.That(session.CurrentCustomer.IsBulkBuyer, Is.True);
                    Assert.That(session.AcceptBulkOffer(session.CurrentCustomer.Id), Is.True);
                    Assert.That(session.DisplayCount, Is.Zero);
                    break;
            }
        }

        /// <summary>The stranger walks in and says everything; the shift ends after him.</summary>
        static IEnumerator ReadTheStranger(GameLoop game, bool returning = false)
        {
            var session = game.trade.Session;
            yield return WaitFor(() => session.CurrentCustomer != null && session.CurrentCustomer.IsTalker, 20);
            Assert.That(session.CurrentCustomer != null && session.CurrentCustomer.IsTalker, Is.True, "The stranger is the last visitor.");
            Assert.That(session.CurrentCustomer.Lines, Is.EqualTo(returning ? game.strangerReturnLines : game.strangerLines));
            yield return null;
            Assert.That((game.StrangerVisited, game.StrangerReturned), Is.EqualTo((true, returning)));
            float end = Time.realtimeSinceStartup + 30;
            while (session.IsOpen && Time.realtimeSinceStartup < end)
            {
                if (session.CurrentCustomer != null && session.CurrentCustomer.IsTalker) session.ReadOnTalker(session.CurrentCustomer.Id);
                yield return null;
            }
            Assert.That(session.IsOpen, Is.False, "The shift ends after him.");
        }

        /// <summary>The goblin poofs in with his word; every line closes on E.</summary>
        static IEnumerator HearTheGoblin(GameLoop game)
        {
            yield return WaitFor(() => game.LectureActive, 15);
            Assert.That(game.LectureActive, Is.True, "The goblin has his word after the stranger.");
            Assert.That(game.FinaleShown, Is.False, "The title waits for him.");
            float end = Time.realtimeSinceStartup + 30;
            while (game.LectureActive && Time.realtimeSinceStartup < end)
            {
                game.lecture.Continue();
                yield return null;
            }
            Assert.That(game.LectureActive, Is.False);
        }

        /// <summary>E on the door after the knock: it opens a little, then the title (no map).</summary>
        static IEnumerator AnswerTheDoor(GameLoop game)
        {
            game.UseDoor();
            Assert.That(game.AnsweringKnock, Is.True, "The door is the end of the demo.");
            Assert.That(game.outingMap == null || !game.outingMap.IsOpen, Is.True, "No map at the knock.");
            yield return new WaitForSecondsRealtime(.8f);
            Assert.That(game.door.Yaw, Is.LessThan(game.door.closedYaw - 10), "The door has opened a little.");
            yield return WaitFor(() => game.FinaleShown, 6);
        }

        [UnityTest]
        public IEnumerator TheStrangerEndsTheDemoHoweverTheShiftCloses([Values] Closing how)
        {
            var game = Game();
            game.SkipTutorial();
            yield return null;
            Assert.That((game.strangerRevenue, game.finaleRevenue), Is.EqualTo((808, 1616)));
            Assert.That(game.EndlessVisited, Is.False, "No endless outing is needed any more.");
            // Not before the goblin's news after the god.
            yield return OpenShift(game, 808);
            yield return CloseShift(game, Closing.Player);
            Assert.That((game.trade.Session.IsOpen, game.StrangerVisited), Is.EqualTo((false, false)), "Before the goblin's news: no stranger.");
            var past = game.Capture();
            past.godMet = true;
            past.goals.goblinAfterGod = true;
            Assert.That(game.Restore(past), Is.True);
            yield return null;
            // The first visit: no end yet.
            yield return OpenShift(game, 808);
            yield return CloseShift(game, Closing.Player);
            yield return ReadTheStranger(game);
            yield return HearTheGoblin(game);
            yield return WaitFor(() => game.FinalePending || game.FinaleShown, 2);
            Assert.That((game.FinalePending, game.FinaleShown), Is.EqualTo((false, false)), "After his first visit the demo goes on.");
            // Revenue alone no longer brings him back: the anthill's depth first.
            yield return OpenShift(game, 1616);
            yield return CloseShift(game, Closing.Player);
            Assert.That(game.trade.Session.IsOpen, Is.False, "Without the apron: no return.");
            Assert.That(game.StrangerReturned, Is.False);
            Hakaton.Expeditions.DungeonProgress.Restore(false, true);
            Assert.That(game.OutingsSinceStranger, Is.Zero);
            yield return OpenShift(game, 1616);
            yield return CloseShift(game, Closing.Player);
            Assert.That(game.StrangerReturned, Is.False, "The apron home but no outing since him: not yet.");
            var later = game.Capture();
            later.keepsakeHome = true;
            later.journeysAtStranger = -1; // as if one outing since him
            Assert.That(game.Restore(later), Is.True);
            Assert.That(game.OutingsSinceStranger, Is.EqualTo(1));
            yield return null;
            // The return: the end.
            yield return OpenShift(game, 1616, how == Closing.BulkBuyer);
            yield return CloseShift(game, how);
            yield return ReadTheStranger(game, true);
            yield return HearTheGoblin(game);
            Assert.That(game.FinalePending, Is.True, "The knock: somebody waits at the door.");
            yield return WaitFor(() => game.door.Knocking, 1);
            Assert.That(game.door.Knocking, Is.True, "Somebody knocks, series after series.");
            Assert.That(game.trade.DoorPrompt(), Is.EqualTo(game.answerDoorPrompt), "The door offers to open it.");
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.That(game.FinaleShown, Is.False, "The title waits for the player at the door.");
            yield return AnswerTheDoor(game);
            Assert.That(game.FinaleShown, Is.True, "«Конец демо» comes once the door is opened.");
            Assert.That((game.finaleTitle, game.finaleCaption), Is.EqualTo(("Конец демо", "Спасибо за игру · лавка остаётся открытой")));
            yield return WaitFor(() => game.fade.titleGroup.alpha > .5f, 3);
            Assert.That(game.fade.title.text, Does.StartWith(game.finaleTitle).And.Contain(game.finaleHook).And.Contain(game.finaleCaption),
                "The title, the hook and the thanks are on screen.");
            yield return new WaitForSecondsRealtime(game.finaleSeconds + 2);
            Assert.That(game.fade.titleGroup.alpha, Is.GreaterThan(.5f), "It stays until a key.");
            Assert.That(game.fade.subtitle.text, Is.EqualTo(game.finalePrompt));
            Assert.That(game.EndCardUp, Is.True);
            game.DismissEndCard();
            yield return WaitFor(() => game.fade.titleGroup.alpha <= 0, 4);
            Assert.That(game.fade.titleGroup.alpha, Is.LessThanOrEqualTo(0));
            // The game goes on: the last revenue goal.
            Assert.That(game.trade.Session.GrossRevenue, Is.GreaterThanOrEqualTo(1616));
            Assert.That(game.CurrentGoal, Is.Not.EqualTo(MainGoal.WorkShift));
            Assert.That(GameSaveStore.Load(game.SavePath, game.ValidateSave, out var save, out var warning), Is.True, warning);
            Assert.That((save.strangerVisited, save.strangerReturned, save.goals.finaleShown, save.keepsakeHome), Is.EqualTo((true, true, true, true)));

            if (how != Closing.Player) yield break;
            // Once per game: the next closing with the revenue brings neither him nor the title.
            yield return OpenShift(game, 2000);
            yield return CloseShift(game, Closing.Player);
            Assert.That(game.trade.Session.IsOpen, Is.False, "Closed at once: no last visitor.");
            yield return WaitFor(() => game.LectureActive || game.FinalePending, 3);
            Assert.That(game.LectureActive || game.FinalePending, Is.False);
        }

        [UnityTest]
        public IEnumerator OneCoinShortHeDoesNotCome()
        {
            var game = Game();
            game.SkipTutorial();
            yield return null;
            yield return OpenShift(game, 807);
            yield return CloseShift(game, Closing.Player);
            Assert.That(game.trade.Session.IsOpen, Is.False, "The shop closes at once.");
            yield return WaitFor(() => game.LectureActive || game.FinalePending, 3);
            Assert.That((game.StrangerVisited, game.LectureActive, game.FinalePending, game.FinaleShown), Is.EqualTo((false, false, false, false)));
            Assert.That(game.trade.Session.LastMessage, Is.EqualTo(TradingSession.ClosedNotice));
        }

        [UnityTest]
        public IEnumerator AnOlderSaveWithTheStrangerButNoTitleGetsHisReturn()
        {
            var game = Game();
            game.SkipTutorial();
            yield return null;
            game.trade.Session.CompleteRevenueGoal(1700);
            var older = game.Capture();
            older.strangerVisited = true;
            older.godMet = true;
            older.goals = null; // saved before the end of the demo existed
            older.keepsakeHome = true;
            Assert.That(game.Restore(older), Is.True);
            Assert.That(game.StrangerVisited, Is.True);
            Assert.That(game.FinaleShown, Is.False);
            yield return null;
            yield return OpenShift(game, 1700);
            yield return CloseShift(game, Closing.Player);
            yield return ReadTheStranger(game, true);
            yield return HearTheGoblin(game);
            yield return AnswerTheDoor(game);
            Assert.That(game.FinaleShown, Is.True, "The title comes after his return.");
            game.DismissEndCard();
        }

        [UnityTest]
        public IEnumerator AnOlderSaveWithTheTitleShownGetsNoMoreVisits()
        {
            var game = Game();
            game.SkipTutorial();
            yield return null;
            game.trade.Session.CompleteRevenueGoal(1700);
            var older = game.Capture();
            older.strangerVisited = true;
            older.godMet = true;
            older.goals.finaleShown = true;
            Assert.That(game.Restore(older), Is.True);
            Assert.That((game.StrangerReturned, game.FinaleShown), Is.EqualTo((true, true)));
            yield return null;
            yield return OpenShift(game, 1700);
            yield return CloseShift(game, Closing.Player);
            Assert.That(game.trade.Session.IsOpen, Is.False, "No visit: the shop closes at once.");
            yield return WaitFor(() => game.LectureActive || game.FinalePending, 3);
            Assert.That((game.LectureActive, game.FinalePending), Is.EqualTo((false, false)));
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
        }
    }
}
#endif
