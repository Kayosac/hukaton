#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Hakaton.Computer;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// The PC's «Справочник»: every catalogue item is listed; the ones the player has had show their picture and name,
    /// the rest a question mark and «???»; an open item's card tells where it comes from with chances read from the
    /// game's own tables (a creature's drop table, the anthill's garrison); the record of opened items is saved; Гвоздик
    /// explains the window at its first opening. The save goes to a temporary folder of the test (GameSaveFolder).
    /// </summary>
    public sealed class PcCodexPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";

        [UnitySetUp]
        public IEnumerator LoadTheGameWithAFreshSave()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(PcCodexPlayTests));
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            var pc = Object.FindAnyObjectByType<PcComputer>();
            if (pc) pc.CloseImmediately();
            SceneManager.SetActiveScene(SceneManager.CreateScene("Codex teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        static PcGuide Guide => Object.FindAnyObjectByType<PcGuide>(FindObjectsInactive.Include);

        static void FinishTours(bool codexToo)
        {
            var guide = Guide;
            if (!guide || !guide.book) return;
            foreach (var tour in new[] { guide.desktopTour, guide.cardsTour, guide.mergeTour, guide.upgradesTour, guide.hapayTour, guide.storageTour })
                guide.book.Progress.Finish(tour.id);
            if (codexToo) guide.book.Progress.Finish(guide.codexTour.id);
        }

        [UnityTest]
        public IEnumerator TheCodexOpensWhatThePlayerHasHadAndTellsWhereItComesFrom()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            game.SkipTutorial();
            FinishTours(true);
            var pc = Object.FindAnyObjectByType<PcComputer>();
            Assert.That(pc.codex, Is.Not.Null, "«Справочник» is wired into the PC.");
            Assert.That(pc.Seen, Is.SameAs(game.CodexSeen));
            var catalog = pc.codex.catalog;
            Assert.That(game.CodexSeen.Mark("wolf_pelt"), Is.True);
            Assert.That(game.CodexSeen.Has("hypercube"), Is.False);

            Assert.That(pc.Open(), Is.True);
            yield return WaitFor(() => pc.Running, 8);
            pc.desktop.Open(pc.codex.window);
            yield return null;
            yield return null;
            var codex = pc.codex;
            codex.SetSort(PcCodexSortMode.FoundFirst);
            yield return null;
            int listed = catalog.items.Count(i => i && !string.IsNullOrEmpty(i.id));
            Assert.That(codex.Rows.Count(r => r.gameObject.activeSelf), Is.EqualTo(listed), "Every item of the catalogue is listed.");

            var items = catalog.items.Where(i => i && !string.IsNullOrEmpty(i.id)).ToList();
            var hidden = codex.Rows[codex.IndexOf("hypercube")];
            Assert.That(hidden.Known, Is.False);
            Assert.That(hidden.title.text, Is.EqualTo("???"), "An item never had has no name.");
            Assert.That(hidden.icon.sprite, Is.SameAs(codex.unknownIcon), "…and no picture of its own.");
            int peltIndex = codex.IndexOf("wolf_pelt");
            var pelt = codex.Rows[peltIndex];
            var peltItem = codex.Items[peltIndex];
            Assert.That(pelt.Known, Is.True);
            Assert.That(pelt.title.text, Is.EqualTo(peltItem.displayName));
            Assert.That(pelt.icon.sprite, Is.Not.SameAs(codex.unknownIcon));
            Assert.That(codex.foundTotal.text, Does.StartWith("Открыто: " + codex.KnownCount + " из " + listed));

            // The card: who drops it, how likely, where it lives — from the goblin dog's own table.
            codex.Select(peltIndex, true);
            yield return null;
            var sources = game.Codex.SourcesOf("wolf_pelt");
            var dog = sources.FirstOrDefault(s => s.Kind == PcCodexSourceKind.Creature && s.Title == "Гоблин-пёс");
            Assert.That(dog, Is.Not.Null, "The goblin dog drops the pelt.");
            var dogPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Game/Prefabs/Goblin dog.prefab")
                .GetComponent<Hakaton.Expeditions.WorldCreature>();
            Assert.That(dog.Chance, Is.EqualTo(dogPrefab.drops.ChanceOf(peltItem)).Within(1e-5f), "The chance is the table's.");
            Assert.That(dog.Places.Any(p => p.Spots.Contains("стоянка")), Is.True, "Goblin dogs live at the camp, among other places.");
            Assert.That(codex.sources.text, Does.Contain("Гоблин-пёс").And.Contain(PcCodexWindow.Percent(dog.Chance)));
            Assert.That(codex.title.text, Is.EqualTo(peltItem.displayName));

            // The anthill's own: its garrison drops the crown.
            var crown = game.Codex.SourcesOf("ant_queen_crown");
            Assert.That(crown.Any(s => s.Kind == PcCodexSourceKind.Creature && s.Places.Any(p => p.Name == "Муравейник")), Is.True);
            // Finds: a curio of the crystal pool.
            Assert.That(game.Codex.SourcesOf("hypercube").Any(s => s.Kind == PcCodexSourceKind.Find && s.Chance > 0), Is.True);
            // Every item that drops or lies somewhere has at least one source.
            Assert.That(items.Count(i => game.Codex.SourcesOf(i.id).Count > 0), Is.GreaterThan(items.Count * 3 / 4));

            // A hidden item's card says nothing of where it is.
            codex.Select(codex.IndexOf("hypercube"), true);
            yield return null;
            Assert.That(codex.title.text, Is.EqualTo("???"));
            Assert.That(codex.sourcesScroll.gameObject.activeSelf, Is.False);

            // Sorting: the open items come first in every order, sorted; the hidden ones keep the catalogue's order after them.
            game.CodexSeen.Mark("juice_carton");
            game.CodexSeen.Mark("honey_jar");
            codex.Select(codex.IndexOf("wolf_pelt"), false);
            foreach (var mode in PcCodexWindow.SortCycle)
            {
                codex.SetSort(mode);
                int open = codex.KnownCount;
                Assert.That(codex.Rows.Take(open).All(r => r.Known), Is.True, mode + ": open items first.");
                Assert.That(codex.Rows.Skip(open).Where(r => r.gameObject.activeSelf).Any(r => r.Known), Is.False, mode + ": hidden ones last.");
                var hiddenOrder = codex.Items.Skip(open).Select(i => items.IndexOf(i)).ToList();
                Assert.That(hiddenOrder, Is.Ordered, mode + ": hidden ones in the catalogue's order.");
                Assert.That(codex.Selected.id, Is.EqualTo("wolf_pelt"), mode + ": the chosen item stays chosen.");
                Assert.That(codex.Rows[codex.IndexOf("wolf_pelt")].background.color, Is.EqualTo(codex.Rows[0].selectedColour));
                Assert.That(codex.sortLabel.text, Does.StartWith("Сортировка: "));
            }
            codex.SetSort(PcCodexSortMode.Price);
            var prices = codex.Items.Take(codex.KnownCount).Select(i => i.price).ToList();
            Assert.That(prices, Is.Ordered.Descending, "Dearest first.");
            codex.SetSort(PcCodexSortMode.Name);
            var names = codex.Items.Take(codex.KnownCount).Select(i => i.displayName).ToList();
            Assert.That(names, Is.Ordered.Using((System.Collections.Generic.IComparer<string>)System.StringComparer.CurrentCultureIgnoreCase));
            codex.NextSort();
            Assert.That(codex.Sort, Is.EqualTo(PcCodexSortMode.Category), "The button goes round.");
            Assert.That(codex.Spot("sort"), Is.Not.Null, "Гвоздик can point at the sort button.");
            codex.SetSort(PcCodexSortMode.FoundFirst);

            // Saved and restored.
            var save = game.Capture();
            Assert.That(save.codexSeen, Does.Contain("wolf_pelt"));
            pc.CloseImmediately();
        }

        [UnityTest]
        public IEnumerator GvozdikExplainsTheCodexAtItsFirstOpening()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            game.SkipTutorial();
            FinishTours(false);
            var pc = Object.FindAnyObjectByType<PcComputer>();
            game.CodexSeen.Mark("wolf_pelt");
            Assert.That(pc.Open(), Is.True);
            yield return WaitFor(() => pc.Running, 8);
            var guide = Guide;
            Assert.That(guide.Seen(guide.codexTour.id), Is.False);
            pc.desktop.Open(pc.codex.window);
            yield return WaitFor(() => guide.Running, 3);
            Assert.That(guide.Running, Is.True, "Гвоздик starts explaining.");
            Assert.That(guide.Tour, Is.EqualTo(guide.codexTour.id));
            pc.CloseImmediately();
        }

        [UnityTest]
        public IEnumerator GvozdikAndHisBalloonStayOnTheScreenThroughTheCodexTour()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            game.SkipTutorial();
            FinishTours(false);
            var pc = Object.FindAnyObjectByType<PcComputer>();
            game.CodexSeen.Mark("wolf_pelt");
            Assert.That(pc.Open(), Is.True);
            yield return WaitFor(() => pc.Running, 8);
            var guide = Guide;
            pc.desktop.Open(pc.codex.window);
            yield return WaitFor(() => guide.Running, 3);
            var screen = guide.spotlight.rectTransform;
            var body = guide.helper.balloon.Body;
            bool sawLeft = false;
            for (int step = 0; step < 12 && guide.Running; step++)
            {
                yield return WaitFor(() => false, .5f);
                string key = guide.Step != null ? guide.Step.key : "?";
                foreach (var part in new[] { body, (RectTransform)guide.helper.figure.transform })
                {
                    var corners = new Vector3[4];
                    part.GetWorldCorners(corners);
                    foreach (var corner in corners)
                    {
                        Vector2 local = screen.InverseTransformPoint(corner);
                        Assert.That(screen.rect.Contains(local), Is.True, key + ": " + part.name + " leaves the PC screen at " + local + " (screen " + screen.rect + ")");
                    }
                }
                sawLeft |= guide.helper.root.localScale.x < 0;
                guide.Continue();
            }
            Assert.That(sawLeft, Is.True, "Some step puts Гвоздик in the left corner (the card on the right is lit).");
            guide.Abort();
            pc.CloseImmediately();
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
        }
    }
}
#endif
