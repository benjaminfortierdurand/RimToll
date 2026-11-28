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

		private bool active = true;
		private bool markerHidden;
		private BoolGrid painted;
		private BoolGrid ways;
		private int paintedMapId = -1;
		private Area legacyArea;

		private int barrierCheckTick = -9999;
		private int toggledFrame = -1;
		private int waysCountTick = -9999;
		private int waysMarked = -1;
		private int waysCount;
		private List<IntVec3> wayLabelCells;
		private int wayLabelMarked = -1;
		private IntVec3 stopLabelCell = IntVec3.Invalid;
		private int stopLabelPainted = -1;
		private bool hasBarrier;
		private CellBoolDrawer stopDrawer;
		private CellBoolDrawer waysDrawer;
		private List<Building_TollBooth> twins;
		private int twinsTick = -9999;
		private readonly Designator_TollTerritory[] tools = new Designator_TollTerritory[4];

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

		public bool HasWays => ways != null && ways.TrueCount > 0;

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
				int marked = ways.TrueCount;
				if (marked != waysMarked || now - waysCountTick >= WaysCountInterval || now < waysCountTick)
				{
					waysMarked = marked;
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

		public bool Way(IntVec3 c)
		{
			return ways != null && Spawned && c.InBounds(Map) && ways[c];
		}

		public bool In(int layer, IntVec3 c)
		{
			return layer == LayerWays ? Way(c) : Painted(c);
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

		public bool WayNear(IntVec3 center, int margin)
		{
			return Spawned && HasWays && Near(ways, Map, center, margin);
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

		public void Paint(int layer, IntVec3 c, bool value)
		{
			PaintOwn(layer, c, value);
			List<Building_TollBooth> others = Twins;
			for (int i = 0; i < others.Count; i++) others[i].PaintOwn(layer, c, value);
		}

		private void PaintOwn(int layer, IntVec3 c, bool value)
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
				if (cell.InBounds(map)) ways[cell] = value;
			}
			waysDrawer?.SetDirty();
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
			paintedMapId = Map.uniqueID;
			stopDrawer = null;
			waysDrawer = null;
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
			Draw(ref waysDrawer, ways, WaysColor, Map);
		}

		public void DrawZoneLabels()
		{
			if (!Spawned) return;
			if (HasWays)
			{
				if (wayLabelCells == null || wayLabelMarked != ways.TrueCount)
				{
					wayLabelMarked = ways.TrueCount;
					wayLabelCells = WayLabelCells();
				}
				string text = "RimToll.ZoneLabelWays".Translate();
				for (int i = 0; i < wayLabelCells.Count; i++)
				{
					GenMapUI.DrawThingLabel(GenMapUI.LabelDrawPosFor(wayLabelCells[i]), text, WaysLabelColor);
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

		private List<IntVec3> WayLabelCells()
		{
			var spots = new List<IntVec3>();
			Map map = Map;
			int w = map.Size.x;
			int h = map.Size.z;
			var ring = new List<IntVec3>(2 * (w + h));
			for (int x = 0; x < w; x++) ring.Add(new IntVec3(x, 0, 0));
			for (int z = 1; z < h; z++) ring.Add(new IntVec3(w - 1, 0, z));
			for (int x = w - 2; x >= 0; x--) ring.Add(new IntVec3(x, 0, h - 1));
			for (int z = h - 2; z >= 1; z--) ring.Add(new IntVec3(0, 0, z));
			int count = ring.Count;
			int start = -1;
			for (int i = 0; i < count && start < 0; i++)
			{
				if (!ways[ring[i]]) start = i;
			}
			if (start < 0)
			{
				spots.Add(Inward(ring[0], w, h));
				return spots;
			}
			int run = 0;
			for (int step = 1; step <= count; step++)
			{
				int i = (start + step) % count;
				if (ways[ring[i]])
				{
					run++;
					continue;
				}
				if (run > 0) spots.Add(Inward(ring[(i - 1 - run / 2 + count) % count], w, h));
				run = 0;
			}
			return spots;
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
			}
			paintedMapId = map.uniqueID;
		}

		private void CopyArea(Area area)
		{
			EnsureGrids();
			foreach (IntVec3 c in area.ActiveCells) painted[c] = true;
			stopDrawer?.SetDirty();
		}

		public Designator_TollTerritory Tool(int layer, bool add)
		{
			int index = layer * 2 + (add ? 0 : 1);
			return tools[index] ?? (tools[index] = new Designator_TollTerritory(this, layer, add));
		}

		private void PickZones()
		{
			var options = new List<FloatMenuOption>
			{
				new FloatMenuOption("RimToll.ZonesPaintStop".Translate(), () => Find.DesignatorManager.Select(Tool(LayerStop, true))),
				PaintedCount > 0
					? new FloatMenuOption("RimToll.ZonesEraseStop".Translate(), () => Find.DesignatorManager.Select(Tool(LayerStop, false)))
					: new FloatMenuOption("RimToll.ZonesEraseStop".Translate(), null),
				new FloatMenuOption("RimToll.ZonesMarkWays".Translate(), () => Find.DesignatorManager.Select(Tool(LayerWays, true))),
				HasWays
					? new FloatMenuOption("RimToll.ZonesEraseWays".Translate(), () => Find.DesignatorManager.Select(Tool(LayerWays, false)))
					: new FloatMenuOption("RimToll.ZonesEraseWays".Translate(), null),
			};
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
			}
			if (painted != null && !painted.MapSizeMatches(map)) painted = null;
			if (ways != null && !ways.MapSizeMatches(map)) ways = null;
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
			if (Scribe.mode != LoadSaveMode.Saving) Scribe_References.Look(ref legacyArea, "territory");
		}
	}
}
