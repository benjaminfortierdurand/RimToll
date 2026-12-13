using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimToll.HarmonyPatches
{
	[HarmonyPatch(typeof(JobGiver_ExitMapBest), "TryFindGoodExitDest")]
	public static class Patch_JobGiver_ExitMapBest_TryFindGoodExitDest
	{
		public static void Postfix(Pawn __0, ref bool __result, ref IntVec3 __3)
		{
			if (__0 == null || !__0.Spawned) return;
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp == null) return;
			IntVec3 spot = comp.ExitFor(__0);
			if (!spot.IsValid) return;
			__3 = spot;
			__result = true;
		}
	}
}
