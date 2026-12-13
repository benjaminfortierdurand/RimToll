using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimToll.HarmonyPatches
{
	[HarmonyPatch]
	public static class Patch_MarketShoppers_Send
	{
		private const string ShoppersType = "RimMarket.Market.MarketShoppers";

		public static Map sending;

		public static Type Shoppers => GenTypes.GetTypeInAnyAssembly(ShoppersType);

		public static MethodInfo SendMethod
		{
			get
			{
				Type type = Shoppers;
				if (type == null) return null;
				foreach (MethodInfo m in AccessTools.GetDeclaredMethods(type))
				{
					if (m.Name != "Send" || !m.IsStatic) continue;
					ParameterInfo[] ps = m.GetParameters();
					if (ps.Length > 0 && ps[0].ParameterType == typeof(Map)) return m;
				}
				return null;
			}
		}

		public static bool Prepare()
		{
			return SendMethod != null;
		}

		public static MethodBase TargetMethod()
		{
			return SendMethod;
		}

		public static void Prefix(Map __0)
		{
			sending = null;
			if (__0 == null || !__0.IsPlayerHome) return;
			if (!(RimTollMod.Settings?.tollShoppers ?? true)) return;
			sending = __0;
		}

		public static Exception Finalizer(Exception __exception)
		{
			sending = null;
			return __exception;
		}
	}

	[HarmonyPatch(typeof(RCellFinder), nameof(RCellFinder.TryFindRandomPawnEntryCell),
		new[] { typeof(IntVec3), typeof(Map), typeof(float), typeof(bool), typeof(Predicate<IntVec3>) },
		new[] { ArgumentType.Out, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal })]
	public static class Patch_RCellFinder_TryFindRandomPawnEntryCell
	{
		public static bool Prepare()
		{
			return Patch_MarketShoppers_Send.SendMethod != null;
		}

		public static void Postfix(ref bool __result, ref IntVec3 __0, Map __1, Predicate<IntVec3> __4)
		{
			Map map = Patch_MarketShoppers_Send.sending;
			if (map == null || map != __1) return;
			if (!TollUtility.TryFindRoadEntry(map, out IntVec3 entry, __4)) return;
			__0 = entry;
			__result = true;
		}
	}
}
