using RimWorld;
using Verse;

namespace RimToll
{
	public class TollLevy : IExposable
	{
		public const int PayFull = 0;
		public const int PayHalf = 1;
		public const int Refuse = 2;

		public Faction faction;
		public Map map;
		public int amount;
		public int collected;
		public int deadlineTick;

		public int Half => amount / 2;

		public void ExposeData()
		{
			Scribe_References.Look(ref faction, "faction");
			Scribe_References.Look(ref map, "map");
			Scribe_Values.Look(ref amount, "amount");
			Scribe_Values.Look(ref collected, "collected");
			Scribe_Values.Look(ref deadlineTick, "deadlineTick");
		}
	}
}
