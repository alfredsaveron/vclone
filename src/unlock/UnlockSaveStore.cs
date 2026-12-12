using System;
using System.IO;
using VClone.Core;

namespace VClone.Unlock
{
    public sealed class UnlockSaveStore
    {
        private readonly string _savePath;

        public bool MichaelUnlocked { get; set; }
        public bool TrevorUnlocked { get; set; }
        public bool MichaelMissionActive { get; set; }
        public bool TrevorMissionActive { get; set; }

        public UnlockSaveStore()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VClone"
            );
            Directory.CreateDirectory(dir);
            _savePath = Path.Combine(dir, "save.ini");
            Load();
        }

        public bool IsUnlocked(PlayableCharacter character)
        {
            switch (character)
            {
                case PlayableCharacter.Franklin:
                    return true;
                case PlayableCharacter.Michael:
                    return MichaelUnlocked;
                case PlayableCharacter.Trevor:
                    return TrevorUnlocked;
                default:
                    return false;
            }
        }

        public bool IsMissionActive(PlayableCharacter character)
        {
            switch (character)
            {
                case PlayableCharacter.Michael:
                    return MichaelMissionActive && !MichaelUnlocked;
                case PlayableCharacter.Trevor:
                    return TrevorMissionActive && !TrevorUnlocked;
                default:
                    return false;
            }
        }

        public void SetMissionActive(PlayableCharacter character)
        {
            if (character == PlayableCharacter.Michael)
                MichaelMissionActive = true;
            else if (character == PlayableCharacter.Trevor)
                TrevorMissionActive = true;

            Save();
        }

        public void MarkUnlocked(PlayableCharacter character)
        {
            if (character == PlayableCharacter.Michael)
            {
                MichaelUnlocked = true;
                MichaelMissionActive = false;
            }
            else if (character == PlayableCharacter.Trevor)
            {
                TrevorUnlocked = true;
                TrevorMissionActive = false;
            }

            Save();
        }

        private void Load()
        {
            if (!File.Exists(_savePath))
                return;

            try
            {
                foreach (string rawLine in File.ReadAllLines(_savePath))
                {
                    int sep = rawLine.IndexOf('=');
                    if (sep <= 0)
                        continue;

                    string key = rawLine.Substring(0, sep).Trim();
                    bool val = string.Equals(rawLine.Substring(sep + 1).Trim(), "true", StringComparison.OrdinalIgnoreCase);

                    if (key == "MichaelUnlocked") MichaelUnlocked = val;
                    else if (key == "TrevorUnlocked") TrevorUnlocked = val;
                    else if (key == "MichaelMissionActive") MichaelMissionActive = val;
                    else if (key == "TrevorMissionActive") TrevorMissionActive = val;
                }
            }
            catch
            {
            }
        }

        private void Save()
        {
            try
            {
                string[] lines =
                {
                    $"MichaelUnlocked={MichaelUnlocked}",
                    $"TrevorUnlocked={TrevorUnlocked}",
                    $"MichaelMissionActive={MichaelMissionActive}",
                    $"TrevorMissionActive={TrevorMissionActive}"
                };
                File.WriteAllLines(_savePath, lines);
            }
            catch
            {
            }
        }
    }
}
