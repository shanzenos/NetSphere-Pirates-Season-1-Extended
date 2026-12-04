using System.IO;
using System.Linq;
using Netsphere.Game.GameRules;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes
{
    // Briefing that also sends the mode's own settings to the client
    // The extra data gets added onto the end of the normal briefing, a regular client will just ignore it

    // The plugin reads it from the end of the packet: mode data, then the mode's id tag, then the size of the extra data
    // Swap back to the player's real loadout after a match or leaving a room
    internal abstract class TrailerBriefing : Briefing
    {
        private const uint LoadoutMagic = 0x314F4C53; //SLO1
        protected TrailerBriefing(GameRuleBase gameRule)
            : base(gameRule)
        { }

        // Id for the gamemode has to match what's in the plugin dll, otherwise it's ignored
        protected abstract uint TrailerMagic { get; }

        // Writes the gamemode's data (like weapon tiers for gun game)
        protected abstract void WriteTrailer(BinaryWriter w);

        protected override void WriteData(BinaryWriter w, bool isResult)
        {
            base.WriteData(w, isResult);

            var start = w.BaseStream.Position;
            WriteTrailer(w);
            w.Write(TrailerMagic);
            w.Write((uint)(w.BaseStream.Position - start + 4)); // Size of the mode data + id tag + this size value

            WriteLoadouts(w);
        }

        //Backup each player's REAL loadout (weapon,skills) and send to the client
        private void WriteLoadouts(BinaryWriter w)
        {
            var plrs = GameRule.Room.TeamManager.Players
                .Where(plr => plr.CharacterManager.CurrentCharacter != null)
                .ToArray();

            var start = w.BaseStream.Position;
            w.Write((uint)plrs.Length);
            foreach (var plr in plrs)
            {
                var @char = plr.CharacterManager.CurrentCharacter;
                var weapons = @char.Weapons.GetItems();
                w.Write(plr.Account.Id);
                for (var i = 0; i < 3; ++i)
                    w.Write(i < weapons.Count ? (uint)(weapons[i]?.ItemNumber ?? 0) : 0u);
                w.Write((uint)(@char.Skills.GetItem(SkillSlot.Skill)?.ItemNumber ?? 0));
            }
            w.Write(LoadoutMagic);
            w.Write((uint)(w.BaseStream.Position - start + 4));
        }
    }
}
