#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hakaton.Decks;
using Hakaton.Decks.Unity;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.EnemyDebug.Tests.PlayMode
{
    /// <summary>
    /// «Подмена» на настоящих существах отладочной сцены (Kayosac 2026-12-06): меняется местами с существом на любом
    /// расстоянии; схвативший игрока отпускает; крупное тело, которому негде встать у игрока, — промах.
    /// </summary>
    public class SwapPlayTests
    {
        EnemyDebugSandbox sandbox;
        ExpeditionWorld world;
        readonly List<GameObject> made = new List<GameObject>();
        static readonly Vector3 Spot = new Vector3(50, 0, -30);

        [UnitySetUp]
        public IEnumerator LoadSavedScene()
        {
            Time.timeScale = 1;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/EnemyDebug/Scenes/EnemyDebug.unity", new LoadSceneParameters(LoadSceneMode.Single));
            sandbox = Object.FindFirstObjectByType<EnemyDebugSandbox>();
            yield return Wait(.3f);
            world = sandbox.world;
            Assert.That(world.Running, Is.True);
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            foreach (var go in made) if (go) Object.Destroy(go);
            made.Clear();
            if (sandbox) sandbox.ClearLive();
            yield return null;
        }

        static IEnumerator Wait(float seconds) { float until = Time.time + seconds; while (Time.time < until) yield return null; }

        static DeckPrototypeConfig Config => AssetDatabase.LoadAssetAtPath<DeckPrototypeConfig>("Assets/Game/Data/Cards.asset");

        void Swap(Component target)
        {
            var definition = Config.Find("swap");
            var copy = new Expedition(new CardCopy[0], 3, 1).GrantToHand(definition.ToSpec(), 1);
            var collider = target.GetComponentsInChildren<Collider>().First(c => !c.isTrigger && c.enabled);
            var context = new ImpactContext(world, copy, definition, collider, collider.bounds.center, Vector3.up, Vector3.forward * 20,
                world.motor.transform.position);
            ((CardEffect)definition.effectAsset).Apply(context);
        }

        WorldCreature Beast(string name, Vector3 at)
        {
            var preview = sandbox.Previews.FirstOrDefault(p => p.source && p.source.name == name);
            Assert.That(preview, Is.Not.Null, name);
            var creature = sandbox.Spawn(preview);
            creature.Resume(creature.maximumHealth, at);
            return creature;
        }

        Vector3 PlayerFeet => sandbox.motor.transform.position;
        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0; return Vector3.Distance(a, b); }

        [UnityTest]
        public IEnumerator SwapsWithABeastFarBeyondTheOldRange()
        {
            Vector3 a = Spot, b = Spot + new Vector3(0, 0, 40);
            sandbox.motor.Teleport(a + Vector3.up * .05f, Quaternion.identity);
            var dog = Beast("Goblin dog", b);
            dog.Distract(30);
            yield return Wait(.4f);
            Vector3 dogBefore = dog.Position;
            Swap(dog);
            yield return Wait(.3f);
            Assert.That(Flat(PlayerFeet, dogBefore), Is.LessThan(1.2f), "the player stands where the dog stood, 40 m away");
            Assert.That(Flat(dog.Position, a), Is.LessThan(1.5f), "the dog stands where the player stood");
            Assert.That(dog.Alive, Is.True);
        }

        [UnityTest]
        public IEnumerator AHolderLetsGoWhenSwapped()
        {
            var preview = sandbox.Previews.FirstOrDefault(p => p.source && p.source.name == "Swamp mutant");
            Assert.That(preview, Is.Not.Null);
            var mutant = sandbox.Spawn(preview);
            var at = mutant.Position + mutant.transform.forward * 2.2f;
            if (UnityEngine.AI.NavMesh.SamplePosition(at, out var hit, 2, UnityEngine.AI.NavMesh.AllAreas)) at = hit.position;
            sandbox.motor.Teleport(at + Vector3.up * .1f, Quaternion.LookRotation(mutant.Position - at));
            float until = Time.time + 6;
            while (Time.time < until && !mutant.Holding) yield return null;
            Assert.That(mutant.Holding, Is.True, "grabbed first");
            Swap(mutant);
            yield return null;
            Assert.That(mutant.Holding, Is.False, "swapped: it lets go");
            yield return Wait(.4f);
            Assert.That(sandbox.motor.MoveSpeedScale, Is.GreaterThan(.5f), "free to walk");
        }

        [UnityTest]
        public IEnumerator TheQueenDoesNotFitIntoANarrowGapAndStaysPut()
        {
            Vector3 a = Spot;
            sandbox.motor.Teleport(a + Vector3.up * .05f, Quaternion.identity);
            // A gap 1.2 m wide and 3 m high around the player: room for him, not for the Queen.
            foreach (float side in new[] { -1f, 1f })
            {
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                made.Add(wall);
                wall.transform.position = a + new Vector3(side * 1.1f, 1.5f, 0);
                wall.transform.localScale = new Vector3(1, 3, 6);
                var roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
                made.Add(roof);
                roof.transform.position = a + new Vector3(0, 3.5f, side * 3.5f);
                roof.transform.localScale = new Vector3(3, 1, 1);
            }
            var lid = GameObject.CreatePrimitive(PrimitiveType.Cube);
            made.Add(lid);
            lid.transform.position = a + new Vector3(0, 3.1f, 0);
            lid.transform.localScale = new Vector3(3.2f, .2f, 6);
            var queen = Beast("AntQueen", Spot + new Vector3(0, 0, 25));
            yield return Wait(.4f);
            Vector3 queenBefore = queen.Position, playerBefore = PlayerFeet;
            Swap(queen);
            yield return Wait(.2f);
            Assert.That(Flat(PlayerFeet, playerBefore), Is.LessThan(.5f), "a miss: the player stays");
            Assert.That(Flat(queen.Position, queenBefore), Is.LessThan(1f), "and so does the Queen");
        }
    }
}
#endif
