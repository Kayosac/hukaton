#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Expeditions.Tests.PlayMode
{
    /// <summary>The chest mimic in its lab scene (Assets/ChestArt/Scenes/MimicLab.unity), with a running outing.</summary>
    public sealed class ChestMimicPlayTests
    {
        ExpeditionWorld world;

        [UnitySetUp]
        public IEnumerator LoadLab()
        {
            Time.timeScale = 1;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/ChestArt/Scenes/MimicLab.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            world = Object.FindFirstObjectByType<ExpeditionWorld>();
            Assert.That(world, Is.Not.Null);
            float until = Time.time + 3;
            while (!world.Running && Time.time < until) yield return null;
            Assert.That(world.Running, "the lab opens an outing by itself");
        }

        static ChestMimic Lab(int rank) =>
            Object.FindObjectsByType<ChestMimic>(FindObjectsSortMode.None).First(m => m.chest.tier.rank == rank);

        /// <summary>A fresh mimic of the given rank, as a world would spawn it.</summary>
        ChestMimic Spawn(int rank, Vector3 at)
        {
            string name = new[] { "Mimic 1 Beggar", "Mimic 2 Common", "Mimic 3 Sturdy", "Mimic 4 Rich", "Mimic 5 Legendary" }[rank - 1];
            var prefab = AssetDatabase.LoadAssetAtPath<TreasureChest>("Assets/Expedition/Prefabs/Chests/Mimics/" + name + ".prefab");
            var chest = Object.Instantiate(prefab, at, Quaternion.identity);
            chest.world = world;
            return chest.GetComponent<ChestMimic>();
        }

        void StandInFront(ChestMimic mimic, float distance)
        {
            Vector3 at = mimic.transform.position - mimic.transform.forward * distance;
            world.motor.Teleport(at, Quaternion.LookRotation(mimic.transform.forward));
        }

        static IEnumerator Seconds(float seconds)
        {
            float until = Time.time + seconds;
            while (Time.time < until) yield return null;
        }

        [UnityTest]
        public IEnumerator FrozenMimicOpensWithoutABiteForThePlainPayout()
        {
            var mimic = Lab(2);
            StandInFront(mimic, 1.8f);
            yield return null;
            mimic.Freeze(10);
            Assert.That(mimic.Frozen && mimic.chest.Available, "frozen it can be aimed at and opened");
            Assert.That(mimic.chest.Open(), Is.True);
            yield return Seconds(2.5f);
            Assert.That(mimic.Bites, Is.Zero);
            Assert.That(mimic.Current, Is.EqualTo(ChestMimic.State.Opened));
            Assert.That(mimic.chest.Opened, Is.True);
            Assert.That(mimic.chest.LastPayout, Is.InRange(mimic.chest.tier.coins.x, mimic.chest.tier.coins.y));
            Assert.That(mimic.Alive, Is.False, "an opened mimic is spent");
        }

        [UnityTest]
        public IEnumerator OpeningItAwakeEndsInABiteAndItKeepsBiting()
        {
            var mimic = Lab(3);
            StandInFront(mimic, 1.8f);
            yield return null;
            Assert.That(mimic.chest.Open(), Is.True, "E is taken by the mimic");
            Assert.That(mimic.chest.Opened, Is.False, "it does not open");
            yield return null;
            Assert.That(mimic.Busy && !mimic.chest.Available, "warning: no prompt while it attacks");
            yield return Seconds(mimic.warnSeconds + .4f);
            Assert.That(mimic.Bites, Is.EqualTo(1), "the bite lands on a player who stayed");
            Assert.That(mimic.Hunting, Is.True, "it does not run off: it stays on the player");
            yield return Seconds(ChestMimic.HuntBiteEvery + ChestMimic.HuntWarnSeconds + 1f);
            Assert.That(mimic.Bites, Is.GreaterThanOrEqualTo(2), "a player who stays is bitten again");
            Assert.That(mimic.Current, Is.EqualTo(ChestMimic.State.Alert));
        }

        [UnityTest]
        public IEnumerator AwakeItHopsAfterThePlayer()
        {
            var mimic = Lab(3);
            Vector3 away = mimic.transform.position - mimic.transform.forward * 7;
            world.motor.Teleport(away, Quaternion.LookRotation(mimic.transform.forward));
            yield return null;
            // Given away (the Gilding card): it shows itself, then comes for the player.
            Assert.That(mimic.Expose(), Is.True);
            yield return Seconds(mimic.revealSeconds + .1f);
            Assert.That(mimic.Hunting, Is.True);
            float start = Flat(mimic.transform.position - away).magnitude;
            yield return Seconds(2f);
            Assert.That(mimic.Alive, Is.True);
            Assert.That(Flat(mimic.transform.position - away).magnitude, Is.LessThan(start - 3), "it closed in on the player");
        }

        [UnityTest]
        public IEnumerator OutrunItGoesHomeAndThenSpringsWithoutE()
        {
            var mimic = Lab(2);
            StandInFront(mimic, 1.8f);
            yield return null;
            Assert.That(mimic.chest.Open(), Is.True);
            yield return Seconds(mimic.warnSeconds + .4f);
            Assert.That(mimic.Bites, Is.EqualTo(1));

            // Gone far: it gives up and plays chest again where it appeared, on guard.
            world.motor.Teleport(mimic.Home + new Vector3(0, 0, -(ChestMimic.GiveUpDistance + 3)), Quaternion.identity);
            float until = Time.time + 10;
            while (mimic.Busy && Time.time < until) yield return null;
            Assert.That(mimic.Busy, Is.False, "plays chest again after it gives up");
            Assert.That(mimic.Current, Is.EqualTo(ChestMimic.State.Alert));
            Assert.That(mimic.chest.Available, Is.True);
            Assert.That(Flat(mimic.transform.position - mimic.Home).magnitude, Is.LessThan(1.2f), "back home");

            // On guard it springs at a player who walks up, no E needed.
            StandInFront(mimic, 1.8f);
            yield return Seconds(mimic.warnSeconds + .5f);
            Assert.That(mimic.Bites, Is.EqualTo(2));
            Assert.That(mimic.chest.Opened, Is.False);
        }

        [UnityTest]
        public IEnumerator UnderTheCrowsItNeverBites()
        {
            var mimic = Lab(3);
            StandInFront(mimic, 1.8f);
            yield return null;
            // Карта «Вороньё» сажает на мимика стаю (как CrowsEffect: 1 HP в секунду, 4 с).
            var effect = AssetDatabase.LoadAssetAtPath<Hakaton.Expeditions.Cards.CrowsEffect>("Assets/Game/Data/Effects/Crows.asset");
            Assert.That(effect && effect.flockPrefab, Is.True);
            var flock = world.SpawnForOuting(effect.flockPrefab, mimic.Centre, Quaternion.identity);
            flock.Attach(mimic, 1, 4, Time.time);
            Assert.That(mimic.Distracted, Is.True, "вороны отвлекли мимика");
            Assert.That(mimic.chest.Open(), Is.True, "E по сундуку");
            yield return Seconds(mimic.warnSeconds + .6f);
            Assert.That(mimic.Bites, Is.Zero, "под воронами не кусает — удирает");
            StandInFront(mimic, 1);
            yield return Seconds(1.5f);
            Assert.That(mimic.Bites, Is.Zero, "и вплотную тоже");
            Object.Destroy(flock.gameObject);
        }

        [UnityTest]
        public IEnumerator KilledItPaysMoreThanAPlainChestOfItsTier()
        {
            foreach (int rank in new[] { 1, 4 })
            {
                var mimic = Lab(rank);
                world.motor.Teleport(mimic.transform.position + new Vector3(0, 0, -12), Quaternion.identity);
                yield return null;
                Assert.That(mimic.TakeDamage(new DamageInfo(1000, Vector3.zero, mimic.Centre)), Is.True);
                Assert.That(mimic.Current, Is.EqualTo(ChestMimic.State.Dead));
                yield return Seconds(.8f);
                Assert.That(mimic.chest.Opened, Is.True);
                Assert.That(mimic.chest.LastPayout, Is.GreaterThan(mimic.chest.tier.coins.y), "more than any plain chest of rank " + rank);
                Assert.That(mimic.Bites, Is.Zero);
            }
        }

        [UnityTest]
        public IEnumerator AnyCardDamageKillsItWhileShut()
        {
            var mimic = Lab(5);
            world.motor.Teleport(mimic.transform.position + new Vector3(0, 0, -12), Quaternion.identity);
            yield return null;
            Assume.That(mimic.Health, Is.GreaterThan(1));
            Assert.That(mimic.TakeDamage(new DamageInfo(1, Vector3.zero, mimic.Centre)), Is.True);
            Assert.That(mimic.Current, Is.EqualTo(ChestMimic.State.Dead), "half a heart into the shut lid is enough");
            Assert.That(ChestMimic.ClosedKill(false, null), Is.False, "awake (biting, running, panting) it takes damage as usual");
        }

        [UnityTest]
        public IEnumerator CardsReachItLikeACreature()
        {
            var mimic = Lab(5);
            var fighters = new System.Collections.Generic.List<ICombatant>();
            world.Combatants(fighters);
            Assert.That(fighters, Does.Contain(mimic), "lightning and tar find it among the fighters");
            Assert.That(Combat.Of(mimic.chest.lid.Lid.GetComponent<Collider>()), Is.EqualTo(mimic), "a card hitting the lid hits the mimic");
            yield return null;
        }

        [UnityTest]
        public IEnumerator EveryStateComesBackAsItWasLeft()
        {
            Vector3 home = new Vector3(20, 0, 20);
            foreach (ChestMimic.State state in System.Enum.GetValues(typeof(ChestMimic.State)))
            {
                var mimic = Spawn(2, home);
                yield return null;
                var spot = home + new Vector3(3, 0, 1);
                mimic.Restore(new ChestMimic.Snapshot { state = state, position = spot, rotation = Quaternion.Euler(0, 40, 0), home = home });
                yield return null;
                Assert.That(mimic.Current, Is.EqualTo(state), state.ToString());
                Assert.That(mimic.Home, Is.EqualTo(home));
                var back = mimic.Capture();
                Assert.That(back.state, Is.EqualTo(state));
                switch (state)
                {
                    case ChestMimic.State.Closed:
                    case ChestMimic.State.Alert:
                        Assert.That(mimic.chest.Opened, Is.False);
                        Assert.That(mimic.Alive, Is.True);
                        Assert.That(Flat(mimic.transform.position - spot).magnitude, Is.LessThan(.01f), "stands where it was left");
                        break;
                    case ChestMimic.State.Dead:
                    case ChestMimic.State.Opened:
                        Assert.That(mimic.chest.Opened, Is.True, "nothing left inside");
                        Assert.That(mimic.Alive, Is.False);
                        Assert.That(mimic.chest.Open(), Is.False);
                        break;
                }
                Object.Destroy(mimic.gameObject);
                yield return null;
            }

            // The plain chest path a world already uses: SetEmpty gives a spent mimic, ResetForOuting a fresh one.
            var reused = Spawn(1, home);
            yield return null;
            reused.chest.SetEmpty();
            Assert.That(reused.Current, Is.EqualTo(ChestMimic.State.Opened));
            reused.chest.ResetForOuting();
            Assert.That(reused.Current, Is.EqualTo(ChestMimic.State.Closed));
            Assert.That(reused.Alive && reused.chest.Available, Is.True);
            Object.Destroy(reused.gameObject);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
    }
}
#endif
