using System.Drawing;
using GTA;

namespace VClone.Core
{
    public enum PlayableCharacter
    {
        None,
        Franklin,
        Michael,
        Trevor
    }

    public sealed class CharacterTheme
    {
        public PlayableCharacter Character { get; }
        public Color PrimaryColor { get; }
        public Color WarmColor { get; }
        public Color RimColor { get; }
        public Color TintColor { get; }
        public BlipColor BlipColor { get; }
        public string PhoneSoundSet { get; }
        public string Tag { get; }

        private CharacterTheme(
            PlayableCharacter character,
            Color primary,
            Color warm,
            BlipColor blipColor,
            string phoneSoundSet,
            string tag)
        {
            Character = character;
            PrimaryColor = primary;
            WarmColor = warm;
            RimColor = Color.FromArgb(115, primary.R, primary.G, primary.B);
            TintColor = Color.FromArgb(48, primary.R, primary.G, primary.B);
            BlipColor = blipColor;
            PhoneSoundSet = phoneSoundSet;
            Tag = tag;
        }

        public static readonly CharacterTheme Franklin = new CharacterTheme(
            PlayableCharacter.Franklin,
            Color.FromArgb(255, 92, 214, 122),
            Color.FromArgb(245, 178, 238, 192),
            BlipColor.Franklin,
            "Phone_SoundSet_Franklin",
            "franklin"
        );

        public static readonly CharacterTheme Michael = new CharacterTheme(
            PlayableCharacter.Michael,
            Color.FromArgb(255, 101, 180, 212),
            Color.FromArgb(245, 182, 224, 240),
            BlipColor.Michael,
            "Phone_SoundSet_Michael",
            "michael"
        );

        public static readonly CharacterTheme Trevor = new CharacterTheme(
            PlayableCharacter.Trevor,
            Color.FromArgb(255, 255, 163, 87),
            Color.FromArgb(245, 255, 216, 178),
            BlipColor.Trevor,
            "Phone_SoundSet_Trevor",
            "trevor"
        );

        public static PlayableCharacter Identify(Ped ped)
        {
            if (ped == null || !ped.Exists() || !ped.IsAlive)
                return PlayableCharacter.None;

            int hash = ped.Model.Hash;
            if (hash == unchecked((int)PedHash.Franklin))
                return PlayableCharacter.Franklin;
            if (hash == unchecked((int)PedHash.Michael))
                return PlayableCharacter.Michael;
            if (hash == unchecked((int)PedHash.Trevor))
                return PlayableCharacter.Trevor;

            return PlayableCharacter.None;
        }

        public static CharacterTheme For(PlayableCharacter character)
        {
            switch (character)
            {
                case PlayableCharacter.Michael:
                    return Michael;
                case PlayableCharacter.Trevor:
                    return Trevor;
                default:
                    return Franklin;
            }
        }
    }
}
