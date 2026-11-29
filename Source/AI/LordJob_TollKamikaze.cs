using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimToll.AI
{
	public class LordJob_TollKamikaze : LordJob
	{
		public override StateGraph CreateGraph()
		{
			var graph = new StateGraph();
			graph.AddToil(new LordToil_TollKamikaze());
			return graph;
		}
	}

	public class LordToil_TollKamikaze : LordToil
	{
		public override void UpdateAllDuties()
		{
			for (int i = 0; i < lord.ownedPawns.Count; i++)
			{
				Pawn p = lord.ownedPawns[i];
				if (p.mindState != null) p.mindState.duty = new PawnDuty(RimTollDefOf.RimToll_KamikazeDuty);
			}
		}
	}
}
