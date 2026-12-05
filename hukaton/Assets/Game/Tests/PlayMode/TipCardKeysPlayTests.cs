#if UNITY_EDITOR
using System.Collections;
using Hakaton.Character;
using Hakaton.Trading;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// The key that closes a lesson card goes no further (Kayosac, 2026-12-05: the shift clock's card closed with E also
    /// closed the open shop, since E at the counter means «close the shop»). At the open counter a card closed with E leaves
    /// the shift open; the next E does close it. Real scene, real input devices fed state every frame; the save
    /// goes to a temporary folder.
    /// </summary>
    public sealed class TipCardKeysPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        Keyboard keyboard, previousKeyboard;
        KeyboardState keys;
        InputSettings.EditorInputBehaviorInPlayMode previousEditorBehavior;
        InputSettings.BackgroundBehavior previousBackground;
        InputSettings.UpdateMode previousUpdate;

        [UnitySetUp]
        public IEnumerator LoadTheGameWithOwnKeyboard()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(TipCardKeysPlayTests));
            TipCard.CardsInTests = true;
            previousKeyboard = Keyboard.current;
            previousEditorBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            previousBackground = InputSystem.settings.backgroundBehavior;
            previousUpdate = InputSystem.settings.updateMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keys = new KeyboardState();
            keyboard = InputSystem.AddDevice<Keyboard>();
            InputSystem.onBeforeUpdate += Feed; InputSystem.onAfterUpdate += SelectDevice;
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreDeviceAndSave()
        {
            keys = new KeyboardState();
            InputSystem.onBeforeUpdate -= Feed; InputSystem.onAfterUpdate -= SelectDevice;
            InputSystem.RemoveDevice(keyboard);
            if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            InputSystem.settings.editorInputBehaviorInPlayMode = previousEditorBehavior;
            InputSystem.settings.backgroundBehavior = previousBackground;
            InputSystem.settings.updateMode = previousUpdate;
            TipCard.CardsInTests = false;
            SceneManager.SetActiveScene(SceneManager.CreateScene("Tip card keys teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
            Time.timeScale = 1;
        }

        void Feed()
        {
            if (InputState.currentUpdateType != InputUpdateType.Dynamic) return;
            InputSystem.QueueStateEvent(keyboard, keys);
        }

        void SelectDevice() { if (InputState.currentUpdateType == InputUpdateType.Dynamic) keyboard.MakeCurrent(); }

        [UnityTest]
        public IEnumerator TheKeyThatClosesACardDoesNotCloseTheShop()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var tips = game.Tips;
            game.SkipTutorial();
            yield return WaitFor(() => !tips.IsOpen && tips.Waiting == 0 || tips.IsOpen, 3);
            if (tips.IsOpen) tips.Close();
            yield return null; yield return null;

            var trade = game.trade;
            var session = trade.Session;
            session.StockEmptySlotsRandomly();
            int slot = System.Linq.Enumerable.First(System.Linq.Enumerable.Range(0, session.Slots.Count), i => session.Slots[i] != null);
            int price = session.Slots[slot].Definition.RecommendedPrice;
            session.CustomerScript = () => new CustomerTerms { Name = "Тест", RequestedSlot = slot, MaxPrice = price * 2, Script = new ScriptedHaggle(1, price, price * 10) };
            Assert.That(session.Open(), Is.True);
            // The first own shift: the shift clock's card comes up as the visitor walks in, and stands him still.
            yield return WaitFor(() => tips.IsOpen, 5);
            Assert.That(tips.Current, Is.EqualTo(game.shiftClockLine), "the shift clock's card");
            yield return WaitUnscaled(TipCard.MinOpenSeconds + .1f);
            Assert.That(trade.CustomerReady, Is.False, "the visitor is still on his way: E at the counter now means «close the shop»");

            yield return Press(Key.E);
            Assert.That(tips.IsOpen, Is.False, "E closes the card");
            yield return WaitUnscaled(.3f);
            Assert.That(session.IsOpen, Is.True, "the shift goes on after the card");
            Assert.That(GamePause.Suspended, Is.False);

            // The same E with no card (the visitor still walking) does close the shop, as it always did.
            Assert.That(trade.CustomerReady, Is.False);
            yield return Press(Key.E);
            yield return WaitUnscaled(.3f);
            Assert.That(session.IsOpen, Is.False, "E closes the shop when no card is up");
            session.CustomerScript = null;
        }

        IEnumerator Press(Key key)
        {
            keys = new KeyboardState(key);
            yield return null; yield return null;
            keys = new KeyboardState();
            yield return null; yield return null;
        }

        static IEnumerator WaitUnscaled(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds, bool must = true)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
            if (must) Assert.That(condition(), Is.True, "timed out");
        }
    }
}
#endif
