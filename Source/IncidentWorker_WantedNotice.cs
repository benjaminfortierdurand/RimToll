using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace RimToll
{
	public class IncidentWorker_WantedNotice : IncidentWorker
	{
		public const int ValidDays = 4;
		public const float WarheadWealth = 250000f;
		private const int MaxDeserters = 5;

		private const string MedievalOverhaul = "DankPyon.Medieval.Overhaul";

		public static bool ForceDeserters;
		public static bool ForceWarhead;

		private static PropertyInfo worldTechLevel;
		private static bool worldTechLooked;

		public static bool WarheadFits()
		{
			if (ModsConfig.IsActive(MedievalOverhaul)) return false;
			if (Faction.OfPlayer.def.techLevel == TechLevel.Medieval) return false;
			return WorldTech() >= TechLevel.Industrial;
		}

		private static TechLevel WorldTech()
		{
			if (!worldTechLooked)
			{
				worldTechLooked = true;
				System.Type type = AccessTools.TypeByName("WorldTechLevel.WorldTechLevel");
				if (type != null) worldTechLevel = type.GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
			}
			if (worldTechLevel == null) return TechLevel.Archotech;
			try
			{
				return (TechLevel)worldTechLevel.GetValue(null);
			}
			catch (System.Exception)
			{
				return TechLevel.Archotech;
			}
		}

		protected override bool CanFireNowSub(IncidentParms parms)
		{
			if (!(parms.target is Map map)) return false;
			RimTollSettings s = RimTollMod.Settings;
			if (s != null && (!s.wantedEvent || !s.tollTravelers || s.AutoIndex > 0)) return false;
			if (!TollUtility.AnyActiveBooth(map)) return false;
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp == null || comp.Wanted != null) return false;
			return Candidates().Count >= 2 || EmpireCanAsk();
		}

		protected override bool TryExecuteWorker(IncidentParms parms)
		{
			if (!(parms.target is Map map)) return false;
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp == null || comp.Wanted != null) return false;
			List<Faction> factions = Candidates();
			bool empire = EmpireCanAsk();
			bool deserters = empire && (ForceDeserters || factions.Count < 2 || Rand.Chance(0.5f));
			if (!deserters && (ForceDeserters || factions.Count < 2)) return false;
			Faction issuer = deserters ? Faction.OfEmpire : factions.RandomElement();
			Pawn fugitive = MakeFugitive(issuer, deserters);
			if (fugitive == null) return false;
			int now = Find.TickManager.TicksGame;
			comp.PostWanted(new TollWanted
			{
				pawn = fugitive,
				issuer = issuer,
				map = map,
				name = fugitive.Name?.ToStringFull ?? fugitive.LabelShortCap,
				bounty = 25 * (deserters ? Rand.RangeInclusive(16, 32) : Rand.RangeInclusive(8, 20)),
				deserters = deserters,
				warhead = deserters && (ForceWarhead
					|| (WarheadFits() && map.wealthWatcher.WealthTotal >= WarheadWealth && Rand.Chance(0.5f))),
				state = TollWanted.Pending,
				arriveTick = now + Rand.RangeInclusive(36000, 180000),
				expireTick = now + ValidDays * 60000,
			});
			return true;
		}

		private static bool EmpireCanAsk()
		{
			Faction empire = Faction.OfEmpire;
			if (empire == null || empire.defeated || empire.HostileTo(Faction.OfPlayer)) return false;
			if (SoldierKind(empire) == null) return false;
			return Candidates().Any(f => f != empire);
		}

		private static List<Faction> Candidates()
		{
			var list = new List<Faction>();
			foreach (Faction f in Find.FactionManager.AllFactionsVisible)
			{
				if (f.IsPlayer || f.defeated || f.Hidden) continue;
				if (f.HostileTo(Faction.OfPlayer)) continue;
				if (!f.def.humanlikeFaction || f.def.pawnGroupMakers == null) continue;
				if (!f.def.pawnGroupMakers.Any(g => g.kindDef == PawnGroupKindDefOf.Peaceful)) continue;
				list.Add(f);
			}
			return list;
		}

		private static PawnKindDef SoldierKind(Faction faction)
		{
			if (faction.def.pawnGroupMakers == null) return null;
			PawnKindDef best = null;
			foreach (PawnGroupMaker maker in faction.def.pawnGroupMakers)
			{
				if (maker.kindDef != PawnGroupKindDefOf.Combat || maker.options == null) continue;
				foreach (PawnGenOption option in maker.options)
				{
					PawnKindDef k = option.kind;
					if (k == null || !k.RaceProps.Humanlike) continue;
					if (best == null || k.combatPower < best.combatPower) best = k;
				}
			}
			return best;
		}

		private static Pawn MakeFugitive(Faction issuer, bool soldier)
		{
			PawnKindDef kind = soldier ? SoldierKind(issuer) : null;
			for (int i = 0; i < 12 && kind == null; i++)
			{
				PawnKindDef k = issuer.RandomPawnKind();
				if (k != null && k.RaceProps.Humanlike) kind = k;
			}
			if (kind == null) kind = issuer.def.basicMemberKind;
			if (kind == null || !kind.RaceProps.Humanlike) return null;
			var request = new PawnGenerationRequest(kind, issuer, PawnGenerationContext.NonPlayer,
				forceGenerateNewPawn: true, developmentalStages: DevelopmentalStage.Adult);
			Pawn p = PawnGenerator.GeneratePawn(request);
			if (p == null) return null;
			Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.KeepForever);
			return p;
		}

		private static List<Pawn> MakeBand(TollWanted w, Faction cover, Map map)
		{
			var groupParms = new PawnGroupMakerParms
			{
				tile = map.Tile,
			};
			if (w.deserters)
			{
				groupParms.groupKind = PawnGroupKindDefOf.Combat;
				groupParms.faction = w.issuer;
				groupParms.generateFightersOnly = true;
				groupParms.points = Mathf.Clamp(StorytellerUtility.DefaultThreatPointsNow(map) * 0.35f, 250f, 1200f);
				groupParms.points = Mathf.Max(groupParms.points,
					w.issuer.def.MinPointsToGeneratePawnGroup(PawnGroupKindDefOf.Combat) * 1.05f);
			}
			else
			{
				groupParms.groupKind = PawnGroupKindDefOf.Peaceful;
				groupParms.faction = cover;
				groupParms.points = Rand.Range(180f, 420f);
			}
			List<Pawn> band = PawnGroupMakerUtility.GeneratePawns(groupParms, warnOnZeroResults: false).ToList();
			for (int i = band.Count - 1; i >= 0; i--)
			{
				Pawn p = band[i];
				bool keep = p != null && p.RaceProps.Humanlike && (!w.deserters || i < MaxDeserters);
				if (keep) continue;
				band.RemoveAt(i);
				if (p != null && !p.Destroyed) p.Destroy();
			}
			return band;
		}

		public static bool TryArrive(TollWanted w)
		{
			Map map = w.map;
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp == null || map == null || !TollUtility.AnyActiveBooth(map)) return false;
			Faction cover = Candidates().Where(f => f != w.issuer).RandomElementWithFallback();
			if (cover == null) return false;
			if (!TollUtility.TryFindRoadEntry(map, out IntVec3 entry)
				&& !RCellFinder.TryFindRandomPawnEntryCell(out entry, map, CellFinder.EdgeRoadChance_Neutral)) return false;
			if (!RCellFinder.TryFindTravelDestFrom(entry, map, out IntVec3 dest)) return false;

			List<Pawn> band = MakeBand(w, cover, map);
			if (band.Count < (w.deserters ? 1 : 2))
			{
				for (int i = 0; i < band.Count; i++) band[i].Destroy();
				return false;
			}

			Pawn fugitive = w.pawn;
			for (int i = 0; i < 5; i++)
			{
				fugitive.Name = PawnBioAndNameGenerator.GeneratePawnName(fugitive);
				if (fugitive.Name?.ToStringFull != w.name) break;
			}
			band.Add(fugitive);

			for (int i = 0; i < band.Count; i++)
			{
				if (band[i].Faction != cover) band[i].SetFaction(cover);
				GenSpawn.Spawn(band[i], CellFinder.RandomClosewalkCellNear(entry, map, 6), map);
			}
			Lord lord = LordMaker.MakeNewLord(cover, new LordJob_TravelAndExit(dest), map, band);
			comp.Notify_WantedArrived(lord);
			return true;
		}
	}
}
