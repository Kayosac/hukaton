using System;
using TMPro;
using UnityEngine;

namespace Hakaton.Computer
{
    /// <summary>A one-pixel border on the PC's bitmap type, using the same glyph atlas as the face.</summary>
    [ExecuteAlways, RequireComponent(typeof(TextMeshProUGUI))]
    public sealed class PcAdOutline : MonoBehaviour
    {
        public Color ink = Color.black;
        TextMeshProUGUI label;

        void OnEnable()
        {
            label = GetComponent<TextMeshProUGUI>();
            label.OnPreRenderText += Outline;
            label.SetVerticesDirty();
        }

        void OnDisable()
        {
            if (!label) return;
            label.OnPreRenderText -= Outline;
            label.SetVerticesDirty();
        }

        void OnValidate() { if (label) label.SetVerticesDirty(); }

        public void SetInk(Color value)
        {
            if (ink == value) return;
            ink = value;
            if (label) label.SetVerticesDirty();
        }

        void Outline(TMP_TextInfo text)
        {
            if (ink.a <= 0) return;
            for (int m = 0; m < text.materialCount; m++)
            {
                ref TMP_MeshInfo mesh = ref text.meshInfo[m];
                int count = mesh.vertexCount;
                int total = count * 9;
                if (count == 0 || total > 65532) continue;
                if (mesh.vertices.Length < total) mesh.ResizeMeshInfo(total / 4);

                // Keep the original ink on top. All eight neighbours sit on whole screen pixels.
                int face = 8 * count;
                Array.Copy(mesh.vertices, 0, mesh.vertices, face, count);
                Array.Copy(mesh.colors32, 0, mesh.colors32, face, count);
                int layer = 0;
                Color32 tint = ink;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        if (x == 0 && y == 0) continue;
                        int start = layer++ * count;
                        var offset = new Vector3(x, y);
                        for (int i = 0; i < count; i++)
                        {
                            mesh.vertices[start + i] = mesh.vertices[face + i] + offset;
                            var color = tint;
                            color.a = (byte)(tint.a * mesh.colors32[face + i].a / 255);
                            mesh.colors32[start + i] = color;
                        }
                    }
                for (int copy = 1; copy <= 8; copy++)
                {
                    Array.Copy(mesh.uvs0, 0, mesh.uvs0, count * copy, count);
                    Array.Copy(mesh.uvs2, 0, mesh.uvs2, count * copy, count);
                }
                mesh.vertexCount = total;
                mesh.ClearUnusedVertices();
            }
        }
    }
}
