#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Hakaton.Backroom;
using Hakaton.Decks.Unity;
using Hakaton.Expeditions;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    public sealed class CardFaceTextPlayTests
    {
        [UnityTest]
        public IEnumerator ReplacingPrintedCopyUpdatesTheTableAndThePhysicalCard()
        {
            var root = new GameObject("Card faces", typeof(RectTransform), typeof(Canvas));
            root.SetActive(false);
            var config = Object.Instantiate(AssetDatabase.LoadAssetAtPath<DeckPrototypeConfig>("Assets/Game/Data/Cards.asset"));
            var fire = Object.Instantiate(config.Find("fire"));
            fire.faceText = (CardFaceLine[])fire.faceText.Clone();
            config.cards = new[] { fire };
            try
            {
                root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var tile = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Backroom/Prefabs/BrazierCard.prefab"),
                    root.transform).GetComponent<OfferCardView>();
                var ui = tile.face.GetComponentInChildren<CardFaceUI>(true);
                ui.catalogue = config;
                var physical = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Game/Prefabs/Cards/Thrown card.prefab"),
                    root.transform).GetComponentInChildren<CardView>(true);
                physical.catalogue = config;
                var back = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Decks/Art/Backs/DeckwoodCardBack.png");
                root.SetActive(true);
                tile.Deal(fire.artwork, true, 0);
                physical.Show(fire.artwork.texture, back);
                yield return null;
                yield return null;
                Assert.That(ui.lettering.labels[0].text, Is.EqualTo("ОГНЕННЫЙ ПЛЕВОК"));
                Assert.That(ui.visibility.alpha, Is.GreaterThan(0));

                fire.displayName = "Flame";
                fire.faceText[2].text = "Burns the target.";
                config.RefreshFaceText();
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Decks/Fonts/Pangolin Card.asset");
                Assert.That(font, Is.Not.Null);
                Assert.That(font.atlasTexture.mipmapCount, Is.GreaterThan(1), "The hand and table both minify the card lettering.");
                Assert.That(font.atlasTexture.filterMode, Is.EqualTo(FilterMode.Trilinear));
                foreach (var face in new[] { ui.lettering, physical.faceText })
                {
                    Assert.That(face.labels[0].text, Is.EqualTo("FLAME"));
                    Assert.That(face.labels[2].text, Is.EqualTo("Burns the target."));
                    foreach (var label in face.labels.Where(l => l.gameObject.activeSelf))
                    {
                        Assert.That(label.font, Is.SameAs(font));
                        Assert.That(label.fontSharedMaterial, Is.SameAs(font.material));
                    }
                }
                Assert.That(physical.levelFont, Is.SameAs(font));
                int letters = physical.faceText.labels.Where(label => label.gameObject.activeSelf)
                    .Sum(label => label.textInfo.characterInfo.Take(label.textInfo.characterCount).Count(c => c.isVisible));
                Assert.That(letters, Is.GreaterThan(0));
                Assert.That(physical.faceMesh.sharedMesh.vertexCount, Is.EqualTo(physical.cardQuad.vertexCount + letters * 4));

                fire.faceText[2].text = "Sets the target on fire and burns away the tangled overgrowth between you and the forest path.";
                config.RefreshFaceText();
                foreach (var face in new[] { ui.lettering, physical.faceText })
                {
                    var rules = face.labels[2];
                    rules.ForceMeshUpdate(true);
                    Assert.That(rules.fontSize, Is.LessThan(fire.faceText[2].fontSize));
                    Assert.That(rules.textInfo.characterCount, Is.EqualTo(rules.text.Length));
                    var area = rules.rectTransform.rect;
                    foreach (var glyph in rules.textInfo.characterInfo.Take(rules.textInfo.characterCount).Where(c => c.isVisible))
                    {
                        Assert.That(glyph.bottomLeft.x, Is.GreaterThanOrEqualTo(area.xMin));
                        Assert.That(glyph.bottomLeft.y, Is.GreaterThanOrEqualTo(area.yMin));
                        Assert.That(glyph.topRight.x, Is.LessThanOrEqualTo(area.xMax));
                        Assert.That(glyph.topRight.y, Is.LessThanOrEqualTo(area.yMax));
                    }
                }

                tile.Deal(fire.artwork, false, 0);
                physical.Show(back, back);
                yield return null;
                yield return null;
                Assert.That(ui.visibility.alpha, Is.Zero, "A blind offer must hide its lettering.");
                Assert.That(physical.faceMesh.sharedMesh, Is.SameAs(physical.cardQuad));
            }
            finally
            {
                Object.Destroy(root);
                Object.Destroy(config);
                Object.Destroy(fire);
            }
        }
    }
}
#endif
