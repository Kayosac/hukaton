using Hakaton.Feel;
using Hakaton.Trading.Unity;
using UnityEditor;
using UnityEngine;

namespace Hakaton.ShopArt.Editor
{
    /// <summary>
    /// Hangs the cloth curtain (<see cref="BackroomCurtain"/>) in the backroom doorway prefab, in place of the two
    /// tied-back picture halves: the cloth texture, its material, the sounds and the collider that stops the player
    /// while the curtain is locked. Safe to run again.
    /// </summary>
    static class BackroomCurtainSetup
    {
        const string PrefabPath = "Assets/ShopArt/Prefabs/Furniture/SA_CurtainedDoorway.prefab";
        const string TexturePath = "Assets/ShopArt/Textures/T_CurtainPanel.png";
        const string SourceMaterialPath = "Assets/ShopArt/Materials/M_CurtainedDoorway_Cutout.mat";
        const string MaterialPath = "Assets/ShopArt/Materials/M_CurtainPanel.mat";
        const string CueTemplatePath = "Assets/Audio/Cues/door_close.asset";

        [MenuItem("Hakaton/Shop/Hang the backroom curtain")]
        public static string Run()
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
            if (importer == null) return "FAILED no texture " + TexturePath;
            importer.textureType = TextureImporterType.Default;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!material)
            {
                material = new Material(AssetDatabase.LoadAssetAtPath<Material>(SourceMaterialPath));
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            material.name = "M_CurtainPanel";
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            if (material.HasProperty("_BaseMap")) material.SetTextureScale("_BaseMap", Vector2.one);
            if (material.HasProperty("_BaseMap")) material.SetTextureOffset("_BaseMap", Vector2.zero);
            EditorUtility.SetDirty(material);

            var open = Cue("curtain_open", .5f);
            var invite = Cue("curtain_open_slow", .6f);
            var close = Cue("curtain_close", .42f);

            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                foreach (var name in new[] { "Curtain_Left", "Curtain_Right" })
                {
                    var old = root.transform.Find(name);
                    if (old) old.gameObject.SetActive(false);
                }
                var curtain = root.GetComponent<BackroomCurtain>();
                if (!curtain) curtain = root.AddComponent<BackroomCurtain>();
                curtain.cloth = material;
                curtain.openCue = open;
                curtain.inviteCue = invite;
                curtain.closeCue = close;
                var block = root.transform.Find("Curtain_Block");
                if (!block)
                {
                    block = new GameObject("Curtain_Block").transform;
                    block.SetParent(root.transform, false);
                }
                var box = block.GetComponent<BoxCollider>();
                if (!box) box = block.gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0, 1.05f, .07f);
                box.size = new Vector3(.94f, 2.1f, .16f);
                box.enabled = false;
                curtain.blocker = box;
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            return "hung";
        }

        static SfxCue Cue(string name, float volume)
        {
            string path = "Assets/Audio/Cues/" + name + ".asset";
            var cue = AssetDatabase.LoadAssetAtPath<SfxCue>(path);
            if (!cue)
            {
                cue = Object.Instantiate(AssetDatabase.LoadAssetAtPath<SfxCue>(CueTemplatePath));
                AssetDatabase.CreateAsset(cue, path);
            }
            cue.clips = new[] { AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Sfx/shop/" + name + ".wav") };
            cue.volume = volume;
            cue.pitch = new Vector2(.96f, 1.04f);
            cue.spatialBlend = 0;
            EditorUtility.SetDirty(cue);
            return cue;
        }
    }
}
