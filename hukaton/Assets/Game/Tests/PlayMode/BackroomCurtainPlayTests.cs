#if UNITY_EDITOR
using System.Collections;
using Hakaton.Trading.Unity;
using Hakaton.Tutorial;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// The backroom curtain: shut and in the way while the tutorial keeps the backroom closed; the goblin's call («загляни
    /// за занавеску») lets it part, and it does so once the player looks at it, then stays apart until he has come up to
    /// it; from then on it parts while the player comes up to it (not while he stands at the counter with his back to it)
    /// and falls shut when he walks off.
    /// </summary>
    public sealed class BackroomCurtainPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";

        [UnitySetUp]
        public IEnumerator LoadTheGameWithAFreshSave()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(BackroomCurtainPlayTests));
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Curtain test teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        [UnityTest]
        public IEnumerator TheCurtainIsShutUntilTheGoblinCallsThenPartsForThePlayer()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var tutorial = game.tutorial;
            game.SkipTutorial();
            yield return null;
            var curtain = Object.FindAnyObjectByType<BackroomCurtain>();
            Assert.That(curtain, Is.Not.Null, "The backroom doorway has its curtain.");
            Assert.That(curtain.blocker, Is.Not.Null);
            var stand = new GameObject("Player stand-in").transform;
            curtain.player = stand;
            Vector3 front = curtain.transform.forward;
            void Stand(float metres, bool facingIt)
            {
                stand.position = curtain.transform.position + front * metres + Vector3.up * 1.6f;
                stand.rotation = Quaternion.LookRotation(facingIt ? -front : front);
            }

            // Mid-lesson: shut and in the way, even with the player right at it.
            Assert.That(game.Restore(Saved(game, ShopTutorialStage.Trading, 0)), Is.True);
            Stand(.8f, true);
            yield return Seconds(1);
            Assert.That(curtain.Locked, Is.True);
            Assert.That(curtain.blocker.enabled, Is.True);
            Assert.That(curtain.Openness, Is.LessThan(.02f));

            // The finale before the call: still shut. The player at the counter, his back to the curtain.
            Stand(.47f, false);
            Assert.That(game.Restore(Saved(game, ShopTutorialStage.Finale, 0)), Is.True);
            yield return Seconds(.3f);
            Assert.That(curtain.Locked, Is.True);
            yield return ReadOn(tutorial);

            // «Перед уходом загляни за занавеску»: free now, but it waits until the player looks at it.
            yield return Seconds(1.5f);
            Assert.That(curtain.Locked, Is.False);
            Assert.That(curtain.blocker.enabled, Is.False);
            Assert.That(curtain.Invited, Is.True);
            Assert.That(curtain.Openness, Is.LessThan(.02f), "Behind his back it does not part yet.");
            Stand(4, true);
            yield return Seconds(5);
            Assert.That(curtain.Seen, Is.True);
            Assert.That(curtain.Openness, Is.GreaterThan(.95f), "He looks: it is drawn apart before his eyes.");
            while (tutorial.Active) yield return ReadOn(tutorial);
            Stand(5, false);
            yield return Seconds(1);
            Assert.That(curtain.Openness, Is.GreaterThan(.95f), "It waits for the player.");

            // He comes up, walks off: it falls shut; and parts again whenever he comes to it.
            Stand(.8f, true);
            yield return Seconds(.5f);
            Stand(5, true);
            yield return Seconds(2);
            Assert.That(curtain.Invited, Is.False);
            Assert.That(curtain.Openness, Is.LessThan(.05f), "Walked off: shut.");
            Stand(.8f, true);
            yield return Seconds(2);
            Assert.That(curtain.Openness, Is.GreaterThan(.95f), "Coming up: apart.");
            Assert.That(curtain.blocker.enabled, Is.False);
            Stand(.47f, false);
            yield return Seconds(2);
            Assert.That(curtain.Openness, Is.LessThan(.05f), "At the counter with his back to it: shut.");
            Object.Destroy(stand.gameObject);
        }

        static GameSave Saved(GameLoop game, ShopTutorialStage stage, int linesRead)
        {
            var save = game.Capture();
            save.tutorial = new TutorialSave { stage = (int)stage, linesRead = linesRead, stockGiven = true };
            return save;
        }

        static IEnumerator ReadOn(ShopTutorial tutorial)
        {
            int before = tutorial.Save().linesRead;
            var stage = tutorial.Stage;
            for (int i = 0; i < 6 && tutorial.Stage == stage && tutorial.Save().linesRead == before; i++)
            {
                tutorial.Continue();
                yield return null;
                yield return null;
            }
        }

        static IEnumerator Seconds(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
        }
    }
}
#endif
