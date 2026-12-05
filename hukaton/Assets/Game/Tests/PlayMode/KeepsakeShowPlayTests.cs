#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// The previous owner's apron comes home: while the goblin talks about it, its picture comes up out of the player into
    /// his hands, and when he is done it goes back down into the bag.
    /// </summary>
    public sealed class KeepsakeShowPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        /// <summary>Screenshots into Logs/bridge (a look at the show by eye); off in normal runs.</summary>
        static readonly bool Shots = false;

        [UnitySetUp]
        public IEnumerator LoadTheGameWithAFreshSave()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(KeepsakeShowPlayTests));
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Keepsake test teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        [UnityTest]
        public IEnumerator TheApronGoesToTheGoblinsHandsAndBackIntoTheBag()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            game.SkipTutorial();
            var apron = game.trade.FindItem(GameLoop.KeepsakeId);
            Assert.That(apron, Is.Not.Null, "the apron is in the loot catalogue");
            Assert.That(apron.icon, Is.Not.Null);
            yield return null;
            // As when the apron comes home (CompleteOuting): the goblin's word about it, and the show with it.
            Assert.That(game.lecture.Play(game.keepsakeLecture, game.tutorial.goblin), Is.True);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(GameLoop).GetField("keepsakeLectureRunning", flags).SetValue(game, true);
            typeof(GameLoop).GetMethod("ShowKeepsake", flags).Invoke(game, null);
            var lecture = game.lecture;
            Assert.That(lecture.Active, Is.True, "the goblin talks about the apron");
            Assert.That(game.KeepsakeShowing, Is.True, "the show waits for his first line");
            yield return WaitFor(() => lecture.Line == 0, 5);
            yield return new WaitForSecondsRealtime(1f);
            Assert.That(game.KeepsakeShowing, Is.True, "in his hands while he talks");
            yield return Shot("narr-keepsake-held");
            float end = Time.realtimeSinceStartup + 15;
            while (lecture.Active && Time.realtimeSinceStartup < end)
            {
                lecture.Continue();
                yield return new WaitForSecondsRealtime(.3f);
            }
            Assert.That(lecture.Active, Is.False);
            yield return WaitFor(() => !game.KeepsakeShowing, 3);
            Assert.That(game.KeepsakeShowing, Is.False, "back in the bag once he is done");
        }

        static IEnumerator Shot(string name)
        {
            if (!Shots) yield break;
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            System.IO.File.WriteAllBytes($"Logs/bridge/{name}.png", tex.EncodeToPNG());
            Object.Destroy(tex);
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
        }
    }
}
#endif
