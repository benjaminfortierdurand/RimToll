using RimWorld;
using Verse;

namespace RimToll
{
	public class TollWanted : IExposable
	{
		public const int Pending = 0;
		public const int Arrived = 1;

		public Pawn pawn;
		public Faction issuer;
		public Map map;
		public Building post;
		public string name;
		public int bounty;
		public bool deserters;
		public bool warhead;
		public int state;
		public int arriveTick;
		public int expireTick;
		public int strikeTick = -1;

		public bool OnRoad => state == Arrived && pawn != null && pawn.Spawned && !pawn.Dead && pawn.Map == map;

		public void ExposeData()
		{
			Scribe_References.Look(ref pawn, "pawn");
			Scribe_References.Look(ref issuer, "issuer");
			Scribe_References.Look(ref map, "map");
			Scribe_References.Look(ref post, "post");
			Scribe_Values.Look(ref name, "name");
			Scribe_Values.Look(ref bounty, "bounty");
			Scribe_Values.Look(ref state, "state");
			Scribe_Values.Look(ref arriveTick, "arriveTick");
			Scribe_Values.Look(ref expireTick, "expireTick");
			Scribe_Values.Look(ref deserters, "deserters");
			Scribe_Values.Look(ref warhead, "warhead");
			Scribe_Values.Look(ref strikeTick, "strikeTick", -1);
		}
	}
}
