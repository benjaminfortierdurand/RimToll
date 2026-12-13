using HarmonyLib;
using RimWorld;
using Verse;

namespace RimToll.HarmonyPatches
{
	public static class TollEntry
	{
		public static void Set(IncidentParms parms, bool enabled)
		{
			if (!enabled || parms == null || parms.spawnCenter.IsValid) return;
			if (!(parms.target is Map map) || !map.IsPlayerHome) return;
			if (TollUtility.TryFindRoadEntry(map, out IntVec3 entry)) parms.spawnCenter = entry;
		}
	}

	[HarmonyPatch(typeof(IncidentWorker_TravelerGroup), "TryExecuteWorker")]
	public static class Patch_TravelerGroup_TryExecuteWorker
	{
		public static void Prefix(IncidentParms parms)
		{
			TollEntry.Set(parms, RimTollMod.Settings?.tollTravelers ?? true);
		}
	}

	[HarmonyPatch(typeof(IncidentWorker_VisitorGroup), "TryExecuteWorker")]
	public static class Patch_VisitorGroup_TryExecuteWorker
	{
		public static void Prefix(IncidentParms parms)
		{
			TollEntry.Set(parms, RimTollMod.Settings?.tollVisitors ?? true);
		}
	}

	[HarmonyPatch(typeof(IncidentWorker_TraderCaravanArrival), "TryExecuteWorker")]
	public static class Patch_TraderCaravan_TryExecuteWorker
	{
		public static void Prefix(IncidentParms parms)
		{
			TollEntry.Set(parms, RimTollMod.Settings?.tollTraders ?? true);
		}
	}
}
