using System;
using System.Collections.Generic;
using System.Linq;
using RimToll.Buildings;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimToll.UI
{
	public enum GuideLine
	{
		Required,
		Optional,
		Info,
		Problem,
	}

	public class GuideCheck
	{
		public string label;
		public bool done;
		public GuideLine kind;

		public GuideCheck(string label, bool done, GuideLine kind)
		{
			this.label = label;
			this.done = done;
			this.kind = kind;
		}
	}

	public class GuideAction
	{
		public string label;
		public Action<Map> act;
		public Func<Map, bool> enabled;
	}

	public class GuideChapter
	{
		public string key;
		public Texture2D art;
		public bool advanced;
		public bool diagnostic;
		public Func<Map, List<GuideCheck>> checks;
		public List<GuideAction> actions = new List<GuideAction>();

		public string Title => ("RimToll.Guide." + key + "Title").Translate();
		public string Body => ("RimToll.Guide." + key + "Body").Translate();
	}

	[StaticConstructorOnStartup]
	public static class TollGuide
	{
		public static readonly List<GuideChapter> Chapters = new List<GuideChapter>
		{
			new GuideChapter
			{
				key = "Post", art = Art("Post"), checks = PostChecks,
				actions = { Place("RimToll.Guide.PlacePost", () => RimTollDefOf.RimToll_TollBooth), Show("RimToll.Guide.ShowPost", PostThings) },
			},
			new GuideChapter
			{
				key = "Barrier", art = Art("Barrier"), checks = BarrierChecks,
				actions =
				{
					Place("RimToll.Guide.PlaceBarrier", () => RimTollDefOf.RimToll_BarrierWood),
					Place("RimToll.Guide.PlaceCones", () => RimTollDefOf.RimToll_BarrierCones),
					Show("RimToll.Guide.ShowBarrier", Barriers),
				},
			},
			new GuideChapter
			{
				key = "Zones", art = Art("Zones"), checks = ZoneChecks,
				actions =
				{
					Tool("RimToll.Guide.ZonesMarkWays", Building_TollBooth.LayerWays),
					Tool("RimToll.Guide.ZonesPaintStop", Building_TollBooth.LayerStop),
				},
			},
			new GuideChapter
			{
				key = "Arrival", art = Art("Arrival"), checks = ArrivalLines,
				actions = { new GuideAction { label = "RimToll.Guide.OpenSettings", act = OpenSettings, enabled = m => true } },
			},
			new GuideChapter { key = "Price", art = Art("Price"), checks = PriceLines },
			new GuideChapter { key = "Grudge", art = Art("Grudge"), advanced = true, checks = GrudgeLines },
			new GuideChapter
			{
				key = "Events", art = Art("Events"), advanced = true, checks = EventLines,
				actions = { new GuideAction { label = "RimToll.Guide.ShowNotice", act = ShowNotice, enabled = m => GameComponent_TollState.Instance?.Wanted != null } },
			},
			new GuideChapter { key = "Diag", diagnostic = true, checks = Diagnose },
		};

		private static Texture2D Art(string name) => ContentFinder<Texture2D>.Get("UI/Guide/RimToll_Guide" + name, false);

		private static string L(string key) => ("RimToll.Guide." + key).Translate();

		private static GuideAction Place(string label, Func<ThingDef> def)
		{
			return new GuideAction
			{
				label = label,
				enabled = m => m != null && BuildCopyCommandUtility.FindAllowedDesignator(def()) != null,
				act = m =>
				{
					Designator_Build des = BuildCopyCommandUtility.FindAllowedDesignator(def());
					if (des == null) return;
					Find.WindowStack.TryRemove(typeof(Window_TollGuide));
					Find.DesignatorManager.Select(des);
				},
			};
		}

		private static GuideAction Show(string label, Func<Map, List<Thing>> things)
		{
			return new GuideAction
			{
				label = label,
				enabled = m => m != null && things(m).Count > 0,
				act = m =>
				{
					List<Thing> list = things(m);
					if (list.Count == 0) return;
					Find.WindowStack.TryRemove(typeof(Window_TollGuide));
					Find.Selector.ClearSelection();
					for (int i = 0; i < list.Count; i++) Find.Selector.Select(list[i], playSound: false, forceDesignatorDeselect: false);
					CameraJumper.TryJump(list[0]);
				},
			};
		}

		private static GuideAction Tool(string label, int layer)
		{
			return new GuideAction
			{
				label = label,
				enabled = m => Posts(m).Count > 0,
				act = m =>
				{
					List<Building_TollBooth> posts = Posts(m);
					if (posts.Count == 0) return;
					Find.WindowStack.TryRemove(typeof(Window_TollGuide));
					Find.Selector.ClearSelection();
					Find.Selector.Select(posts[0], playSound: false, forceDesignatorDeselect: false);
					if (layer == Building_TollBooth.LayerWays) posts[0].PickZones();
					else Find.DesignatorManager.Select(posts[0].Tool(layer, 0, true));
				},
			};
		}

		private static void OpenSettings(Map map)
		{
			Mod mod = LoadedModManager.GetMod<RimTollMod>();
			if (mod != null) Find.WindowStack.Add(new Dialog_ModSettings(mod));
		}

		private static List<Building_TollBooth> Posts(Map map)
		{
			var list = new List<Building_TollBooth>();
			if (map == null) return list;
			List<Thing> things = map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
			for (int i = 0; i < things.Count; i++)
			{
				if (things[i] is Building_TollBooth b && b.Spawned && b.Faction == Faction.OfPlayer) list.Add(b);
			}
			return list;
		}

		private static List<Thing> PostThings(Map map) => Posts(map).Cast<Thing>().ToList();

		private static List<Thing> Barriers(Map map)
		{
			if (map == null) return new List<Thing>();
			return map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_BarrierWood)
				.Concat(map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_BarrierCones))
				.Where(t => t.Spawned && t.Faction == Faction.OfPlayer).ToList();
		}

		private static bool EndsClosed(Thing barrier)
		{
			Map map = barrier.Map;
			for (int side = -1; side <= 1; side += 2)
			{
				IntVec3 c = barrier.Position + new IntVec3(2 * side, 0, 0).RotatedBy(barrier.Rotation);
				if (c.InBounds(map) && !c.Impassable(map)) return false;
			}
			return true;
		}

		private static GuideCheck OnOff(string settingKey, bool on)
		{
			string state = (on ? "RimToll.Guide.On" : "RimToll.Guide.Off").Translate();
			return new GuideCheck("RimToll.Guide.SettingState".Translate(settingKey.Translate(), state), on, GuideLine.Info);
		}

		private static List<GuideCheck> PostChecks(Map map)
		{
			List<Building_TollBooth> posts = Posts(map);
			var lines = new List<GuideCheck>
			{
				new GuideCheck(L("PostPlaced"), posts.Count > 0, GuideLine.Required),
				new GuideCheck(L("PostOn"), posts.Any(p => p.SwitchedOn), GuideLine.Required),
			};
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (map != null && comp != null)
			{
				lines.Add(new GuideCheck("RimToll.BoothCollected".Translate(comp.TotalCollected), true, GuideLine.Info));
			}
			return lines;
		}

		private static List<GuideCheck> ZoneChecks(Map map)
		{
			List<Building_TollBooth> posts = Posts(map);
			List<Building_TollBooth> marked = posts.Where(p => p.HasWays).ToList();
			var lines = new List<GuideCheck>
			{
				new GuideCheck(L("ZonesPaired"), marked.Count > 0 && marked.All(TollUtility.WaysPaired), GuideLine.Optional),
			};
			for (int i = 0; i < posts.Count; i++)
			{
				lines.Add(new GuideCheck(posts[i].WaysLabel, true, GuideLine.Info));
				lines.Add(new GuideCheck(posts[i].StopLabel, true, GuideLine.Info));
			}
			return lines;
		}

		private static List<GuideCheck> BarrierChecks(Map map)
		{
			List<Building_TollBooth> posts = Posts(map);
			List<Thing> barriers = Barriers(map);
			return new List<GuideCheck>
			{
				new GuideCheck("RimToll.Guide.BarrierLinked".Translate((int)Building_TollLogBarrier.LinkRange), posts.Count > 0 && posts.All(p => p.HasBarrier), GuideLine.Required),
				new GuideCheck(L("BarrierEnds"), barriers.Count > 0 && barriers.All(EndsClosed), GuideLine.Optional),
				new GuideCheck(L("BarrierBothSides"), barriers.Count > 0 && barriers.All(b => TollUtility.PostsOnBothSides(b as Building)), GuideLine.Optional),
			};
		}

		private static List<GuideCheck> ArrivalLines(Map map)
		{
			RimTollSettings s = RimTollMod.Settings;
			return new List<GuideCheck>
			{
				new GuideCheck("RimToll.Guide.ArrivalHours".Translate(s.letterHours), true, GuideLine.Info),
				new GuideCheck("RimToll.Guide.ArrivalMultiplier".Translate(s.tollMultiplier.ToString("F1")), true, GuideLine.Info),
				new GuideCheck("RimToll.Guide.ArrivalAuto".Translate(("RimToll.Settings.AutoToll" + s.AutoIndex).Translate()), true, GuideLine.Info),
				OnOff("RimToll.Settings.RequireOfficer", s.requireOfficer),
			};
		}

		private static List<GuideCheck> PriceLines(Map map)
		{
			var lines = new List<GuideCheck>();
			List<Building_TollBooth> posts = Posts(map);
			for (int i = 0; i < posts.Count; i++)
			{
				int fear = Mathf.RoundToInt(TollUtility.FearAt(map, posts[i].Position) * 100f);
				lines.Add(new GuideCheck("RimToll.Guide.PriceFear".Translate(fear), true, GuideLine.Info));
			}
			return lines;
		}

		private static List<GuideCheck> GrudgeLines(Map map)
		{
			var lines = new List<GuideCheck>();
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (map == null || comp == null) return lines;
			int now = Find.TickManager.TicksGame;
			foreach (FactionTollMemory m in comp.AllMemories.Where(m => m.faction != null && m.timesTolled + m.Current(now) > 0f).OrderByDescending(m => m.Current(now)))
			{
				lines.Add(new GuideCheck("RimToll.Guide.GrudgeLine".Translate(m.faction.Name, Mathf.RoundToInt(m.Current(now) * 100f), m.totalPaid, m.timesTolled), true, GuideLine.Info));
			}
			if (lines.Count == 0) lines.Add(new GuideCheck(L("GrudgeNone"), true, GuideLine.Info));
			lines.Add(OnOff("RimToll.Settings.PunitiveEvent", RimTollMod.Settings.punitiveEvent));
			return lines;
		}

		private static void ShowNotice(Map map)
		{
			Find.WindowStack.TryRemove(typeof(Window_TollGuide));
			Dialog_TollWanted.Open();
		}

		private static List<GuideCheck> EventLines(Map map)
		{
			RimTollSettings s = RimTollMod.Settings;
			var lines = new List<GuideCheck>
			{
				OnOff("RimToll.Settings.ArmyEvent", s.armyEvent),
				OnOff("RimToll.Settings.FalseConvoyEvent", s.falseConvoyEvent),
				OnOff("RimToll.Settings.PunitiveEvent", s.punitiveEvent),
				OnOff("RimToll.Settings.WantedEvent", s.wantedEvent),
				OnOff("RimToll.Settings.CollectorEvent", s.collectorEvent),
			};
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (map == null || comp == null) return lines;
			TollWanted w = comp.Wanted;
			if (w != null) lines.Add(new GuideCheck("RimToll.Guide.EventsWanted".Translate(w.name, w.issuer?.Name ?? "?", w.bounty), true, GuideLine.Info));
			lines.Add(new GuideCheck("RimToll.Guide.EventsSinceLevy".Translate(comp.CollectedSinceLevy, IncidentWorker_Collector.MinCollected), true, GuideLine.Info));
			return lines;
		}

		private static List<GuideCheck> Diagnose(Map map)
		{
			var lines = new List<GuideCheck>();
			if (map == null) return lines;
			List<Building_TollBooth> posts = Posts(map);
			RimTollSettings s = RimTollMod.Settings;
			TraverseParms walk = TraverseParms.For(TraverseMode.PassDoors, Danger.Some);
			lines.Add(new GuideCheck(L("PostPlaced"), posts.Count > 0, GuideLine.Problem));
			lines.Add(new GuideCheck(L("PostOn"), posts.Any(p => p.SwitchedOn), GuideLine.Problem));
			lines.Add(new GuideCheck("RimToll.Guide.BarrierLinked".Translate((int)Building_TollLogBarrier.LinkRange), posts.Count > 0 && posts.All(p => p.HasBarrier), GuideLine.Problem));
			lines.Add(new GuideCheck(L("DiagReach"), posts.Any(p => map.reachability.CanReachMapEdge(p.Position, walk)), GuideLine.Problem));
			lines.Add(new GuideCheck(L("DiagKinds"), s.tollTravelers || s.tollVisitors || s.tollTraders || s.tollBeggars, GuideLine.Problem));
			if (posts.Any(p => p.Watch != Building_TollBooth.WatchWholeMap)) lines.Add(new GuideCheck(L("DiagTerritory"), true, GuideLine.Info));
			lines.Add(new GuideCheck(L("DiagHostile"), true, GuideLine.Info));
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp == null) return lines;
			foreach (TollCase c in comp.CasesOn(map))
			{
				lines.Add(new GuideCheck("RimToll.Guide.DiagCase".Translate(c.faction?.Name ?? "?", L("DiagState" + c.state)), true, GuideLine.Info));
			}
			return lines;
		}
	}
}
