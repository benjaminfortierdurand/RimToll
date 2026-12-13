using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimToll.Buildings;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimToll
{
	public enum TollReaction
	{
		Pay,
		TurnBack,
		Force,
	}

	public static class TollUtility
	{
		private static readonly AccessTools.FieldRef<LordJob_TravelAndExit, IntVec3> TravelDestRef =
			AccessTools.FieldRefAccess<LordJob_TravelAndExit, IntVec3>("travelDest");

		public const float MinLootValue = 320f;

		public static Thing FindLoot(Map map, IntVec3 from, float maxDist)
		{
			if (map == null) return null;
			Thing best = null;
			float bestDist = float.MaxValue;
			float maxSq = maxDist * maxDist;
			TraverseParms tp = TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly);
			List<Thing> haulables = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);
			for (int i = 0; i < haulables.Count; i++)
			{
				Thing t = haulables[i];
				if (!t.Spawned || !t.def.stealable) continue;
				float d = from.DistanceToSquared(t.Position);
				if (d > maxSq || d >= bestDist) continue;
				if (t.IsBurning() || t.MarketValue * t.stackCount < MinLootValue) continue;
				if (!map.reachability.CanReach(from, t, PathEndMode.ClosestTouch, tp)) continue;
				bestDist = d;
				best = t;
			}
			return best;
		}

		public static bool AnyActiveBooth(Map map)
		{
			List<Thing> booths = map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
			for (int i = 0; i < booths.Count; i++)
			{
				if (booths[i] is Building_TollBooth b && b.Spawned && b.Active) return true;
			}
			return false;
		}

		private const int PathMargin = 3;
		private const int LineMargin = 6;
		private const int GateBeside = 3;
		private const int ExitSpread = 30;
		private const int ExitStep = 10;
		private const int MaxEdgeTries = 8;
		private const int EntryReach = 8;
		private const int EdgeStrip = 10;
		private const int PathWarningKey = 77120431;

		public static Building BoothFor(Lord lord)
		{
			return NearestBooth(lord.Map, lord.ownedPawns[0].Position, OriginalDest(lord), lord.ownedPawns[0]);
		}

		private static List<IntVec3> WalkedPath(Map map, IntVec3 from, IntVec3 to, Pawn walker)
		{
			PawnPath path = null;
			try
			{
				path = walker != null && walker.Spawned && walker.Map == map
					? map.pathFinder.FindPathNow(from, to, walker)
					: map.pathFinder.FindPathNow(from, to, TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly));
				if (path == null || !path.Found) return null;
				return new List<IntVec3>(path.NodesReversed);
			}
			catch (System.Exception e)
			{
				Log.WarningOnce("[RimToll] Could not read a group's path, using a straight line instead: " + e.Message, PathWarningKey);
				return null;
			}
			finally
			{
				if (path != null && path.Found) path.ReleaseToPool();
			}
		}

		private static List<IntVec3> StraightLine(IntVec3 from, IntVec3 to)
		{
			var cells = new List<IntVec3>();
			int steps = Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.z - from.z));
			for (int i = 0; i <= steps; i++)
			{
				float t = steps == 0 ? 0f : (float)i / steps;
				cells.Add(new IntVec3(Mathf.RoundToInt(Mathf.Lerp(from.x, to.x, t)), 0, Mathf.RoundToInt(Mathf.Lerp(from.z, to.z, t))));
			}
			return cells;
		}

		private static bool CrossesBarrier(Building booth, List<IntVec3> route, int margin)
		{
			List<Building> linked = LinkedBarriers(booth);
			for (int i = 0; i < linked.Count; i++)
			{
				CellRect rect = linked[i].OccupiedRect().ExpandedBy(margin);
				for (int j = 0; j < route.Count; j++)
				{
					if (rect.Contains(route[j])) return true;
				}
			}
			return false;
		}

		private static bool InEdgeStrip(Map map, IntVec3 c)
		{
			return c.x < EdgeStrip || c.z < EdgeStrip || c.x >= map.Size.x - EdgeStrip || c.z >= map.Size.z - EdgeStrip;
		}

		public static void Notify_LayoutChanged(Map map)
		{
			if (map == null) return;
			List<Thing> posts = map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
			for (int i = 0; i < posts.Count; i++)
			{
				if (posts[i] is Building_TollBooth post) post.Notify_LayoutChanged();
			}
		}

		public static int SideOf(Building barrier, IntVec3 c)
		{
			int across = barrier.Rotation.IsHorizontal ? c.x - barrier.Position.x : c.z - barrier.Position.z;
			return across < 0 ? -1 : (across > 0 ? 1 : 0);
		}

		public static List<Building_TollBooth> Twins(Building_TollBooth post)
		{
			var list = new List<Building_TollBooth>();
			if (post == null || !post.Spawned) return list;
			List<Building> barriers = LinkedBarriers(post);
			if (barriers.Count == 0) return list;
			float maxSq = Building_TollLogBarrier.LinkRange * Building_TollLogBarrier.LinkRange;
			List<Thing> posts = post.Map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
			for (int i = 0; i < posts.Count; i++)
			{
				if (!(posts[i] is Building_TollBooth other) || other == post || !other.Spawned || other.Faction != post.Faction) continue;
				for (int j = 0; j < barriers.Count; j++)
				{
					if (other.Position.DistanceToSquared(barriers[j].Position) > maxSq) continue;
					list.Add(other);
					break;
				}
			}
			return list;
		}

		public static bool PostsOnBothSides(Building barrier)
		{
			if (barrier == null || !barrier.Spawned) return false;
			float maxSq = Building_TollLogBarrier.LinkRange * Building_TollLogBarrier.LinkRange;
			bool low = false;
			bool high = false;
			List<Thing> posts = barrier.Map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
			for (int i = 0; i < posts.Count; i++)
			{
				if (!posts[i].Spawned || posts[i].Position.DistanceToSquared(barrier.Position) > maxSq) continue;
				int side = SideOf(barrier, posts[i].Position);
				if (side < 0) low = true;
				if (side > 0) high = true;
			}
			return low && high;
		}

		private static Building OwnSide(Building best, IntVec3 from, List<Building_TollBooth> stopping)
		{
			if (best == null || stopping.Count < 2) return best;
			Building barrier = BarrierFor(best, from);
			if (barrier == null) return best;
			int side = SideOf(barrier, from);
			if (side == 0 || SideOf(barrier, best.Position) == side) return best;
			float maxSq = Building_TollLogBarrier.LinkRange * Building_TollLogBarrier.LinkRange;
			Building pick = best;
			float pickDist = float.MaxValue;
			for (int i = 0; i < stopping.Count; i++)
			{
				Building_TollBooth other = stopping[i];
				if (other == best || other.Position.DistanceToSquared(barrier.Position) > maxSq) continue;
				if (SideOf(barrier, other.Position) != side) continue;
				float d = from.DistanceToSquared(other.Position);
				if (d >= pickDist) continue;
				pickDist = d;
				pick = other;
			}
			return pick;
		}

		public static Building NearestBooth(Map map, IntVec3 from)
		{
			return NearestBooth(map, from, IntVec3.Invalid, null);
		}

		public static Building NearestBooth(Map map, IntVec3 from, IntVec3 travelDest, Pawn walker)
		{
			Building best = null;
			float bestDist = float.MaxValue;
			TraverseParms tp = TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly);
			List<IntVec3> route = null;
			bool walked = false;
			string trace = null;
			var stopping = new List<Building_TollBooth>();
			List<Thing> booths = map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
			for (int i = 0; i < booths.Count; i++)
			{
				if (!(booths[i] is Building_TollBooth b) || !b.Spawned || !b.Active) continue;
				if (b.Watch != Building_TollBooth.WatchWholeMap && travelDest.IsValid)
				{
					if (route == null)
					{
						route = WalkedPath(map, from, travelDest, walker);
						walked = route != null;
						if (!walked) route = StraightLine(from, travelDest);
					}
					bool near = CrossesBarrier(b, route, walked ? 1 : LineMargin);
					bool painted = b.PaintedNear(route, walked ? PathMargin : LineMargin);
					bool entered = b.WayInNear(from, EntryReach);
					bool stopped = near || painted || entered;
					if (Prefs.DevMode)
					{
						trace += " Post at " + b.Position + ": through the barrier " + near + ", crosses the stop area " + painted
							+ ", came in by a marked way " + entered + ", stopped " + stopped + ".";
					}
					if (!stopped) continue;
				}
				if (!map.reachability.CanReach(from, b, PathEndMode.Touch, tp)) continue;
				stopping.Add(b);
				float d = from.DistanceToSquared(b.Position);
				if (d < bestDist)
				{
					bestDist = d;
					best = b;
				}
			}
			best = OwnSide(best, from, stopping);
			if (Prefs.DevMode && travelDest.IsValid)
			{
				string how = route == null ? "no stop area to check"
					: (walked ? "path of " + route.Count + " cells" : "no path found, straight line used");
				Log.Message("[RimToll] Travelers at " + from + " heading to " + travelDest + ": " + how + "." + trace
					+ (best != null ? " Sent to the post at " + best.Position + "." : " No post stops them."));
			}
			return best;
		}

		public static int TollFor(List<Pawn> pawns, float cap = 400f)
		{
			float wealth = 0f;
			for (int i = 0; i < pawns.Count; i++)
			{
				Pawn p = pawns[i];
				if (p.equipment != null)
				{
					List<ThingWithComps> eq = p.equipment.AllEquipmentListForReading;
					for (int j = 0; j < eq.Count; j++)
					{
						wealth += eq[j].MarketValue * eq[j].stackCount;
					}
				}
				if (p.apparel != null)
				{
					List<Apparel> worn = p.apparel.WornApparel;
					for (int j = 0; j < worn.Count; j++)
					{
						wealth += worn[j].MarketValue;
					}
				}
				if (p.inventory != null)
				{
					foreach (Thing t in p.inventory.innerContainer)
					{
						wealth += t.MarketValue * t.stackCount;
					}
				}
			}
			float raw = Mathf.Clamp(wealth * 0.05f, 25f, cap) * (RimTollMod.Settings?.tollMultiplier ?? DefMult());
			return 5 * Mathf.Max(1, Mathf.RoundToInt(raw / 5f));
		}

		private static float DefMult() => RimTollSettings.DefTollMultiplier;

		public static int AmountForLevel(int baseAmount, int level)
		{
			float f = level == 0 ? 0.6f : (level == 2 ? 1.6f : 1f);
			return 5 * Mathf.Max(1, Mathf.RoundToInt(baseAmount * f / 5f));
		}

		public static float GroupStrength(List<Pawn> pawns)
		{
			float s = 0f;
			for (int i = 0; i < pawns.Count; i++)
			{
				Pawn p = pawns[i];
				if (p == null || p.Dead || p.Downed || !p.RaceProps.Humanlike) continue;
				s += p.equipment?.Primary != null ? 1f : 0.4f;
			}
			return s;
		}

		private const float GarrisonRadius = 22f;

		private static float NearFactor(IntVec3 pos, IntVec3 focus)
		{
			if (!focus.IsValid) return 1f;
			return pos.DistanceToSquared(focus) <= GarrisonRadius * GarrisonRadius ? 2f : 1f;
		}

		public static float ColonyStrength(Map map, IntVec3 focus)
		{
			float s = 0f;
			List<Pawn> pawns = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer);
			for (int i = 0; i < pawns.Count; i++)
			{
				Pawn p = pawns[i];
				if (p == null || p.Dead || p.Downed) continue;
				float part;
				if (p.RaceProps.Humanlike)
				{
					if (!p.IsFreeColonist || p.InMentalState) continue;
					part = p.equipment?.Primary != null ? 1f : 0.4f;
				}
				else if (p.RaceProps.IsMechanoid)
				{
					part = Mathf.Clamp(p.kindDef.combatPower / 100f, 0.3f, 3f);
				}
				else
				{
					if (p.training == null || !p.training.HasLearned(TrainableDefOf.Release)) continue;
					part = 0.5f;
				}
				s += part * NearFactor(p.Position, focus);
			}
			List<Building> buildings = map.listerBuildings.allBuildingsColonist;
			for (int i = 0; i < buildings.Count; i++)
			{
				if (!(buildings[i] is Building_Turret turret)) continue;
				CompPowerTrader power = turret.TryGetComp<CompPowerTrader>();
				if (power != null && !power.PowerOn) continue;
				s += NearFactor(turret.Position, focus);
			}
			return s;
		}

		private const float TerrorPerPrisoner = 15f;
		private const float TerrorForFullFear = 100f;
		private const float FearNoticeThreshold = 0.15f;

		private static StatDef terrorStat;
		private static bool terrorLooked;

		private static StatDef TerrorStat
		{
			get
			{
				if (!terrorLooked)
				{
					terrorStat = DefDatabase<StatDef>.GetNamedSilentFail("TerrorSource");
					terrorLooked = true;
				}
				return terrorStat;
			}
		}

		public static float FearAt(Map map, IntVec3 focus)
		{
			if (map == null || !focus.IsValid) return 0f;
			float radiusSq = GarrisonRadius * GarrisonRadius;
			float terror = 0f;
			StatDef stat = TerrorStat;
			if (stat != null)
			{
				List<Building> buildings = map.listerBuildings.allBuildingsColonist;
				for (int i = 0; i < buildings.Count; i++)
				{
					Building b = buildings[i];
					if (b.def.statBases == null || !b.def.statBases.StatListContains(stat)) continue;
					if (b.Position.DistanceToSquared(focus) > radiusSq) continue;
					terror += b.GetStatValue(stat);
				}
			}
			List<Pawn> prisoners = map.mapPawns.PrisonersOfColonySpawned;
			for (int i = 0; i < prisoners.Count; i++)
			{
				if (prisoners[i].Position.DistanceToSquared(focus) <= radiusSq) terror += TerrorPerPrisoner;
			}
			return Mathf.Clamp01(terror / TerrorForFullFear);
		}

		public static string FearDesc(float fear)
		{
			return fear >= FearNoticeThreshold ? "RimToll.FearNotice".Translate().ToString() : null;
		}

		public static float StrengthRatio(List<Pawn> pawns, Map map, IntVec3 focus)
		{
			if (map == null) return 1f;
			return GroupStrength(pawns) / Mathf.Max(1f, ColonyStrength(map, focus));
		}

		public static string StrengthDesc(float ratio)
		{
			if (ratio < 0.6f) return "RimToll.StrengthWeak".Translate();
			if (ratio < 1.2f) return "RimToll.StrengthEven".Translate();
			return "RimToll.StrengthStrong".Translate();
		}

		public static string ResentmentDesc(float resentment)
		{
			if (resentment < 0.2f) return null;
			if (resentment < 0.6f) return "RimToll.MemoryPaidBefore".Translate();
			return "RimToll.MemoryBitter".Translate();
		}

		public static TollReaction DecideDemand(int level, float ratio, int goodwill, float resentment, float fear)
		{
			float defiance = level * 0.25f;
			defiance += Mathf.Clamp(ratio - 1f, -0.5f, 1f) * 0.35f;
			defiance -= goodwill / 100f * 0.2f;
			defiance += Mathf.Min(resentment, 1.5f) * 0.3f;
			defiance -= fear * 0.3f;
			defiance += Rand.Range(-0.15f, 0.15f);
			if (defiance < 0.35f) return TollReaction.Pay;
			return ratio > 1f + fear * 0.6f ? TollReaction.Force : TollReaction.TurnBack;
		}

		public static TollReaction DecideRefusal(float ratio, float fear)
		{
			return ratio > 1f + fear * 0.6f + Rand.Range(-0.2f, 0.2f) ? TollReaction.Force : TollReaction.TurnBack;
		}

		public static bool PayerOk(Pawn p, Lord lord)
		{
			return p != null && p.Spawned && !p.Dead && !p.Downed && !p.InMentalState && p.GetLord() == lord;
		}

		public static List<Pawn> Humans(Lord lord)
		{
			var list = new List<Pawn>();
			for (int i = 0; i < lord.ownedPawns.Count; i++)
			{
				Pawn p = lord.ownedPawns[i];
				if (p != null && p.RaceProps.Humanlike && !p.Dead) list.Add(p);
			}
			return list;
		}

		private static string BlendedName(List<Pawn> pool, Pawn avoid)
		{
			for (int attempt = 0; attempt < 8; attempt++)
			{
				Pawn a = pool.RandomElement();
				Pawn b = pool.RandomElement();
				if (a.Name is NameTriple na && b.Name is NameTriple nb && na.First != nb.Last)
				{
					string blended = na.First + " " + nb.Last;
					if (avoid?.Name == null || blended != avoid.Name.ToStringShort) return blended;
				}
			}
			return null;
		}

		public static TollPass MakePass(Lord lord, Pawn bearer, int forgery, bool military = false)
		{
			List<Pawn> humans = Humans(lord);
			var pass = new TollPass
			{
				holderName = bearer?.Name?.ToStringShort ?? bearer?.LabelShortCap ?? "?",
				portrait = bearer,
				claimedCount = humans.Count,
				reason = military ? Rand.RangeInclusive(5, 8) : Rand.RangeInclusive(1, 4),
				forgery = TollPass.Genuine,
			};
			if (forgery == TollPass.Genuine) return pass;

			switch (forgery)
			{
				case TollPass.FakeName:
					if (humans.Count < 2) return pass;
					string blended = BlendedName(humans, bearer);
					if (blended == null) return pass;
					pass.holderName = blended;
					pass.forgery = TollPass.FakeName;
					break;
				case TollPass.FakeCount:
					int shift = Rand.Chance(0.5f) ? -2 : 2;
					if (pass.claimedCount + shift < 1) shift = 2;
					pass.claimedCount += shift;
					pass.forgery = TollPass.FakeCount;
					break;
				case TollPass.FakePortrait:
					Pawn other = humans.Where(p => p != bearer).RandomElementWithFallback();
					if (other == null) return pass;
					pass.portrait = other;
					pass.forgery = TollPass.FakePortrait;
					break;
				case TollPass.FakeMonth:
					pass.fakeMonth = Rand.RangeInclusive(1, 3);
					pass.forgery = TollPass.FakeMonth;
					break;
				case TollPass.FakeReason:
					if (military) return pass;
					pass.reason = Rand.RangeInclusive(5, 8);
					pass.forgery = TollPass.FakeReason;
					break;
				default:
					pass.forgery = TollPass.FakeSeal;
					break;
			}
			return pass;
		}

		public static Pawn PickRecruit(Lord lord, Pawn payer, float chance)
		{
			if (lord.ownedPawns.Count < 2) return null;
			if (!Rand.Chance(chance)) return null;
			var candidates = new List<Pawn>();
			for (int i = 0; i < lord.ownedPawns.Count; i++)
			{
				Pawn p = lord.ownedPawns[i];
				if (p == payer || !p.RaceProps.Humanlike) continue;
				if (p.Dead || p.Downed || p.InMentalState || !p.Spawned) continue;
				if (p.DevelopmentalStage != DevelopmentalStage.Adult) continue;
				if (p.GetTraderCaravanRole() == TraderCaravanRole.Trader) continue;
				if (p.IsPrisoner || p.IsSlave) continue;
				candidates.Add(p);
			}
			return candidates.Count == 0 ? null : candidates.RandomElement();
		}

		public static Pawn PickPayer(Lord lord)
		{
			Pawn trader = null;
			for (int i = 0; i < lord.ownedPawns.Count; i++)
			{
				Pawn p = lord.ownedPawns[i];
				if (!p.RaceProps.Humanlike || !PayerOk(p, lord)) continue;
				if (p.GetTraderCaravanRole() == TraderCaravanRole.Trader)
				{
					if (trader == null) trader = p;
					continue;
				}
				return p;
			}
			return trader;
		}

		public static bool Tradeable(Thing t)
		{
			return t != null && t.def != null && t.def.stealable && t.MarketValue > 0f && !t.IsBurning();
		}

		public static float PayCapacity(List<Pawn> pawns, out int silver)
		{
			silver = 0;
			float goods = 0f;
			for (int i = 0; i < pawns.Count; i++)
			{
				ThingOwner inv = pawns[i]?.inventory?.innerContainer;
				if (inv == null) continue;
				for (int j = 0; j < inv.Count; j++)
				{
					Thing t = inv[j];
					if (t.def == ThingDefOf.Silver) { silver += t.stackCount; continue; }
					if (Tradeable(t)) goods += t.MarketValue * t.stackCount;
				}
			}
			return silver + goods;
		}

		public static List<Thing> TakePayment(List<Pawn> pawns, int amount, bool takeGoods)
		{
			var taken = new List<Thing>();
			float got = 0f;
			for (int i = 0; i < pawns.Count && got < amount; i++)
			{
				ThingOwner inv = pawns[i]?.inventory?.innerContainer;
				if (inv == null) continue;
				List<Thing> carried = inv.ToList();
				for (int j = 0; j < carried.Count && got < amount; j++)
				{
					Thing t = carried[j];
					if (t.def != ThingDefOf.Silver) continue;
					int take = Mathf.Min(t.stackCount, Mathf.CeilToInt(amount - got));
					Thing split = inv.Take(t, take);
					if (split == null) continue;
					taken.Add(split);
					got += take;
				}
			}
			for (int i = 0; takeGoods && i < pawns.Count && got < amount; i++)
			{
				ThingOwner inv = pawns[i]?.inventory?.innerContainer;
				if (inv == null) continue;
				List<Thing> carried = inv.ToList();
				for (int j = 0; j < carried.Count && got < amount; j++)
				{
					Thing t = carried[j];
					if (t.def == ThingDefOf.Silver || !Tradeable(t)) continue;
					int need = Mathf.Max(1, Mathf.CeilToInt((amount - got) / t.MarketValue));
					int take = Mathf.Min(t.stackCount, need);
					Thing split = inv.Take(t, take);
					if (split == null) continue;
					taken.Add(split);
					got += split.MarketValue * split.stackCount;
				}
			}
			return taken;
		}

		public static IntVec3 OriginalDest(Lord lord)
		{
			if (lord?.LordJob is LordJob_TravelAndExit job)
			{
				try
				{
					return TravelDestRef(job);
				}
				catch
				{
				}
			}
			return IntVec3.Invalid;
		}

		public static void PickOfficer(int caseId)
		{
			TollCase c = GameComponent_TollState.Instance?.GetCase(caseId);
			if (c == null || !c.CanDemand) return;
			var options = new List<FloatMenuOption>();
			List<Pawn> colonists = c.map.mapPawns.FreeColonistsSpawned;
			for (int i = 0; i < colonists.Count; i++)
			{
				Pawn p = colonists[i];
				if (p == null || p.Dead || p.Downed || p.InMentalState) continue;
				string label = p.LabelShortCap;
				if (!p.CanReach(c.booth, PathEndMode.Touch, Danger.Deadly))
				{
					options.Add(new FloatMenuOption(label + " (" + "NoPath".Translate() + ")", null));
					continue;
				}
				Pawn officer = p;
				options.Add(new FloatMenuOption(label, delegate
				{
					Job job = JobMaker.MakeJob(RimTollDefOf.RimToll_InspectPapers, c.booth);
					job.count = caseId;
					job.playerForced = true;
					officer.jobs?.TryTakeOrderedJob(job, JobTag.Misc);
					Messages.Message("RimToll.MessageOfficerSent".Translate(officer.LabelShortCap),
						new LookTargets(officer), MessageTypeDefOf.NeutralEvent, historical: false);
				}));
			}
			if (options.Count == 0)
			{
				Messages.Message("RimToll.MessageNoOfficer".Translate(),
					MessageTypeDefOf.RejectInput, historical: false);
				return;
			}
			options.SortBy(o => o.Label);
			Find.WindowStack.Add(new FloatMenu(options));
		}

		private const int BarrierWaitDistance = 6;

		public static bool BoothInRange(Building barrier)
		{
			if (!barrier.Spawned) return false;
			float maxSq = Building_TollLogBarrier.LinkRange * Building_TollLogBarrier.LinkRange;
			List<Thing> booths = barrier.Map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
			for (int i = 0; i < booths.Count; i++)
			{
				if (booths[i].Spawned && booths[i].Position.DistanceToSquared(barrier.Position) <= maxSq) return true;
			}
			return false;
		}

		private static List<Building> LinkedBarriers(Building booth)
		{
			var list = new List<Building>();
			if (booth == null || !booth.Spawned) return list;
			float maxSq = Building_TollLogBarrier.LinkRange * Building_TollLogBarrier.LinkRange;
			List<Building> all = booth.Map.listerBuildings.allBuildingsColonist;
			for (int i = 0; i < all.Count; i++)
			{
				Building b = all[i];
				if (!(b is Building_TollLogBarrier)) continue;
				if (b.Spawned && b.Position.DistanceToSquared(booth.Position) <= maxSq) list.Add(b);
			}
			return list;
		}

		public static Building BarrierFor(Building booth, IntVec3 from)
		{
			Building best = null;
			float bestDist = float.MaxValue;
			List<Building> linked = LinkedBarriers(booth);
			for (int i = 0; i < linked.Count; i++)
			{
				float d = linked[i].Position.DistanceToSquared(from);
				if (d < bestDist)
				{
					bestDist = d;
					best = linked[i];
				}
			}
			return best;
		}

		public static Building_TollLogBarrier OpenBarriers(TollCase c)
		{
			List<Building> linked = LinkedBarriers(c.booth);
			if (!c.LordAlive) return null;
			Building_TollLogBarrier log = GateOnWay(c, linked, out IntVec3 from);
			if (log == null) return null;
			if (!log.RequestPassage(c.lord.ownedPawns, c.payer, from)) return null;
			return log.LogAside ? null : log;
		}

		private static IntVec3 OnwardDest(LordJob job)
		{
			try
			{
				if (job is LordJob_TravelAndExit travel) return TravelDestRef(travel);
				if (job is LordJob_VisitColony || job is LordJob_TradeWithColony)
				{
					FieldInfo spot = AccessTools.Field(job.GetType(), "chillSpot");
					if (spot != null) return (IntVec3)spot.GetValue(job);
				}
			}
			catch
			{
			}
			return IntVec3.Invalid;
		}

		private static bool PassesGate(List<IntVec3> way, Building barrier)
		{
			CellRect rect = barrier.OccupiedRect();
			CellRect line = barrier.Rotation.IsHorizontal
				? new CellRect(rect.minX, rect.minZ - GateBeside, rect.Width, rect.Height + 2 * GateBeside)
				: new CellRect(rect.minX - GateBeside, rect.minZ, rect.Width + 2 * GateBeside, rect.Height);
			for (int i = 0; i < way.Count; i++)
			{
				if (line.Contains(way[i])) return true;
			}
			return false;
		}

		private static bool OpenGround(Map map, IntVec3 c, CellRect gate)
		{
			return c.InBounds(map) && c.Walkable(map) && !gate.Contains(c) && c.GetDoor(map) == null;
		}

		private static bool OpensOntoMap(Map map, Building barrier, int arrivalSide)
		{
			CellRect gate = barrier.OccupiedRect();
			bool alongZ = barrier.Rotation.IsHorizontal;
			var seen = new bool[map.cellIndices.NumGridCells];
			var open = new Queue<IntVec3>();
			foreach (IntVec3 c in gate)
			{
				IntVec3 behind = alongZ ? new IntVec3(c.x - arrivalSide, 0, c.z) : new IntVec3(c.x, 0, c.z - arrivalSide);
				if (!OpenGround(map, behind, gate)) continue;
				seen[map.cellIndices.CellToIndex(behind)] = true;
				open.Enqueue(behind);
			}
			while (open.Count > 0)
			{
				IntVec3 cur = open.Dequeue();
				if (InEdgeStrip(map, cur)) return true;
				for (int i = 0; i < 4; i++)
				{
					IntVec3 n = cur + GenAdj.CardinalDirections[i];
					if (!n.InBounds(map)) continue;
					int index = map.cellIndices.CellToIndex(n);
					if (seen[index]) continue;
					seen[index] = true;
					if (OpenGround(map, n, gate)) open.Enqueue(n);
				}
			}
			return false;
		}

		private static bool EntryOk(Map map, IntVec3 c)
		{
			return c.InBounds(map) && c.Standable(map) && !c.Roofed(map) && !c.Fogged(map);
		}

		public static List<IntVec3> WayCells(Map map, Building_TollBooth only = null, int role = Building_TollBooth.WayAny, int route = 0)
		{
			var cells = new List<IntVec3>();
			var posts = new List<Building_TollBooth>();
			if (only != null)
			{
				if (only.HasWays) posts.Add(only);
			}
			else
			{
				List<Thing> things = map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
				for (int i = 0; i < things.Count; i++)
				{
					if (things[i] is Building_TollBooth b && b.Spawned && b.Active && b.HasWays) posts.Add(b);
				}
			}
			if (posts.Count == 0) return cells;
			foreach (IntVec3 c in CellRect.WholeMap(map).EdgeCells)
			{
				if (!EntryOk(map, c)) continue;
				for (int i = 0; i < posts.Count; i++)
				{
					if (!posts[i].WayFits(c, role, route)) continue;
					cells.Add(c);
					break;
				}
			}
			return cells;
		}

		public static bool WaysOnBothSides(Building_TollBooth post)
		{
			if (post == null || !post.Spawned) return false;
			Building barrier = BarrierFor(post, post.Position);
			if (barrier == null) return false;
			bool low = false;
			bool high = false;
			List<IntVec3> cells = WayCells(post.Map, post);
			for (int i = 0; i < cells.Count && !(low && high); i++)
			{
				int side = SideOf(barrier, cells[i]);
				if (side < 0) low = true;
				if (side > 0) high = true;
			}
			return low && high;
		}

		public static bool WaysPaired(Building_TollBooth post)
		{
			if (post == null || !post.Spawned) return false;
			int used = post.RoutesUsed;
			if (used == 0) return WaysOnBothSides(post);
			Building barrier = BarrierFor(post, post.Position);
			if (barrier == null) return false;
			bool any = false;
			for (int r = 1; r <= used; r++)
			{
				List<IntVec3> ins = WayCells(post.Map, post, Building_TollBooth.WayIn, r);
				if (ins.Count == 0) continue;
				any = true;
				List<IntVec3> outs = WayCells(post.Map, post, Building_TollBooth.WayOut, r);
				bool paired = false;
				for (int i = 0; i < ins.Count && !paired; i++)
				{
					int side = SideOf(barrier, ins[i]);
					if (side == 0) continue;
					for (int j = 0; j < outs.Count && !paired; j++)
					{
						if (SideOf(barrier, outs[j]) == -side) paired = true;
					}
				}
				if (!paired) return false;
			}
			return any;
		}

		public static int EntryRoute(Building booth, IntVec3 entry)
		{
			if (!(booth is Building_TollBooth post) || !post.Spawned || !entry.IsValid || !post.WayInNear(entry, EntryReach)) return -1;
			return post.RouteIn(entry, EntryReach);
		}

		private static IntVec3 ClosestReachable(Pawn pawn, List<IntVec3> cells)
		{
			if (cells == null || cells.Count == 0) return IntVec3.Invalid;
			IntVec3 from = pawn.Position;
			cells.Sort((a, b) => a.DistanceToSquared(from).CompareTo(b.DistanceToSquared(from)));
			for (int i = 0; i < cells.Count && i < MaxEdgeTries; i++)
			{
				if (pawn.CanReach(cells[i], PathEndMode.OnCell, Danger.Deadly)) return cells[i];
			}
			return IntVec3.Invalid;
		}

		public static IntVec3 WayOutFor(Pawn pawn, Building_TollBooth post, int route)
		{
			if (pawn == null || !pawn.Spawned || post == null || !post.Spawned || !post.Active || post.Map != pawn.Map || !post.HasWays) return IntVec3.Invalid;
			Map map = pawn.Map;
			IntVec3 c = route > 0 ? ClosestReachable(pawn, WayCells(map, post, Building_TollBooth.WayOut, route)) : IntVec3.Invalid;
			if (!c.IsValid) c = ClosestReachable(pawn, WayCells(map, post, Building_TollBooth.WayOut));
			return c;
		}

		public static bool TryFindRoadEntry(Map map, out IntVec3 entry, System.Predicate<IntVec3> extra = null)
		{
			entry = IntVec3.Invalid;
			List<IntVec3> cells = WayCells(map, null, Building_TollBooth.WayIn);
			for (int tries = 0; tries < MaxEdgeTries && cells.Count > 0; tries++)
			{
				int i = Rand.Range(0, cells.Count);
				IntVec3 c = cells[i];
				cells.RemoveAt(i);
				if (!map.reachability.CanReachColony(c)) continue;
				if (extra != null && !extra(c)) continue;
				entry = c;
				if (Prefs.DevMode) Log.Message("[RimToll] A group comes in by a marked way at " + c + ".");
				return true;
			}
			return false;
		}

		private static IntVec3 ExitThrough(Map map, Building barrier, int side, IntVec3 waitSpot, List<IntVec3> exits)
		{
			exits.RemoveAll(c => SideOf(barrier, c) != -side);
			for (int tries = 0; tries < MaxEdgeTries && exits.Count > 0; tries++)
			{
				int i = Rand.Range(0, exits.Count);
				IntVec3 c = exits[i];
				exits.RemoveAt(i);
				List<IntVec3> through = WalkedPath(map, waitSpot, c, null);
				if (through != null && PassesGate(through, barrier)) return c;
			}
			return IntVec3.Invalid;
		}

		public static IntVec3 DestThroughGate(Building booth, IntVec3 waitSpot, IntVec3 dest, Map map, IntVec3 entry)
		{
			if (!dest.IsValid || !waitSpot.IsValid) return dest;
			Building barrier = BarrierFor(booth, waitSpot);
			if (barrier == null) return dest;
			int side = SideOf(barrier, waitSpot);
			if (side == 0) return dest;
			bool? leadsOut = null;
			IntVec3 found = IntVec3.Invalid;
			bool byPaint = false;
			int route = 0;
			if (booth is Building_TollBooth post && post.HasWays)
			{
				route = post.RouteIn(entry, EntryReach);
				if (WayCells(map, post, Building_TollBooth.WayOut).Count > 0) leadsOut = OpensOntoMap(map, barrier, side);
				if (leadsOut == true && route > 0) found = ExitThrough(map, barrier, side, waitSpot, WayCells(map, post, Building_TollBooth.WayOut, route));
				if (leadsOut == true && !found.IsValid) found = ExitThrough(map, barrier, side, waitSpot, WayCells(map, post, Building_TollBooth.WayOut));
				byPaint = found.IsValid;
			}
			if (!found.IsValid)
			{
				List<IntVec3> way = WalkedPath(map, waitSpot, dest, null);
				if (way == null) return dest;
				List<Building> linked = LinkedBarriers(booth);
				for (int i = 0; i < linked.Count; i++)
				{
					if (PassesGate(way, linked[i])) return dest;
				}
				if (leadsOut == null) leadsOut = OpensOntoMap(map, barrier, side);
				bool alongZ = barrier.Rotation.IsHorizontal;
				int far = side > 0 ? 0 : (alongZ ? map.Size.x : map.Size.z) - 1;
				for (int step = 0; leadsOut == true && step <= ExitSpread && !found.IsValid; step += ExitStep)
				{
					for (int dir = -1; dir <= 1 && !found.IsValid; dir += 2)
					{
						if (step == 0 && dir > 0) continue;
						IntVec3 c = alongZ
							? new IntVec3(far, 0, barrier.Position.z + dir * step)
							: new IntVec3(barrier.Position.x + dir * step, 0, far);
						if (!EntryOk(map, c)) continue;
						List<IntVec3> through = WalkedPath(map, waitSpot, c, null);
						if (through != null && PassesGate(through, barrier)) found = c;
					}
				}
			}
			if (Prefs.DevMode)
			{
				Log.Message("[RimToll] Group waiting at " + waitSpot + " was heading to " + dest + ": "
					+ (route > 0 ? "came in by way in " + route + ", " : "")
					+ (found.IsValid ? "exit moved to " + found + (byPaint ? ", a marked way out across the barrier" : ", behind the barrier")
						: (leadsOut == true ? "no way through found, exit kept" : "the barrier leads into a closed place, exit kept")) + ".");
			}
			return found.IsValid ? found : dest;
		}

		public static void SetTravelDest(LordJob job, IntVec3 dest)
		{
			if (job is LordJob_TravelAndExit travel) TravelDestRef(travel) = dest;
		}

		private static Building_TollLogBarrier GateOnWay(TollCase c, List<Building> linked, out IntVec3 from)
		{
			from = c.lord.LordJob is AI.LordJob_TollVisit visit ? visit.WaitSpot : IntVec3.Invalid;
			IntVec3 start = from.IsValid ? from : c.lord.ownedPawns[0].Position;
			IntVec3 dest = OnwardDest(c.originalJob);
			List<IntVec3> way = dest.IsValid && c.map != null ? WalkedPath(c.map, start, dest, null) : null;
			if (way == null) return BarrierFor(c.booth, c.lord.ownedPawns[0].Position) as Building_TollLogBarrier;
			Building_TollLogBarrier crossed = null;
			for (int i = 0; i < linked.Count && crossed == null; i++)
			{
				if (linked[i] is Building_TollLogBarrier log && PassesGate(way, log)) crossed = log;
			}
			if (Prefs.DevMode)
			{
				Log.Message("[RimToll] Group from " + (c.faction?.Name ?? "?") + " at " + start + " goes on to " + dest + ": "
					+ (crossed != null ? "through the barrier at " + crossed.Position : "not through a barrier, the log stays put") + ".");
			}
			return crossed;
		}

		public static Building_TollLogBarrier ForceBarrier(TollCase c)
		{
			if (!c.LordAlive) return null;
			Building_TollLogBarrier log = GateOnWay(c, LinkedBarriers(c.booth), out IntVec3 _);
			if (log == null) return null;
			if (!log.Blocking) return null;
			log.Notify_Forced(c.lord.ownedPawns);
			return log;
		}

		private static IntVec3 BarrierWaitSpot(Building booth, IntVec3 groupPos, Map map)
		{
			Building barrier = BarrierFor(booth, groupPos);
			if (barrier == null) return IntVec3.Invalid;
			bool alongZ = barrier.Rotation.IsHorizontal;
			int side = alongZ ? groupPos.x - barrier.Position.x : groupPos.z - barrier.Position.z;
			int sign = side < 0 ? -1 : 1;
			IntVec3 target = barrier.Position;
			if (alongZ) target.x += sign * BarrierWaitDistance;
			else target.z += sign * BarrierWaitDistance;

			TraverseParms tp = TraverseParms.For(TraverseMode.NoPassClosedDoors, Danger.Deadly);
			foreach (IntVec3 c in GenRadial.RadialCellsAround(target, 3.9f, useCenter: true))
			{
				if (!c.InBounds(map) || !c.Standable(map)) continue;
				int gap = alongZ ? (c.x - barrier.Position.x) * sign : (c.z - barrier.Position.z) * sign;
				if (gap < 5) continue;
				if (!map.reachability.CanReach(groupPos, c, PathEndMode.OnCell, tp)) continue;
				return c;
			}
			return IntVec3.Invalid;
		}

		public static IntVec3 FindWaitSpot(Building booth, IntVec3 groupPos, Map map)
		{
			IntVec3 atBarrier = BarrierWaitSpot(booth, groupPos, map);
			if (atBarrier.IsValid) return atBarrier;
			TraverseParms tp = TraverseParms.For(TraverseMode.NoPassClosedDoors, Danger.Deadly);
			IntVec3 best = IntVec3.Invalid;
			float bestDist = float.MaxValue;
			foreach (IntVec3 c in GenRadial.RadialCellsAround(booth.Position, 14f, useCenter: false))
			{
				if (!c.InBounds(map) || !c.Standable(map)) continue;
				if (c.DistanceToSquared(booth.Position) < 64f) continue;
				if (!map.reachability.CanReach(groupPos, c, PathEndMode.OnCell, tp)) continue;
				float d = c.DistanceToSquared(groupPos);
				if (d < bestDist)
				{
					bestDist = d;
					best = c;
				}
			}
			if (best.IsValid) return best;
			return groupPos;
		}
	}
}
