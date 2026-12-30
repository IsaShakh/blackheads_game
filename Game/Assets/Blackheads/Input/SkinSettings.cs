using System;
using System.IO;
using UnityEngine;

namespace Blackheads.Gestures
{
    [Serializable]
    public struct SkinSettings
    {
        public const int CurrentVersion = 1;
        public int Version;
        public float Density, Size, Depth, Hardness, Elasticity, Oil, Tone;

        public static SkinSettings Default => new()
        {
            Version = CurrentVersion, Density = .5f, Size = .5f, Depth = .5f,
            Hardness = .5f, Elasticity = .5f, Oil = .5f, Tone = .5f
        };

        static bool Unit(float value) => value >= 0 && value <= 1;
        public bool Valid => Version == CurrentVersion && Unit(Density) && Unit(Size) &&
            Unit(Depth) && Unit(Hardness) && Unit(Elasticity) && Unit(Oil) && Unit(Tone);
    }

    // Only preferences cross launches. A missing v1 field must not deserialize as a valid zero.
    [Serializable]
    internal sealed class SkinPreferences
    {
        public int Version;
        public float Density = -1, Size = -1, Depth = -1, Hardness = -1, Elasticity = -1, Oil = -1, Tone = -1;
        public bool Mute, DisableHaptics;

        public SkinSettings Settings => new()
        {
            Version = Version, Density = Density, Size = Size, Depth = Depth,
            Hardness = Hardness, Elasticity = Elasticity, Oil = Oil, Tone = Tone
        };

        const string Name = "skin-settings.json";

        internal static SkinPreferences Load(string directory)
        {
            try
            {
                var file = new FileInfo(Path.Combine(directory, Name));
                if (!file.Exists || file.Length > 16384) return null;
                string json = File.ReadAllText(file.FullName).Trim();
                if (json.Length < 2 || json[0] != '{' || json[^1] != '}') return null;
                var stored = new SkinPreferences();
                JsonUtility.FromJsonOverwrite(json, stored);
                return stored.Settings.Valid ? stored : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        internal static bool Save(string directory, SkinSettings s, bool sound, bool haptics)
        {
            if (!s.Valid) return false;
            var stored = new SkinPreferences
            {
                Version = s.Version, Density = s.Density, Size = s.Size, Depth = s.Depth,
                Hardness = s.Hardness, Elasticity = s.Elasticity, Oil = s.Oil, Tone = s.Tone,
                Mute = !sound, DisableHaptics = !haptics
            };
            try
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, Name);
                var temp = path + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(stored));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }
    }
}
