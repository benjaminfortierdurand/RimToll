using RimWorld;
using Verse;
using Verse.AI;

namespace RimToll.AI
{
	public class JobGiver_Kamikaze : ThinkNode_JobGiver
	{
		protected override Job TryGiveJob(Pawn pawn)
		{
			Map map = pawn.Map;
			if (map == null) return null;
			Pawn best = null;
			int bestDist = int.MaxValue;
			foreach (Pawn p in map.mapPawns.FreeColonistsSpawned)
			{
				if (p.Dead || p.Downed) continue;
				int dist = p.Position.DistanceToSquared(pawn.Position);
				if (dist >= bestDist) continue;
				if (!pawn.CanReach(p, PathEndMode.Touch, Danger.Deadly)) continue;
				best = p;
				bestDist = dist;
			}
			if (best == null) return null;
			Job job = JobMaker.MakeJob(RimTollDefOf.RimToll_Kamikaze, best);
			job.locomotionUrgency = LocomotionUrgency.Sprint;
			job.expiryInterval = 180;
			job.checkOverrideOnExpire = true;
			return job;
		}
	}
}
