using System.Collections.Generic;
using Hakaton.Decks.Unity;
using UnityEngine;

namespace Hakaton.Expeditions
{
    /// <summary>Draws the live TMP glyphs in the physical card's own draw call, so a flip, fade or overlapping hand
    /// uses precisely the card's depth and sorting. UV1 carries the TMP atlas coordinates and font selection.</summary>
    static class CardFaceMesh
    {
        public static void Write(Mesh result, Mesh quad, CardFaceLabels layout)
        {
            var positions = new List<Vector3>();
            var uv = new List<Vector2>();
            var glyphs = new List<Vector3>();
            var indices = new List<int>();
            quad.GetVertices(positions);
            quad.GetUVs(0, uv);
            quad.GetTriangles(indices, 0);
            for (int i = 0; i < positions.Count; i++) glyphs.Add(Vector3.zero);

            foreach (var label in layout.labels)
            {
                if (!label.gameObject.activeSelf || string.IsNullOrEmpty(label.text)) continue;
                label.ForceMeshUpdate(true);
                var info = label.textInfo;
                var centre = label.rectTransform.anchoredPosition;
                float font = label.font == layout.titleFont ? 1 : 2;
                for (int i = 0; i < info.characterCount; i++)
                {
                    var character = info.characterInfo[i];
                    if (!character.isVisible) continue;
                    var part = info.meshInfo[character.materialReferenceIndex];
                    int first = positions.Count;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        int v = character.vertexIndex + corner;
                        var point = part.vertices[v];
                        var cardUV = new Vector2((centre.x + point.x) / CardFaceLabels.Width,
                            1 + (centre.y + point.y) / CardFaceLabels.Height);
                        positions.Add(new Vector3(cardUV.x - .5f, cardUV.y - .5f, 0));
                        uv.Add(cardUV);
                        var atlas = part.uvs0[v];
                        glyphs.Add(new Vector3(atlas.x, atlas.y, font));
                    }
                    indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                    indices.Add(first + 2); indices.Add(first + 3); indices.Add(first);
                }
            }
            result.Clear();
            result.SetVertices(positions);
            result.SetUVs(0, uv);
            result.SetUVs(1, glyphs);
            result.SetTriangles(indices, 0);
        }
    }
}
