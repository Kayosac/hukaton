using I2.Loc;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Hakaton.Localization
{
    /// <summary>
    /// Tests compare Russian texts, and the language the player chose is saved in PlayerPrefs: for every test run the
    /// language is set to Russian (the source) and the saved choice is put back when the run ends, also after the play
    /// mode domain reloads (kept in <see cref="SessionState"/>).
    /// </summary>
    [InitializeOnLoad]
    static class TestRunLanguage
    {
        const string SavedKey = "Hakaton.Localization.TestRunLanguage.Saved";
        const string PrefsKey = "I2 Language";
        const string NothingSaved = "\u0000none";

        static TestRunLanguage()
        {
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            api.RegisterCallbacks(new Callbacks());
        }

        sealed class Callbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun)
            {
                if (string.IsNullOrEmpty(SessionState.GetString(SavedKey, "")))
                    SessionState.SetString(SavedKey, PlayerPrefs.HasKey(PrefsKey) ? PlayerPrefs.GetString(PrefsKey) : NothingSaved);
                PlayerPrefs.SetString(PrefsKey, "Russian");
                PlayerPrefs.Save();
                if (LocalizationManager.HasLanguage("Russian")) LocalizationManager.CurrentLanguage = "Russian";
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                string saved = SessionState.GetString(SavedKey, "");
                if (string.IsNullOrEmpty(saved)) return;
                SessionState.EraseString(SavedKey);
                if (saved == NothingSaved) PlayerPrefs.DeleteKey(PrefsKey);
                else
                {
                    if (LocalizationManager.HasLanguage(saved)) LocalizationManager.CurrentLanguage = saved;
                    PlayerPrefs.SetString(PrefsKey, saved);
                }
                PlayerPrefs.Save();
            }

            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }
        }
    }
}
