using HarmonyLib;
using RimWorld;
using Verse;

namespace RimToll.HarmonyPatches
{
	[HarmonyPatch(typeof(IncidentWorker_TravelerGroup), "TryExecuteWorker")]
	public static class Patch_TravelerGroup_TryExecuteWorker
	{
		public static void Prefix(IncidentParms parms)
		{
			if (parms == null || parms.spawnCenter.IsValid) return;
			if (!(parms.target is Map map) || !map.IsPlayerHome) return;
			RimTollSettings s = RimTollMod.Settings;
			if (s != null && !s.tollTravelers) return;
			if (TollUtility.TryFindRoadEntry(map, out IntVec3 entry)) parms.spawnCenter = entry;
		}
	}
}
