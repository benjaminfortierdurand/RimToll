using System.Collections.Generic;
using RimToll.Buildings;
using RimWorld;
using Verse;

namespace RimToll
{
	public class Alert_TollPostNoBarrier : Alert
	{
		private readonly List<Thing> posts = new List<Thing>();

		public Alert_TollPostNoBarrier()
		{
			defaultLabel = "RimToll.AlertNoBarrier".Translate();
			defaultExplanation = "RimToll.AlertNoBarrierDesc".Translate((int)Building_TollLogBarrier.LinkRange);
			defaultPriority = AlertPriority.Medium;
		}

		public override AlertReport GetReport()
		{
			posts.Clear();
			List<Map> maps = Find.Maps;
			for (int i = 0; i < maps.Count; i++)
			{
				List<Thing> booths = maps[i].listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
				for (int j = 0; j < booths.Count; j++)
				{
					if (booths[j] is Building_TollBooth booth && booth.Spawned && booth.SwitchedOn && !booth.HasBarrier) posts.Add(booth);
				}
			}
			return AlertReport.CulpritsAre(posts);
		}
	}
}
