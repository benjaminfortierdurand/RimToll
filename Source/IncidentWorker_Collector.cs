using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimToll
{
	public class IncidentWorker_Collector : IncidentWorker
	{
		public const int MinCollected = 400;
		public const float Share = 0.2f;
		public const int MaxAmount = 1000;
		public const int AnswerTicks = 2 * 60000;

		protected override bool CanFireNowSub(IncidentParms parms)
		{
			if (!(parms.target is Map map)) return false;
			if (RimTollMod.Settings != null && !RimTollMod.Settings.collectorEvent) return false;
			if (!TollUtility.AnyActiveBooth(map)) return false;
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp == null || comp.Levy != null || comp.CollectedSinceLevy < MinCollected) return false;
			return FindCollector() != null;
		}

		protected override bool TryExecuteWorker(IncidentParms parms)
		{
			if (!(parms.target is Map map)) return false;
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp == null || comp.Levy != null) return false;
			Faction faction = FindCollector();
			if (faction == null) return false;
			int since = comp.CollectedSinceLevy;
			int amount = Mathf.Clamp(5 * Mathf.RoundToInt(since * Share / 5f), 20, MaxAmount);
			comp.DemandLevy(new TollLevy
			{
				faction = faction,
				map = map,
				amount = amount,
				collected = since,
				deadlineTick = Find.TickManager.TicksGame + AnswerTicks,
			});
			return true;
		}

		private static Faction FindCollector()
		{
			var candidates = new List<Faction>();
			foreach (Faction f in Find.FactionManager.AllFactionsVisible)
			{
				if (f.IsPlayer || f.defeated || f.Hidden) continue;
				if (f.HostileTo(Faction.OfPlayer)) continue;
				if (!f.def.humanlikeFaction) continue;
				candidates.Add(f);
			}
			return candidates.Count == 0 ? null : candidates.RandomElement();
		}
	}
}
