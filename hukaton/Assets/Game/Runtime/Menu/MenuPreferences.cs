using UnityEngine;

namespace Hakaton.Game
{
    internal static class MenuPreferences
    {
        const string Prefix = "deckwood.";

        // An existing preference store (including WebGL at the same URL) can still contain the original keys.
        const string PreviousPrefix = "lurk.";

        internal static float GetFloat(string key, float fallback) =>
            PlayerPrefs.HasKey(Prefix + key) ? PlayerPrefs.GetFloat(Prefix + key) : PlayerPrefs.GetFloat(PreviousPrefix + key, fallback);

        internal static int GetInt(string key, int fallback) =>
            PlayerPrefs.HasKey(Prefix + key) ? PlayerPrefs.GetInt(Prefix + key) : PlayerPrefs.GetInt(PreviousPrefix + key, fallback);

        internal static void SetFloat(string key, float value) => PlayerPrefs.SetFloat(Prefix + key, value);
        internal static void SetInt(string key, int value) => PlayerPrefs.SetInt(Prefix + key, value);

        internal static void DeleteKey(string key)
        {
            PlayerPrefs.DeleteKey(Prefix + key);
            PlayerPrefs.DeleteKey(PreviousPrefix + key);
        }
    }
}
