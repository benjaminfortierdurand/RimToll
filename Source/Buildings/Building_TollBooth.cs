using System.Collections.Generic;
using RimToll.UI;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimToll.Buildings
{
	public class Building_TollBooth : Building
	{
		public const int WatchWholeMap = 0;
		public const int WatchPainted = 1;

		public const int LayerStop = 0;
		public const int LayerWays = 1;

		public const int WayAny = 0;
		public const int WayIn = 1;
		public const int WayOut = 2;
		public const int MaxRoutes = 6;

		private const int BarrierCheckInterval = 120;
		private const int WaysCountInterval = 250;
		private const int TwinCheckInterval = 60;
		private const int ZoneRenderQueue = 3650;
		private const int EdgeDepth = 10;
		private const int LabelDepth = 4;

		private static readonly Color StopColor = new Color(0.86f, 0.64f, 0.2f);
		private static readonly Color WaysColor = new Color(0.2f, 0.72f, 0.66f);
		private static readonly Color StopLabelColor = new Color(1f, 0.86f, 0.5f);
		private static readonly Color WaysLabelColor = new Color(0.6f, 0.96f, 0.9f);
		private static readonly Color OutsColor = new Color(0.6f, 0.4f, 0.86f);
		private static readonly Color OutsLabelColor = new Color(0.86f, 0.76f, 1f);

		private bool active = true;
		private bool markerHidden;
		private BoolGrid painted;
		private BoolGrid ways;
		private byte[] routes;
		private int routesMarked;
		private int waysVersion;
		private int paintedMapId = -1;
		private Area legacyArea;

		private int barrierCheckTick = -9999;
		private int toggledFrame = -1;
		private int waysCountTick = -9999;
		private int waysMarked = -1;
		private int waysCount;
		private List<IntVec3> wayLabelCells;
		private List<string> wayLabelTexts;
		private List<bool> wayLabelOut;
		private int wayLabelVersion = -1;
		private IntVec3 stopLabelCell = IntVec3.Invalid;
		private int stopLabelPainted = -1;
		private bool hasBarrier;
		private CellBoolDrawer stopDrawer;
		private CellBoolDrawer waysDrawer;
		private CellBoolDrawer outsDrawer;
		private List<Building_TollBooth> twins;
		private int twinsTick = -9999;
		private readonly Dictionary<int, Designator_TollTerritory> tools = new Dictionary<int, Designator_TollTerritory>();

		public bool SwitchedOn => active;

		public bool HasBarrier
		{
			get
			{
				if (!Spawned) return false;
				int now = Find.TickManager.TicksGame;
				if (now - barrierCheckTick >= BarrierCheckInterval || now < barrierCheckTick)
				{
					barrierCheckTick = now;
					hasBarrier = TollUtility.BarrierFor(this, Position) != null;
				}
				return hasBarrier;
			}
		}

		public bool Active => active && HasBarrier;

		public int PaintedCount => painted?.TrueCount ?? 0;

		public bool HasWays => (ways != null && ways.TrueCount > 0) || (routes != null && routesMarked > 0);

		public int Watch => PaintedCount > 0 ? WatchPainted : WatchWholeMap;

		public string StopLabel => PaintedCount > 0
			? "RimToll.StopPainted".Translate(PaintedCount).ToString()
			: "RimToll.StopEverywhere".Translate().ToString();

		public string WaysLabel
		{
			get
			{
				if (!Spawned || !HasWays) return "RimToll.WaysNone".Translate().ToString();
				int now = Find.TickManager.TicksGame;
				if (waysVersion != waysMarked || now - waysCountTick >= WaysCountInterval || now < waysCountTick)
				{
					waysMarked = waysVersion;
					waysCountTick = now;
					waysCount = TollUtility.WayCells(Map, this).Count;
				}
				return waysCount > 0 ? "RimToll.WaysMarked".Translate(waysCount).ToString() : "RimToll.WaysNone".Translate().ToString();
			}
		}

		public bool Painted(IntVec3 c)
		{
			return painted != null && Spawned && c.InBounds(Map) && painted[c];
		}

		public static int CodeFor(int route, bool exit)
		{
			return route * 2 - (exit ? 0 : 1);
		}

		public static int RouteOfCode(int code)
		{
			return (code + 1) / 2;
		}

		public static bool CodeIsExit(int code)
		{
			return code > 0 && code % 2 == 0;
		}

		private bool Legacy(IntVec3 c)
		{
			return ways != null && Spawned && c.InBounds(Map) && ways[c];
		}

		private int CodeAt(IntVec3 c)
		{
			return routes != null && Spawned && c.InBounds(Map) ? routes[Map.cellIndices.CellToIndex(c)] : 0;
		}

		public bool Way(IntVec3 c)
		{
			return Legacy(c) || CodeAt(c) != 0;
		}

		public bool WayFits(IntVec3 c, int role, int route)
		{
			if (Legacy(c)) return route == 0;
			int code = CodeAt(c);
			if (code == 0) return false;
			if (role == WayIn && CodeIsExit(code)) return false;
			if (role == WayOut && !CodeIsExit(code)) return false;
			return route == 0 || RouteOfCode(code) == route;
		}

		public int RouteIn(IntVec3 entry, int radius)
		{
			if (!Spawned || routes == null || routesMarked == 0 || !entry.IsValid) return 0;
			Map map = Map;
			int best = 0;
			int bestDist = int.MaxValue;
			for (int dx = -radius; dx <= radius; dx++)
			{
				for (int dz = -radius; dz <= radius; dz++)
				{
					var c = new IntVec3(entry.x + dx, 0, entry.z + dz);
					if (!c.InBounds(map)) continue;
					int code = routes[map.cellIndices.CellToIndex(c)];
					if (code == 0 || CodeIsExit(code)) continue;
					int d = dx * dx + dz * dz;
					if (d >= bestDist) continue;
					bestDist = d;
					best = RouteOfCode(code);
				}
			}
			return best;
		}

		public int RoutesUsed
		{
			get
			{
				if (routes == null || routesMarked == 0) return 0;
				int max = 0;
				for (int i = 0; i < routes.Length; i++)
				{
					if (routes[i] != 0) max = Mathf.Max(max, RouteOfCode(routes[i]));
				}
				return max;
			}
		}

		public bool Marked(int layer, int code, IntVec3 c)
		{
			if (layer != LayerWays) return Painted(c);
			return code == 0 ? Way(c) : !Legacy(c) && CodeAt(c) == code;
		}

		public bool CanPaint(int layer, IntVec3 c)
		{
			if (!Spawned || !c.InBounds(Map)) return false;
			return layer != LayerWays || EdgeDistance(Map, c) < EdgeDepth;
		}

		private static bool Near(BoolGrid grid, Map map, IntVec3 center, int margin)
		{
			for (int dx = -margin; dx <= margin; dx++)
			{
				for (int dz = -margin; dz <= margin; dz++)
				{
					var c = new IntVec3(center.x + dx, 0, center.z + dz);
					if (c.InBounds(map) && grid[c]) return true;
				}
			}
			return false;
		}

		public bool WayInNear(IntVec3 center, int margin)
		{
			if (!Spawned || !HasWays) return false;
			for (int dx = -margin; dx <= margin; dx++)
			{
				for (int dz = -margin; dz <= margin; dz++)
				{
					if (WayFits(new IntVec3(center.x + dx, 0, center.z + dz), WayIn, 0)) return true;
				}
			}
			return false;
		}

		public bool PaintedNear(List<IntVec3> cells, int margin)
		{
			if (!Spawned || PaintedCount == 0) return false;
			Map map = Map;
			for (int i = 0; i < cells.Count; i += 2)
			{
				if (Near(painted, map, cells[i], margin)) return true;
			}
			return false;
		}

		public List<Building_TollBooth> Twins
		{
			get
			{
				int now = Find.TickManager.TicksGame;
				if (twins == null || now - twinsTick >= TwinCheckInterval || now < twinsTick)
				{
					twinsTick = now;
					twins = TollUtility.Twins(this);
				}
				return twins;
			}
		}

		private static int EdgeDistance(Map map, IntVec3 c)
		{
			return Mathf.Min(Mathf.Min(c.x, map.Size.x - 1 - c.x), Mathf.Min(c.z, map.Size.z - 1 - c.z));
		}

		public void Paint(int layer, int code, IntVec3 c, bool value)
		{
			PaintOwn(layer, code, c, value);
			List<Building_TollBooth> others = Twins;
			for (int i = 0; i < others.Count; i++) others[i].PaintOwn(layer, code, c, value);
		}

		private void SetWay(Map map, IntVec3 cell, int code)
		{
			if (ways != null) ways[cell] = false;
			int index = map.cellIndices.CellToIndex(cell);
			bool was = routes[index] != 0;
			routes[index] = (byte)code;
			if (was != (code != 0)) routesMarked += code != 0 ? 1 : -1;
		}

		private void PaintOwn(int layer, int code, IntVec3 c, bool value)
		{
			if (!CanPaint(layer, c)) return;
			EnsureGrids();
			if (layer != LayerWays)
			{
				painted[c] = value;
				stopDrawer?.SetDirty();
				return;
			}
			Map map = Map;
			int depth = EdgeDistance(map, c);
			for (int d = 0; d < EdgeDepth; d++)
			{
				IntVec3 cell;
				if (depth == c.x) cell = new IntVec3(d, 0, c.z);
				else if (depth == map.Size.x - 1 - c.x) cell = new IntVec3(map.Size.x - 1 - d, 0, c.z);
				else if (depth == c.z) cell = new IntVec3(c.x, 0, d);
				else cell = new IntVec3(c.x, 0, map.Size.z - 1 - d);
				if (cell.InBounds(map)) SetWay(map, cell, value ? code : 0);
			}
			waysVersion++;
			waysDrawer?.SetDirty();
			outsDrawer?.SetDirty();
		}

		private static BoolGrid Copy(BoolGrid from, Map map)
		{
			if (from == null || from.TrueCount == 0 || !from.MapSizeMatches(map)) return null;
			var grid = new BoolGrid(map);
			foreach (IntVec3 c in from.ActiveCells) grid[c] = true;
			return grid;
		}

		private void TakeFrom(Building_TollBooth other)
		{
			if (!Spawned || other == null || other.Map != Map) return;
			bool wasActive = active;
			active = other.active;
			painted = Copy(other.painted, Map);
			ways = Copy(other.ways, Map);
			routes = other.routes != null && other.routes.Length == Map.cellIndices.NumGridCells ? (byte[])other.routes.Clone() : null;
			routesMarked = routes != null ? other.routesMarked : 0;
			waysVersion++;
			paintedMapId = Map.uniqueID;
			stopDrawer = null;
			waysDrawer = null;
			outsDrawer = null;
			if (wasActive && !active) GameComponent_TollState.Instance?.Notify_BoothSuspended(this);
		}

		private void Spread()
		{
			List<Building_TollBooth> others = Twins;
			for (int i = 0; i < others.Count; i++) others[i].TakeFrom(this);
		}

		private static void Draw(ref CellBoolDrawer drawer, BoolGrid grid, Color color, Map map)
		{
			if (grid == null || grid.TrueCount == 0) return;
			if (drawer == null)
			{
				drawer = new CellBoolDrawer(i => grid[i], () => color, i => Color.white, map.Size.x, map.Size.z, ZoneRenderQueue);
			}
			drawer.MarkForDraw();
			drawer.CellBoolDrawerUpdate();
		}

		public void DrawZones()
		{
			if (!Spawned) return;
			Draw(ref stopDrawer, painted, StopColor, Map);
			if (!HasWays) return;
			if (waysDrawer == null)
			{
				waysDrawer = new CellBoolDrawer(i => (ways != null && ways[i]) || (routes != null && i < routes.Length && routes[i] != 0 && !CodeIsExit(routes[i])),
					() => WaysColor, i => Color.white, Map.Size.x, Map.Size.z, ZoneRenderQueue);
			}
			waysDrawer.MarkForDraw();
			waysDrawer.CellBoolDrawerUpdate();
			if (routes == null || routesMarked == 0) return;
			if (outsDrawer == null)
			{
				outsDrawer = new CellBoolDrawer(i => routes != null && i < routes.Length && CodeIsExit(routes[i]) && (ways == null || !ways[i]),
					() => OutsColor, i => Color.white, Map.Size.x, Map.Size.z, ZoneRenderQueue);
			}
			outsDrawer.MarkForDraw();
			outsDrawer.CellBoolDrawerUpdate();
		}

		public void DrawZoneLabels()
		{
			if (!Spawned) return;
			if (HasWays)
			{
				if (wayLabelCells == null || wayLabelVersion != waysVersion)
				{
					wayLabelVersion = waysVersion;
					WayLabels();
				}
				for (int i = 0; i < wayLabelCells.Count; i++)
				{
					GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(wayLabelCells[i]), wayLabelTexts[i], wayLabelOut[i] ? OutsLabelColor : WaysLabelColor);
				}
			}
			if (PaintedCount > 0)
			{
				if (stopLabelPainted != painted.TrueCount)
				{
					stopLabelPainted = painted.TrueCount;
					stopLabelCell = StopLabelCell();
				}
				if (stopLabelCell.IsValid)
				{
					GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(stopLabelCell), "RimToll.ZoneLabelStop".Translate(), StopLabelColor);
				}
			}
		}

		private int LabelKey(IntVec3 c)
		{
			return Legacy(c) ? -1 : CodeAt(c);
		}

		private static string LabelText(int key)
		{
			if (key < 0) return "RimToll.ZoneLabelWays".Translate();
			if (CodeIsExit(key)) return "RimToll.ZoneLabelWayOut".Translate(RouteOfCode(key));
			return "RimToll.ZoneLabelWayIn".Translate(RouteOfCode(key));
		}

		private void WayLabels()
		{
			wayLabelCells = new List<IntVec3>();
			wayLabelTexts = new List<string>();
			wayLabelOut = new List<bool>();
			Map map = Map;
			int w = map.Size.x;
			int h = map.Size.z;
			var ring = new List<IntVec3>(2 * (w + h));
			for (int x = 0; x < w; x++) ring.Add(new IntVec3(x, 0, 0));
			for (int z = 1; z < h; z++) ring.Add(new IntVec3(w - 1, 0, z));
			for (int x = w - 2; x >= 0; x--) ring.Add(new IntVec3(x, 0, h - 1));
			for (int z = h - 2; z >= 1; z--) ring.Add(new IntVec3(0, 0, z));
			int count = ring.Count;
			var keys = new int[count];
			for (int i = 0; i < count; i++) keys[i] = LabelKey(ring[i]);
			int start = -1;
			for (int i = 0; i < count && start < 0; i++)
			{
				if (keys[i] != keys[(i + count - 1) % count]) start = i;
			}
			if (start < 0)
			{
				if (keys[0] != 0)
				{
					wayLabelCells.Add(Inward(ring[0], w, h));
					wayLabelTexts.Add(LabelText(keys[0]));
					wayLabelOut.Add(CodeIsExit(keys[0]));
				}
				return;
			}
			int run = 0;
			for (int step = 0; step < count; step++)
			{
				int i = (start + step) % count;
				run++;
				int next = (i + 1) % count;
				if (keys[next] == keys[i] && step < count - 1) continue;
				if (keys[i] != 0)
				{
					wayLabelCells.Add(Inward(ring[(i - run / 2 + count) % count], w, h));
					wayLabelTexts.Add(LabelText(keys[i]));
					wayLabelOut.Add(CodeIsExit(keys[i]));
				}
				run = 0;
			}
		}

		private static IntVec3 Inward(IntVec3 c, int w, int h)
		{
			if (c.x == 0) c.x += LabelDepth;
			else if (c.x == w - 1) c.x -= LabelDepth;
			if (c.z == 0) c.z += LabelDepth;
			else if (c.z == h - 1) c.z -= LabelDepth;
			return c;
		}

		private IntVec3 StopLabelCell()
		{
			long sumX = 0;
			long sumZ = 0;
			int n = 0;
			foreach (IntVec3 c in painted.ActiveCells)
			{
				sumX += c.x;
				sumZ += c.z;
				n++;
			}
			if (n == 0) return IntVec3.Invalid;
			var middle = new IntVec3((int)(sumX / n), 0, (int)(sumZ / n));
			if (painted[middle]) return middle;
			IntVec3 best = IntVec3.Invalid;
			int bestDist = int.MaxValue;
			foreach (IntVec3 c in painted.ActiveCells)
			{
				int d = c.DistanceToSquared(middle);
				if (d >= bestDist) continue;
				bestDist = d;
				best = c;
			}
			return best;
		}

		private void EnsureGrids()
		{
			Map map = Map;
			bool stale = paintedMapId != map.uniqueID;
			if (stale || painted == null || !painted.MapSizeMatches(map))
			{
				painted = new BoolGrid(map);
				stopDrawer = null;
			}
			if (stale || ways == null || !ways.MapSizeMatches(map))
			{
				ways = new BoolGrid(map);
				waysDrawer = null;
				outsDrawer = null;
				waysVersion++;
			}
			if (stale || routes == null || routes.Length != map.cellIndices.NumGridCells)
			{
				routes = new byte[map.cellIndices.NumGridCells];
				routesMarked = 0;
				waysDrawer = null;
				outsDrawer = null;
				waysVersion++;
			}
			paintedMapId = map.uniqueID;
		}

		private void CopyArea(Area area)
		{
			EnsureGrids();
			foreach (IntVec3 c in area.ActiveCells) painted[c] = true;
			stopDrawer?.SetDirty();
		}

		public Designator_TollTerritory Tool(int layer, int code, bool add)
		{
			int key = layer * 1000 + code * 2 + (add ? 0 : 1);
			if (!tools.TryGetValue(key, out Designator_TollTerritory tool))
			{
				tool = new Designator_TollTerritory(this, layer, code, add);
				tools[key] = tool;
			}
			return tool;
		}

		public void PickZones()
		{
			var options = new List<FloatMenuOption>
			{
				new FloatMenuOption("RimToll.ZonesPaintStop".Translate(), () => Find.DesignatorManager.Select(Tool(LayerStop, 0, true))),
				PaintedCount > 0
					? new FloatMenuOption("RimToll.ZonesEraseStop".Translate(), () => Find.DesignatorManager.Select(Tool(LayerStop, 0, false)))
					: new FloatMenuOption("RimToll.ZonesEraseStop".Translate(), null),
			};
			int shown = Mathf.Min(MaxRoutes, RoutesUsed + 1);
			for (int r = 1; r <= shown; r++)
			{
				int route = r;
				options.Add(new FloatMenuOption("RimToll.ZonesMarkWayIn".Translate(route), () => Find.DesignatorManager.Select(Tool(LayerWays, CodeFor(route, false), true))));
				options.Add(new FloatMenuOption("RimToll.ZonesMarkWayOut".Translate(route), () => Find.DesignatorManager.Select(Tool(LayerWays, CodeFor(route, true), true))));
			}
			options.Add(HasWays
				? new FloatMenuOption("RimToll.ZonesEraseWays".Translate(), () => Find.DesignatorManager.Select(Tool(LayerWays, 0, false)))
				: new FloatMenuOption("RimToll.ZonesEraseWays".Translate(), null));
			Find.WindowStack.Add(new FloatMenu(options));
		}

		private static ThingDef BuildableBarrier()
		{
			if (BuildCopyCommandUtility.FindAllowedDesignator(RimTollDefOf.RimToll_BarrierWood) != null) return RimTollDefOf.RimToll_BarrierWood;
			if (BuildCopyCommandUtility.FindAllowedDesignator(RimTollDefOf.RimToll_BarrierCones) != null) return RimTollDefOf.RimToll_BarrierCones;
			return null;
		}

		private static void PickBarrier()
		{
			var options = new List<FloatMenuOption>();
			AddBarrierOption(options, RimTollDefOf.RimToll_BarrierWood);
			AddBarrierOption(options, RimTollDefOf.RimToll_BarrierCones);
			if (options.Count > 0) Find.WindowStack.Add(new FloatMenu(options));
		}

		private static void AddBarrierOption(List<FloatMenuOption> options, ThingDef def)
		{
			Designator_Build tool = BuildCopyCommandUtility.FindAllowedDesignator(def);
			if (tool == null) return;
			string label = def.LabelCap;
			List<ThingDefCountClass> cost = def.CostList;
			if (!cost.NullOrEmpty())
			{
				var parts = new List<string>();
				for (int i = 0; i < cost.Count; i++) parts.Add(cost[i].count + " " + cost[i].thingDef.label);
				label += " (" + string.Join(", ", parts) + ")";
			}
			options.Add(new FloatMenuOption(label, () => Find.DesignatorManager.Select(tool), def)
			{
				tooltip = new TipSignal(def.description),
			});
		}

		public void Notify_LayoutChanged()
		{
			barrierCheckTick = -9999;
			twins = null;
		}

		public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
		{
			Map map = Map;
			if (Current.ProgramState == ProgramState.Playing) GameComponent_TollState.Instance?.Notify_BoothRemoved(this);
			base.DeSpawn(mode);
			TollUtility.Notify_LayoutChanged(map);
		}

		public override void SpawnSetup(Map map, bool respawningAfterLoad)
		{
			base.SpawnSetup(map, respawningAfterLoad);
			TollUtility.Notify_LayoutChanged(map);
			stopDrawer = null;
			waysDrawer = null;
			outsDrawer = null;
			if (legacyArea != null)
			{
				if (map.areaManager.AllAreas.Contains(legacyArea))
				{
					painted = null;
					CopyArea(legacyArea);
				}
				legacyArea = null;
			}
			if (paintedMapId != map.uniqueID)
			{
				painted = null;
				ways = null;
				routes = null;
			}
			if (painted != null && !painted.MapSizeMatches(map)) painted = null;
			if (ways != null && !ways.MapSizeMatches(map)) ways = null;
			if (routes != null && routes.Length != map.cellIndices.NumGridCells) routes = null;
			routesMarked = 0;
			if (routes != null)
			{
				for (int i = 0; i < routes.Length; i++)
				{
					if (routes[i] != 0) routesMarked++;
				}
			}
			waysVersion++;
			twins = null;
			if (!respawningAfterLoad)
			{
				List<Building_TollBooth> others = Twins;
				if (others.Count > 0) TakeFrom(others[0]);
			}
		}

		public override void DrawExtraSelectionOverlays()
		{
			base.DrawExtraSelectionOverlays();
			DrawZones();
		}

		public override void Print(SectionLayer layer)
		{
			if (markerHidden) return;
			base.Print(layer);
		}

		public override string GetInspectString()
		{
			string s = base.GetInspectString();
			if (!s.NullOrEmpty()) s += "\n";
			s += active ? "RimToll.BoothActive".Translate() : "RimToll.BoothSuspended".Translate();
			if (active && !HasBarrier) s += "\n" + "RimToll.BoothNoBarrier".Translate((int)Building_TollLogBarrier.LinkRange);
			GameComponent_TollState comp = GameComponent_TollState.Instance;
			if (comp != null) s += "\n" + "RimToll.BoothCollected".Translate(comp.TotalCollected);
			if (markerHidden) s += "\n" + "RimToll.MarkerHidden".Translate();
			if (Spawned)
			{
				if (Active) s += "\n" + StopLabel;
				s += "\n" + WaysLabel;
				if (Twins.Count > 0) s += "\n" + "RimToll.BoothPaired".Translate();
			}
			return s;
		}

		public override IEnumerable<Gizmo> GetGizmos()
		{
			foreach (Gizmo g in base.GetGizmos()) yield return g;
			if (Faction == Faction.OfPlayer) LessonAutoActivator.TeachOpportunity(RimTollDefOf.RimToll_Concept_Guide, OpportunityType.GoodToKnow);

			yield return new Command_Action
			{
				defaultLabel = "RimToll.Guide.GizmoLabel".Translate(),
				defaultDesc = "RimToll.Guide.GizmoDesc".Translate(),
				icon = TexButton.Info,
				action = () => Window_TollGuide.Open(),
			};

			yield return new Command_Toggle
			{
				defaultLabel = "RimToll.GizmoToggle".Translate(),
				defaultDesc = "RimToll.GizmoToggleDesc".Translate(),
				icon = RimTollTex.Collect ?? TexCommand.DesirePower,
				isActive = () => active,
				toggleAction = delegate
				{
					if (toggledFrame == RealTime.frameCount) return;
					active = !active;
					if (!active) GameComponent_TollState.Instance?.Notify_BoothSuspended(this);
					Spread();
					List<Building_TollBooth> others = Twins;
					for (int i = 0; i < others.Count; i++) others[i].toggledFrame = RealTime.frameCount;
				},
			};

			yield return new Command_Toggle
			{
				defaultLabel = "RimToll.GizmoShowMarker".Translate(),
				defaultDesc = "RimToll.GizmoShowMarkerDesc".Translate(),
				icon = RimTollTex.ShowMarker ?? TexCommand.ForbidOff,
				isActive = () => !markerHidden,
				toggleAction = delegate
				{
					markerHidden = !markerHidden;
					if (Spawned) DirtyMapMesh(Map);
				},
			};

			if (Spawned)
			{
				yield return new Command_Action
				{
					defaultLabel = "RimToll.GizmoZones".Translate(),
					defaultDesc = "RimToll.GizmoZonesDesc".Translate(),
					icon = RimTollTex.Territory ?? TexCommand.ForbidOff,
					action = PickZones,
				};

				ThingDef shown = BuildableBarrier();
				if (shown != null)
				{
					yield return new Command_Action
					{
						defaultLabel = "RimToll.GizmoBarrier".Translate(),
						defaultDesc = "RimToll.GizmoBarrierDesc".Translate((int)Building_TollLogBarrier.LinkRange),
						icon = shown.uiIcon,
						iconProportions = shown.graphicData.drawSize,
						iconDrawScale = GenUI.IconDrawScale(shown),
						action = PickBarrier,
					};
				}
			}
		}

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref active, "active", true);
			Scribe_Values.Look(ref markerHidden, "markerHidden");
			Scribe_Values.Look(ref paintedMapId, "paintedMapId", -1);
			Scribe_Deep.Look(ref painted, "painted");
			Scribe_Deep.Look(ref ways, "ways");
			if (Scribe.mode != LoadSaveMode.Saving || routes != null) DataExposeUtility.LookByteArray(ref routes, "routes");
			if (Scribe.mode != LoadSaveMode.Saving) Scribe_References.Look(ref legacyArea, "territory");
		}
	}
}
