using RimWorld;
using UnityEngine;
using Verse;

namespace RimToll.UI
{
	public class Dialog_TollWanted : Window
	{
		private static readonly Color Parchment = new Color(0.867f, 0.812f, 0.663f);
		private static readonly Color ParchmentDeep = new Color(0.780f, 0.714f, 0.545f);
		private static readonly Color ParchmentEdge = new Color(0.541f, 0.478f, 0.322f);
		private static readonly Color Ink = new Color(0.161f, 0.129f, 0.078f);
		private static readonly Color InkFaint = new Color(0.451f, 0.384f, 0.243f);
		private static readonly Color Desk = new Color(0.153f, 0.118f, 0.09f);

		private const float PortraitSize = 190f;
		private const float PortraitZoom = 2.3f;
		private const float PortraitRise = 0.42f;

		public override Vector2 InitialSize => new Vector2(380f, 610f);

		public Dialog_TollWanted()
		{
			forcePause = false;
			absorbInputAroundWindow = false;
			preventCameraMotion = false;
			closeOnClickedOutside = false;
			draggable = true;
			doCloseX = true;
		}

		public static void Open()
		{
			if (GameComponent_TollState.Instance?.Wanted == null) return;
			if (Find.WindowStack.IsOpen<Dialog_TollWanted>()) return;
			Find.WindowStack.Add(new Dialog_TollWanted());
		}

		public override void DoWindowContents(Rect inRect)
		{
			TollWanted w = GameComponent_TollState.Instance?.Wanted;
			if (w == null || w.pawn == null)
			{
				Close();
				return;
			}

			Widgets.DrawBoxSolid(inRect, Desk);
			Rect sheet = new Rect(inRect.x + 12f, inRect.y + 22f, inRect.width - 24f, inRect.height - 34f);
			if (RimTollTex.Sheet != null)
			{
				GUI.color = Color.white;
				float ex = sheet.width * (20f / 1080f);
				float ey = sheet.height * (20f / 760f);
				GUI.DrawTexture(new Rect(sheet.x - ex, sheet.y - ey, sheet.width + ex * 2f, sheet.height + ey * 2f),
					RimTollTex.Sheet);
			}
			else
			{
				Widgets.DrawBoxSolid(sheet, Parchment);
				Widgets.DrawBox(sheet, 2, SolidColorMaterials.NewSolidColorTexture(ParchmentEdge));
			}

			Rect body = sheet.ContractedBy(26f);
			float y = body.y;

			Text.Anchor = TextAnchor.UpperCenter;
			Text.Font = GameFont.Medium;
			GUI.color = Ink;
			Widgets.Label(new Rect(body.x, y, body.width, 34f), (w.deserters ? "RimToll.DeserterTitle" : "RimToll.WantedTitle").Translate());
			y += 34f;
			Text.Font = GameFont.Small;
			GUI.color = InkFaint;
			Widgets.Label(new Rect(body.x, y, body.width, 24f), "RimToll.WantedBy".Translate(w.issuer?.Name ?? "?"));
			y += 28f;

			GUI.color = ParchmentDeep;
			Widgets.DrawLineHorizontal(body.x, y, body.width);
			y += 14f;

			Rect frame = new Rect(body.x + (body.width - PortraitSize) / 2f, y, PortraitSize, PortraitSize);
			GUI.color = Color.white;
			if (RimTollTex.Photo != null)
			{
				float edge = frame.width * (10f / 320f);
				GUI.DrawTexture(frame.ExpandedBy(edge), RimTollTex.Photo);
			}
			else
			{
				Widgets.DrawBoxSolid(frame, new Color(0.925f, 0.894f, 0.796f));
				Widgets.DrawBox(frame, 1, SolidColorMaterials.NewSolidColorTexture(ParchmentEdge));
			}
			if (!w.pawn.Destroyed)
			{
				RenderTexture tex = PortraitsCache.Get(w.pawn,
					new Vector2(frame.width - 10f, frame.height - 10f), Rot4.South,
					new Vector3(0f, 0f, PortraitRise), PortraitZoom,
					supersample: true, compensateForUIScale: true, renderHeadgear: false);
				GUI.DrawTexture(frame.ContractedBy(5f), tex);
			}
			y = frame.yMax + 16f;

			Text.Anchor = TextAnchor.UpperLeft;
			DrawField(body, ref y, "RimToll.WantedKnownAs".Translate(), w.name);
			DrawField(body, ref y, "RimToll.WantedReward".Translate(), "RimToll.WantedRewardValue".Translate(w.bounty));

			GUI.color = InkFaint;
			Text.Font = GameFont.Tiny;
			Widgets.Label(new Rect(body.x, y, body.width, body.yMax - y), (w.deserters ? "RimToll.DeserterFooter" : "RimToll.WantedFooter").Translate());
			Text.Font = GameFont.Small;
			GUI.color = Color.white;
		}

		private static void DrawField(Rect area, ref float y, string label, string value)
		{
			GUI.color = InkFaint;
			Text.Font = GameFont.Tiny;
			Widgets.Label(new Rect(area.x, y, area.width, 18f), label);
			y += 17f;
			GUI.color = Ink;
			Text.Font = GameFont.Small;
			Widgets.Label(new Rect(area.x, y, area.width, 26f), value);
			GUI.color = Color.white;
			y += 30f;
		}
	}
}
