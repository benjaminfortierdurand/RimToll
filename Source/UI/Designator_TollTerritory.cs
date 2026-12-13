using RimToll.Buildings;
using RimWorld;
using Verse;

namespace RimToll.UI
{
	public class Designator_TollTerritory : Designator_Cells
	{
		private readonly Building_TollBooth post;
		private readonly int layer;
		private readonly int code;
		private readonly bool add;

		public Building_TollBooth Post => post;

		public override bool DragDrawMeasurements => true;

		public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.Areas;

		public Designator_TollTerritory(Building_TollBooth post, int layer, int code, bool add)
		{
			this.post = post;
			this.layer = layer;
			this.code = code;
			this.add = add;
			if (layer == Building_TollBooth.LayerWays && add)
			{
				string key = Building_TollBooth.CodeIsExit(code) ? "RimToll.ToolWayOutAdd" : "RimToll.ToolWayInAdd";
				int route = Building_TollBooth.RouteOfCode(code);
				defaultLabel = key.Translate(route);
				defaultDesc = (key + "Desc").Translate(route);
			}
			else
			{
				string key = "RimToll.Tool" + (layer == Building_TollBooth.LayerWays ? "Ways" : "Stop") + (add ? "Add" : "Erase");
				defaultLabel = key.Translate();
				defaultDesc = (key + "Desc").Translate();
			}
			icon = (add ? RimTollTex.Territory : RimTollTex.TerritoryErase) ?? TexCommand.ForbidOff;
			soundDragSustain = add ? SoundDefOf.Designate_DragAreaAdd : SoundDefOf.Designate_DragAreaDelete;
			soundDragChanged = null;
			soundSucceeded = add ? SoundDefOf.Designate_ZoneAdd : SoundDefOf.Designate_ZoneDelete;
			useMouseIcon = true;
		}

		private bool PostValid => post != null && post.Spawned && post.Map == Map;

		public override AcceptanceReport CanDesignateCell(IntVec3 c)
		{
			if (!PostValid || !post.CanPaint(layer, c)) return false;
			return post.Marked(layer, add ? code : 0, c) != add;
		}

		public override void DesignateSingleCell(IntVec3 c)
		{
			post.Paint(layer, code, c, add);
		}

		public override void SelectedUpdate()
		{
			GenUI.RenderMouseoverBracket();
			if (PostValid && !Find.Selector.IsSelected(post)) post.DrawZones();
		}

		public override bool CanRemainSelected()
		{
			return PostValid;
		}

		public override bool GroupsWith(Gizmo other)
		{
			return other is Designator_TollTerritory tool && tool.post == post && tool.layer == layer && tool.code == code && tool.add == add;
		}
	}
}
