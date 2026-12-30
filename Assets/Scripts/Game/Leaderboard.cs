using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Radian
{
    [Serializable]
    public sealed class ScoreEntry { public string id, name, mode, date; public int score, floors; }

    /// <summary>Local high scores, kept as JSON in the per-user data folder.</summary>
    public static class Leaderboard
    {
        [Serializable] sealed class Store { public List<ScoreEntry> entries = new List<ScoreEntry>(); }
        const int Capacity = 100;
        static Store store;
        /// <summary>Set by the automated check so its scores stay out of the real board.</summary>
        public static string Folder;
        static string FilePath => Path.Combine(Folder ?? Application.persistentDataPath, "leaderboard.json");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => store = null;

        static Store Data
        {
            get
            {
                if (store != null) return store;
                try { if (File.Exists(FilePath)) store = JsonUtility.FromJson<Store>(File.ReadAllText(FilePath)); }
                catch (Exception e)
                {
                    Debug.LogWarning("Leaderboard unreadable, keeping a copy and starting fresh: " + e.Message);
                    try { File.Copy(FilePath, FilePath + ".bad", true); } catch (IOException) { }
                }
                return store ??= new Store();
            }
        }

        public static IEnumerable<ScoreEntry> Top(int n) => Data.entries.Take(n);
        public static int Best => Data.entries.Count > 0 ? Data.entries[0].score : 0;

        /// <summary>Place on the board from 1, or 0 if the score didn't make it.</summary>
        public static int Rank(string id) => Data.entries.FindIndex(e => e.id == id) + 1;

        public static string Add(string name, int score, int floors, ModeSpec mode)
        {
            var e = new ScoreEntry { id = Guid.NewGuid().ToString("N"), name = name, score = score, floors = floors, mode = mode.Label, date = DateTime.Now.ToString("yyyy-MM-dd") };
            Data.entries.Add(e);
            store.entries = store.entries.OrderByDescending(x => x.score).Take(Capacity).ToList();
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(store, true));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch (IOException ex) { Debug.LogWarning("Could not save leaderboard: " + ex.Message); }
            return e.id;
        }
    }
}
