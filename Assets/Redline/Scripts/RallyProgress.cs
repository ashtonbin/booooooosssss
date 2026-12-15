using UnityEngine;

namespace Redline
{
    /// <summary>Only clean tunnel finishes enter the garage history.</summary>
    public sealed class RallyProgress
    {
        readonly string prefix;
        string SelectionKey => prefix + "Vehicle";
        string UnlockKey(VehicleSpec vehicle) => prefix + "Unlock." + vehicle.Key;
        string BestKey(Course level, VehicleSpec vehicle, bool nightmare) => prefix + (nightmare ? "NightmarePB." : "PB.") + level + "." + vehicle.Key;
        public RallyProgress(string prefix = "Redline.Rally.") { this.prefix = prefix; }

        public bool Unlocked(VehicleSpec vehicle) =>
            vehicle.Index == 3 ? Completed(Course.Level4) :
            vehicle.Index == 0 || PlayerPrefs.GetInt(UnlockKey(vehicle), 0) == 1;

        // Older saves already contain the proof of a clean finish. Admin access
        // and temporary vehicle choices never write these records.
        bool Completed(Course level)
        {
            foreach (var vehicle in VehicleSpec.All)
                if (Best(level, vehicle) > 0) return true;
            return false;
        }

        public bool VoidUnlocked => Completed(Course.Level3);
        public bool NightmareUnlocked => Completed(Course.Level1) && Completed(Course.Level2)
            && Completed(Course.Level3) && Completed(Course.Level4);

        public VehicleSpec SavedVehicle()
        {
            string key = PlayerPrefs.GetString(SelectionKey, "");
            foreach (var vehicle in VehicleSpec.All)
                if (vehicle.Key == key && Unlocked(vehicle)) return vehicle;
            return VehicleSpec.All[0];
        }

        public void Remember(VehicleSpec vehicle)
        {
            if (!Unlocked(vehicle)) return;
            PlayerPrefs.SetString(SelectionKey, vehicle.Key);
            PlayerPrefs.Save();
        }

        public float Best(Course level, VehicleSpec vehicle, bool nightmare = false) => PlayerPrefs.GetFloat(BestKey(level, vehicle, nightmare), 0f);
        public static float Gold(Course level) => level == Course.Level4 ? 168 : level == Course.Level3 ? 101 : level == Course.Level2 ? 80 : 78;
        public static float Silver(Course level) => level == Course.Level4 ? 201 : level == Course.Level3 ? 112 : level == Course.Level2 ? 100 : 92;
        public static string Medal(Course level, float seconds) =>
            seconds <= 0 ? "" : seconds <= Gold(level) ? "Gold" : seconds <= Silver(level) ? "Silver" : "Bronze";

        public static void DrawMedal(Texture2D white, float x, float y, Course level, float seconds)
        {
            var metal = seconds <= Gold(level) ? new Color(1f, .8f, .32f) :
                seconds <= Silver(level) ? new Color(.8f, .85f, .91f) : new Color(.86f, .53f, .30f);
            var tint = GUI.color;
            GUI.color = new Color(.53f, .13f, .15f);
            GUI.DrawTexture(new Rect(x - 8, y - 17, 16, 14), white);
            GUI.color = new Color(.9f, .76f, .62f);
            GUI.DrawTexture(new Rect(x - 2, y - 17, 4, 9), white);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(x - 12, y - 9, 24, 24), white, ScaleMode.StretchToFill, true, 0, metal, 0, 12);
            GUI.DrawTexture(new Rect(x - 9, y - 6, 18, 18), white, ScaleMode.StretchToFill, true, 0, new Color(0, 0, 0, .25f), 2, 9);
            GUI.color = tint;
        }

        public string Finish(Course level, VehicleSpec vehicle, float seconds, bool assisted, bool nightmare = false)
        {
            if (assisted || level == Course.Circuit || (level == Course.Level4 && !VoidUnlocked)
                || (nightmare && !NightmareUnlocked) || !Unlocked(vehicle) || !(seconds > 0) || float.IsInfinity(seconds))
                return "Practice run  /  No progress saved";
            float best = Best(level, vehicle, nightmare);
            bool improved = best <= 0 || seconds < best;
            if (improved) PlayerPrefs.SetFloat(BestKey(level, vehicle, nightmare), seconds);
            if (level == Course.Level4) { PlayerPrefs.Save(); return ""; }
            string result = Medal(level, seconds) + (improved ? "  /  New personal best" : "  /  Best " + RallyStage.TimeString(best));
            VehicleSpec reward = level == Course.Level2 ? VehicleSpec.All[1] : level == Course.Level3 ? VehicleSpec.All[2] : null;
            if (!nightmare && reward != null && !Unlocked(reward))
            {
                PlayerPrefs.SetInt(UnlockKey(reward), 1);
                result += "  /  " + reward.Name + " unlocked";
            }
            PlayerPrefs.Save();
            return result;
        }
    }
}
