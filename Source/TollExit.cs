using Verse;

namespace RimToll
{
	public class TollExit : IExposable
	{
		public Pawn pawn;
		public Building booth;
		public int route;

		public void ExposeData()
		{
			Scribe_References.Look(ref pawn, "pawn");
			Scribe_References.Look(ref booth, "booth");
			Scribe_Values.Look(ref route, "route");
		}
	}
}
