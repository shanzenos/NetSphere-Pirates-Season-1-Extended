using System.IO;
using Netsphere.Game.GameRules;

// ReSharper disable once CheckNamespace
namespace Netsphere.Game.CustomModes
{
    // Briefing that also sends the mode's own settings to the client
    // The extra data gets added onto the end of the normal briefing, a regular client will just ignore it

    // The plugin reads it from the end of the packet: mode data, then the mode's id tag, then the size of the extra data
    internal abstract class TrailerBriefing : Briefing
    {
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
        }
    }
}
