#if UNITY_EDITOR
using System.Collections;
using Hakaton.Character;
using Hakaton.Expeditions;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// One-time lessons as cards with a pause (Kayosac, 2026-12-05): a card freezes the world and holds the player until it
    /// is closed, each lesson comes once per game, the given ones are in the save, and an outing's first lines (the first
    /// hit here) come as cards instead of the quiet notice. In the real scene with cards on; the save goes to a temporary folder.
    /// </summary>
    public sealed class TipCardPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";

        [UnitySetUp]
        public IEnumerator LoadTheGameWithAFreshSave()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(TipCardPlayTests));
            TipCard.CardsInTests = true;
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            TipCard.CardsInTests = false;
            SceneManager.SetActiveScene(SceneManager.CreateScene("Tip card test teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
            Time.timeScale = 1;
        }

        [UnityTest]
        public IEnumerator ACardPausesTheGameComesOnceAndTheFirstHitIsACard()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var world = game.expedition;
            var tips = game.Tips;
            Assert.That(tips, Is.Not.Null, "the game builds its lesson cards");
            yield return WaitFor(() => world.InPrologue && world.Running, 20);
            game.SkipTutorial();
            yield return WaitFor(() => !tips.IsOpen && tips.Waiting == 0 || tips.IsOpen, 3);
            if (tips.IsOpen) tips.Close();

            // A card: the world stands, the player is held, keys of the game wait.
            Assert.That(tips.ShowOnce("test-lesson", "Проверка подсказки"), Is.True);
            Assert.That(tips.ShowOnce("test-lesson", "Проверка подсказки"), Is.False, "once per game");
            yield return WaitFor(() => tips.IsOpen, 3);
            Assert.That(tips.Current, Is.EqualTo("Проверка подсказки"));
            yield return null;
            Assert.That(Time.timeScale, Is.EqualTo(0), "the world is frozen under the card");
            Assert.That(game.player.control.HasModalOwner, Is.True, "the player is held");
            Assert.That(GamePause.Suspended, Is.True, "keys of the game wait");
            tips.Close();
            yield return null;
            yield return null;
            Assert.That(Time.timeScale, Is.GreaterThan(0), "the world goes on once it is closed");
            Assert.That(GamePause.Suspended, Is.False);
            Assert.That(game.player.control.HeldByOthers(game), Is.False);

            // An outing's first hit: a card, not the notice.
            world.NextPlace = OutingPlace.Endless;
            Assert.That(game.TryDepart(), Is.True);
            yield return WaitFor(() => world.Running && !world.Returning, 10);
            world.vitals.Immortal = false;
            yield return WaitFor(() => tips.IsOpen, 3);
            if (tips.IsOpen) tips.Close(); // the outing's own lessons, if any, before the hit
            Assert.That(world.vitals.Hurt(1, Vector3.zero, null, true), Is.True);
            yield return WaitFor(() => tips.Current == ExpeditionWorld.FirstHurtLine, 3);
            Assert.That(tips.Current, Is.EqualTo(ExpeditionWorld.FirstHurtLine), "the first hit's line is a card");
            Assert.That(world.Notice, Is.Not.EqualTo(ExpeditionWorld.FirstHurtLine), "not the quiet notice too");
            Assert.That(world.Firsts.firstHurtLineShown, Is.True);
            tips.Close();
            yield return null;
            Assert.That(world.vitals.Hurt(1, Vector3.zero, null, true), Is.True);
            yield return null;
            Assert.That(tips.IsOpen, Is.False, "a second hit says nothing");

            // The first trophy card: a card that says it stays only until the end of the outing.
            var eye = world.viewCamera.transform;
            Assert.That(world.trophies.Give(eye.position + eye.forward * 3, 1), Is.True, "a trophy card flies in");
            yield return WaitFor(() => tips.IsOpen, 5);
            Assert.That(tips.Current, Does.StartWith("Трофейная карта «").And.Contain("до конца этой вылазки"));
            tips.Close();
            yield return null;

            // The given lessons are in the save.
            var save = game.Capture();
            Assert.That(save.tipsShown, Does.Contain("test-lesson").And.Contain("first-hurt").And.Contain("first-trophy"));
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
        }
    }
}
#endif
