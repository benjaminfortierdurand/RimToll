using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimToll
{
	public class RimTollMod : Mod
	{
		public const string HarmonyId = "forti.rimtoll";

		private const int TabToll = 0;
		private const int TabGroups = 1;
		private const int TabEvents = 2;
		private const float RowHeight = 30f;
		private const float ValueWidth = 70f;
		private const float SliderShare = 0.36f;
		private const float FooterHeight = 40f;
		private const float ResetWidth = 180f;
		private const float GuideWidth = 220f;

		private static int tab;
		private Rect area;
		private float y;

		public static RimTollSettings Settings { get; private set; }

		public RimTollMod(ModContentPack content) : base(content)
		{
			Settings = GetSettings<RimTollSettings>();
			new Harmony(HarmonyId).PatchAll();
			Log.Message("[RimToll] Loaded. The road pays.");
		}

		public override string SettingsCategory() => "RimToll";

		public override void WriteSettings()
		{
			base.WriteSettings();
			RimTollStartup.ApplyBoothCost();
		}

		public override void DoSettingsWindowContents(Rect inRect)
		{
			RimTollSettings s = Settings;
			var tabs = new List<TabRecord>
			{
				new TabRecord("RimToll.Settings.TabToll".Translate(), () => tab = TabToll, tab == TabToll),
				new TabRecord("RimToll.Settings.TabGroups".Translate(), () => tab = TabGroups, tab == TabGroups),
				new TabRecord("RimToll.Settings.TabEvents".Translate(), () => tab = TabEvents, tab == TabEvents),
			};
			Rect menu = inRect;
			menu.yMin += TabDrawer.TabHeight;
			Widgets.DrawMenuSection(menu);
			TabDrawer.DrawTabs(menu, tabs);
			Rect inner = menu.ContractedBy(12f);
			var footer = new Rect(inner.x, inner.yMax - FooterHeight + 8f, inner.width, FooterHeight - 8f);
			area = new Rect(inner.x, inner.y, inner.width - 16f, inner.height - FooterHeight);
			y = 0f;
			switch (tab)
			{
				case TabGroups: GroupsTab(s); break;
				case TabEvents: EventsTab(s); break;
				default: TollTab(s); break;
			}
			if (Widgets.ButtonText(new Rect(footer.x, footer.y, GuideWidth, footer.height), "RimToll.Settings.OpenGuide".Translate()))
				UI.Window_TollGuide.Open();
			if (Widgets.ButtonText(new Rect(footer.xMax - ResetWidth, footer.y, ResetWidth, footer.height), "RimToll.Settings.ResetTab".Translate()))
			{
				switch (tab)
				{
					case TabGroups: s.ResetGroups(); break;
					case TabEvents: s.ResetEvents(); break;
					default: s.ResetToll(); break;
				}
			}
		}

		private void TollTab(RimTollSettings s)
		{
			s.tollMultiplier = Mathf.Round(Slider("TollMultiplier", s.tollMultiplier, 0.5f, 3f, 0.1f, "x" + s.tollMultiplier.ToString("F1")) * 10f) / 10f;
			s.letterHours = Mathf.RoundToInt(Slider("LetterHours", s.letterHours, 1f, 8f, 1f, s.letterHours.ToString()));
			s.boothCost = Mathf.RoundToInt(Slider("BoothCost", s.boothCost, 0f, 2000f, 25f, s.boothCost.ToString()));
			Choice("AutoToll", s.AutoIndex, RimTollSettings.AutoMax, picked => s.autoToll = picked);
			Check("RequireOfficer", ref s.requireOfficer);
		}

		private void GroupsTab(RimTollSettings s)
		{
			Check("TollTravelers", ref s.tollTravelers);
			Check("TollVisitors", ref s.tollVisitors);
			Check("TollTraders", ref s.tollTraders);
			Check("TollBeggars", ref s.tollBeggars);
			if (ModsConfig.IsActive("forti.rimmarket")) Check("TollShoppers", ref s.tollShoppers);
		}

		private void EventsTab(RimTollSettings s)
		{
			Check("ArmyEvent", ref s.armyEvent);
			Check("PunitiveEvent", ref s.punitiveEvent);
			Check("FalseConvoyEvent", ref s.falseConvoyEvent);
			Check("WantedEvent", ref s.wantedEvent);
			Check("CollectorEvent", ref s.collectorEvent);
		}

		private Rect NextRow(string key)
		{
			var r = new Rect(area.x, area.y + y, area.width, RowHeight);
			y += RowHeight;
			Widgets.DrawHighlightIfMouseover(r);
			TooltipHandler.TipRegion(r, ("RimToll.Settings." + key + "Tip").Translate());
			return r;
		}

		private void Check(string key, ref bool value)
		{
			Rect r = NextRow(key);
			Widgets.CheckboxLabeled(r, ("RimToll.Settings." + key).Translate(), ref value);
		}

		private void Choice(string key, int value, int last, System.Action<int> set)
		{
			Rect r = NextRow(key);
			float width = Mathf.Round(area.width * SliderShare) + ValueWidth + 6f;
			var label = new Rect(r.x, r.y, r.width - width - 6f, r.height);
			var button = new Rect(r.xMax - width, r.y + 2f, width, r.height - 4f);
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(label, ("RimToll.Settings." + key).Translate());
			Text.Anchor = TextAnchor.UpperLeft;
			if (!Widgets.ButtonText(button, ("RimToll.Settings." + key + value).Translate())) return;
			var options = new List<FloatMenuOption>();
			for (int i = 0; i <= last; i++)
			{
				int picked = i;
				options.Add(new FloatMenuOption(("RimToll.Settings." + key + i).Translate(), () => set(picked)));
			}
			Find.WindowStack.Add(new FloatMenu(options));
		}

		private float Slider(string key, float value, float min, float max, float step, string shown)
		{
			Rect r = NextRow(key);
			float sliderWidth = Mathf.Round(area.width * SliderShare);
			var label = new Rect(r.x, r.y, r.width - sliderWidth - ValueWidth - 12f, r.height);
			var bar = new Rect(label.xMax + 6f, r.y, sliderWidth, r.height);
			var number = new Rect(r.xMax - ValueWidth, r.y, ValueWidth, r.height);
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(label, ("RimToll.Settings." + key).Translate());
			Text.Anchor = TextAnchor.MiddleRight;
			Widgets.Label(number, shown);
			Text.Anchor = TextAnchor.UpperLeft;
			float v = Widgets.HorizontalSlider(bar, value, min, max, middleAlignment: true);
			return Mathf.Clamp(Mathf.Round(v / step) * step, min, max);
		}
	}
}
